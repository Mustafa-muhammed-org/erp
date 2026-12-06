using System.Data;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace ERP.Warehouse.Api.Services;

public sealed record SelectiveTenantResetRequestDto(
    bool SalesAndReturns,
    bool Purchases,
    bool Suppliers,
    bool TreasuryAndExpenses,
    bool ProductsAndStock,
    bool CustomersAndLoyalty,
    bool Partners,
    string OwnerPassword);

public sealed record SelectiveTenantResetSummaryDto(
    bool SalesAndReturns,
    bool Purchases,
    bool Suppliers,
    bool TreasuryAndExpenses,
    bool ProductsAndStock,
    bool CustomersAndLoyalty,
    bool Partners,
    Dictionary<string, int> DeletedCounts,
    Dictionary<string, int> ResetCounts,
    List<string> ResetSequenceKeys,
    DateTimeOffset ExecutedAtUtc);

public interface ITenantResetService
{
    Task<ApiResponse<SelectiveTenantResetSummaryDto>> ExecuteSelectiveResetAsync(
        Guid tenantId,
        Guid callerUserId,
        string callerUsername,
        SelectiveTenantResetRequestDto request,
        CancellationToken ct = default);
}

public sealed class TenantResetService : ITenantResetService
{
    private readonly AppDbContext _context;
    private readonly IAuditLogService _auditLogService;
    private readonly IRealtimeEventPublisher _realtimePublisher;
    private readonly ILogger<TenantResetService> _logger;

    public TenantResetService(
        AppDbContext context,
        IAuditLogService auditLogService,
        IRealtimeEventPublisher realtimePublisher,
        ILogger<TenantResetService> logger)
    {
        _context = context;
        _auditLogService = auditLogService;
        _realtimePublisher = realtimePublisher;
        _logger = logger;
    }

    public async Task<ApiResponse<SelectiveTenantResetSummaryDto>> ExecuteSelectiveResetAsync(
        Guid tenantId,
        Guid callerUserId,
        string callerUsername,
        SelectiveTenantResetRequestDto request,
        CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty)
        {
            return ApiResponse<SelectiveTenantResetSummaryDto>.Fail("ERR_TENANT_REQUIRED", "AUTH");
        }

        if (callerUserId == Guid.Empty)
        {
            return ApiResponse<SelectiveTenantResetSummaryDto>.Fail("ERR_UNAUTHORIZED", "SECURITY");
        }

        var hasAnySelection =
            request.SalesAndReturns ||
            request.Purchases ||
            request.Suppliers ||
            request.TreasuryAndExpenses ||
            request.ProductsAndStock ||
            request.CustomersAndLoyalty ||
            request.Partners;

        if (!hasAnySelection)
        {
            return ApiResponse<SelectiveTenantResetSummaryDto>.Fail("ERR_RESET_SELECTION_EMPTY", "SYSTEM");
        }

        if (string.IsNullOrWhiteSpace(request.OwnerPassword))
        {
            return ApiResponse<SelectiveTenantResetSummaryDto>.Fail("ERR_AUTH_PASSWORD_REQUIRED", "AUTH");
        }

        var caller = await _context.Users
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == callerUserId && u.TenantId == tenantId && u.IsActive, ct);

        if (caller is null || caller.Role != UserRole.SuperAdmin)
        {
            return ApiResponse<SelectiveTenantResetSummaryDto>.Fail("ERR_FORBIDDEN_ACTION", "SYSTEM");
        }

        if (!PasswordHasher.Verify(request.OwnerPassword, caller.PasswordHash))
        {
            return ApiResponse<SelectiveTenantResetSummaryDto>.Fail("ERR_INVALID_PASSWORD", "SYSTEM");
        }

        var effectiveSalesAndReturns =
            request.SalesAndReturns || request.ProductsAndStock || request.CustomersAndLoyalty;
        var effectivePurchases =
            request.Purchases || request.ProductsAndStock || request.Suppliers;
        var effectiveSuppliers = request.Suppliers;
        var effectiveTreasuryAndExpenses = request.TreasuryAndExpenses;
        var effectiveProductsAndStock = request.ProductsAndStock;
        var effectiveCustomersAndLoyalty = request.CustomersAndLoyalty;
        var effectivePartners = request.Partners;

        var deletedCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var resetCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var resetSequenceKeys = new List<string>();
        var nowUtc = DateTime.UtcNow;
        var nowOffsetUtc = DateTimeOffset.UtcNow;
        var step = "begin_transaction";

        await using var transaction = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            step = "enable_transactional_reset_guc";
            await _context.Database.ExecuteSqlRawAsync(
                "SELECT set_config('erp.internal_system_reset', 'active', true), set_config('erp.internal_ledger_dispatch', 'active', true);",
                ct);

            // 1. Sales, Returns, Quotations, Installments, Dispatch Orders, Shifts
            if (effectiveSalesAndReturns)
            {
                if (!effectiveCustomersAndLoyalty && await TableExistsAsync("loyalty_transactions", ct))
                {
                    step = "unlink_loyalty_from_sales";
                    await _context.LoyaltyTransactions
                        .IgnoreQueryFilters()
                        .Where(lt => lt.TenantId == tenantId && (lt.InvoiceId != null || lt.ReturnId != null))
                        .ExecuteUpdateAsync(s => s
                            .SetProperty(lt => lt.InvoiceId, (Guid?)null)
                            .SetProperty(lt => lt.ReturnId, (Guid?)null), ct);
                }

                if (!effectiveProductsAndStock && await TableExistsAsync("product_serials", ct))
                {
                    step = "unlink_serials_from_sales";
                    await _context.ProductSerials
                        .IgnoreQueryFilters()
                        .Where(ps => ps.TenantId == tenantId && ps.SalesInvoiceId != null)
                        .ExecuteUpdateAsync(s => s.SetProperty(ps => ps.SalesInvoiceId, (Guid?)null), ct);
                }

                if (await TableExistsAsync("installment_schedule_items", ct))
                {
                    step = "delete_installment_schedule_items";
                    deletedCounts["installmentScheduleItems"] = await _context.InstallmentScheduleItems
                        .IgnoreQueryFilters()
                        .Where(i => i.TenantId == tenantId ||
                                    _context.InstallmentContracts.IgnoreQueryFilters()
                                        .Any(c => c.Id == i.ContractId && c.TenantId == tenantId))
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("installment_contracts", ct))
                {
                    step = "delete_installment_contracts";
                    deletedCounts["installmentContracts"] = await _context.InstallmentContracts
                        .IgnoreQueryFilters()
                        .Where(c => c.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("defective_items", ct))
                {
                    step = "delete_defective_items";
                    deletedCounts["defectiveItems"] = await _context.DefectiveItems
                        .IgnoreQueryFilters()
                        .Where(d => d.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("rma_return_requests", ct))
                {
                    step = "delete_rma_return_requests";
                    deletedCounts["rmaReturnRequests"] = await _context.RmaReturnRequests
                        .IgnoreQueryFilters()
                        .Where(r => r.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("warehouse_dispatch_orders", ct))
                {
                    step = "delete_warehouse_dispatch_orders";
                    deletedCounts["warehouseDispatchOrders"] = await _context.WarehouseDispatchOrders
                        .IgnoreQueryFilters()
                        .Where(d => d.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("discount_audit_logs", ct))
                {
                    step = "delete_discount_audit_logs";
                    deletedCounts["discountAuditLogs"] = await _context.DiscountAuditLogs
                        .IgnoreQueryFilters()
                        .Where(d => d.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("sales_quotation_items", ct))
                {
                    step = "delete_sales_quotation_items";
                    deletedCounts["salesQuotationItems"] = await _context.SalesQuotationItems
                        .IgnoreQueryFilters()
                        .Where(i => i.TenantId == tenantId ||
                                    _context.SalesQuotations.IgnoreQueryFilters()
                                        .Any(q => q.Id == i.QuotationId && q.TenantId == tenantId))
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("sales_quotations", ct))
                {
                    step = "delete_sales_quotations";
                    deletedCounts["salesQuotations"] = await _context.SalesQuotations
                        .IgnoreQueryFilters()
                        .Where(q => q.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("delivery_sync_outbox", ct))
                {
                    step = "delete_delivery_sync_outbox";
                    deletedCounts["deliverySyncOutbox"] = await _context.DeliverySyncOutboxes
                        .IgnoreQueryFilters()
                        .Where(o => o.TenantId == tenantId ||
                                    _context.DeliveryShipments.IgnoreQueryFilters()
                                        .Any(ds => ds.Id == o.ShipmentId && ds.TenantId == tenantId))
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("delivery_status_logs", ct))
                {
                    step = "delete_delivery_status_logs";
                    deletedCounts["deliveryStatusLogs"] = await _context.DeliveryStatusLogs
                        .IgnoreQueryFilters()
                        .Where(l => l.TenantId == tenantId ||
                                    _context.DeliveryShipments.IgnoreQueryFilters()
                                        .Any(ds => ds.Id == l.ShipmentId && ds.TenantId == tenantId))
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("delivery_shipment_items", ct))
                {
                    step = "delete_delivery_shipment_items";
                    deletedCounts["deliveryShipmentItems"] = await _context.DeliveryShipmentItems
                        .IgnoreQueryFilters()
                        .Where(dsi => dsi.TenantId == tenantId ||
                                      _context.DeliveryShipments.IgnoreQueryFilters()
                                          .Any(ds => ds.Id == dsi.ShipmentId && ds.TenantId == tenantId))
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("delivery_shipments", ct))
                {
                    step = "delete_delivery_shipments";
                    deletedCounts["deliveryShipments"] = await _context.DeliveryShipments
                        .IgnoreQueryFilters()
                        .Where(ds => ds.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                step = "delete_sales_invoice_items";
                deletedCounts["salesInvoiceItems"] = await _context.SalesInvoiceItems
                    .IgnoreQueryFilters()
                    .Where(i => i.TenantId == tenantId ||
                                _context.SalesInvoices.IgnoreQueryFilters()
                                    .Any(inv => inv.Id == i.InvoiceId && inv.TenantId == tenantId))
                    .ExecuteDeleteAsync(ct);

                step = "delete_sales_invoices";
                deletedCounts["salesInvoices"] = await _context.SalesInvoices
                    .IgnoreQueryFilters()
                    .Where(inv => inv.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                if (await TableExistsAsync("cashier_shifts", ct))
                {
                    step = "delete_cashier_shifts";
                    deletedCounts["cashierShifts"] = await _context.CashierShifts
                        .IgnoreQueryFilters()
                        .Where(cs => cs.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                step = "reset_sales_sequences";
                await ResetSequenceAsync(tenantId, "Invoice", 1000, nowOffsetUtc, resetSequenceKeys, ct);
                await ResetSequenceAsync(tenantId, "SalesReturn", 1000, nowOffsetUtc, resetSequenceKeys, ct);
                await ResetSequenceAsync(tenantId, "DeliveryShipment", 1000, nowOffsetUtc, resetSequenceKeys, ct);
            }

            // 2. Purchases, Purchase Returns, FIFO Batches, Supplier Ledgers (and optionally Suppliers)
            if (effectivePurchases)
            {
                if (!effectiveTreasuryAndExpenses && await TableExistsAsync("treasury_transactions", ct))
                {
                    step = "unlink_treasury_from_purchases";
                    await _context.TreasuryTransactions
                        .IgnoreQueryFilters()
                        .Where(t => t.TenantId == tenantId &&
                                    (t.PurchaseBillId != null || (effectiveSuppliers && t.SupplierId != null)))
                        .ExecuteUpdateAsync(s => s
                            .SetProperty(t => t.PurchaseBillId, (Guid?)null)
                            .SetProperty(t => t.SupplierId, (Guid?)null), ct);
                }

                if (!effectiveProductsAndStock && await TableExistsAsync("product_serials", ct))
                {
                    step = "unlink_serials_from_purchases";
                    await _context.ProductSerials
                        .IgnoreQueryFilters()
                        .Where(ps => ps.TenantId == tenantId &&
                                     (ps.PurchaseBillId != null || (effectiveSuppliers && ps.SupplierId != null)))
                        .ExecuteUpdateAsync(s => s
                            .SetProperty(ps => ps.PurchaseBillId, (Guid?)null)
                            .SetProperty(ps => ps.SupplierId, (Guid?)null), ct);
                }

                if (await TableExistsAsync("purchase_return_items", ct))
                {
                    step = "delete_purchase_return_items";
                    deletedCounts["purchaseReturnItems"] = await _context.PurchaseReturnItems
                        .IgnoreQueryFilters()
                        .Where(i => i.TenantId == tenantId ||
                                    _context.PurchaseReturns.IgnoreQueryFilters()
                                        .Any(r => r.Id == i.ReturnId && r.TenantId == tenantId))
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("inventory_batch_allocations", ct))
                {
                    step = "delete_inventory_batch_allocations";
                    deletedCounts["inventoryBatchAllocations"] = await _context.InventoryBatchAllocations
                        .IgnoreQueryFilters()
                        .Where(a => a.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("purchase_returns", ct))
                {
                    step = "delete_purchase_returns";
                    deletedCounts["purchaseReturns"] = await _context.PurchaseReturns
                        .IgnoreQueryFilters()
                        .Where(r => r.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("fifo_cost_batches", ct))
                {
                    step = "delete_fifo_cost_batches";
                    deletedCounts["fifoCostBatches"] = await _context.FifoCostBatches
                        .IgnoreQueryFilters()
                        .Where(b => b.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                step = "delete_purchase_bill_items";
                deletedCounts["purchaseBillItems"] = await _context.PurchaseBillItems
                    .IgnoreQueryFilters()
                    .Where(i => i.TenantId == tenantId ||
                                _context.PurchaseBills.IgnoreQueryFilters()
                                    .Any(b => b.Id == i.BillId && b.TenantId == tenantId))
                    .ExecuteDeleteAsync(ct);

                step = "delete_purchase_bills";
                deletedCounts["purchaseBills"] = await _context.PurchaseBills
                    .IgnoreQueryFilters()
                    .Where(b => b.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                if (await TableExistsAsync("supplier_ledgers", ct))
                {
                    step = "delete_supplier_ledgers";
                    deletedCounts["supplierLedgers"] = await _context.SupplierLedgers
                        .IgnoreQueryFilters()
                        .Where(l => l.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("purchase_order_items", ct))
                {
                    step = "delete_legacy_purchase_order_items";
                    await _context.Database.ExecuteSqlRawAsync(
                        @"DELETE FROM purchase_order_items
                          WHERE product_id IN (SELECT id FROM products WHERE tenant_id = {0})
                             OR order_id IN (
                                 SELECT id FROM purchase_orders
                                 WHERE supplier_id IN (SELECT id FROM suppliers WHERE tenant_id = {0})
                             );",
                        new object[] { tenantId },
                        ct);
                }

                if (await TableExistsAsync("purchase_orders", ct))
                {
                    step = "delete_legacy_purchase_orders";
                    await _context.Database.ExecuteSqlRawAsync(
                        @"DELETE FROM purchase_orders
                          WHERE supplier_id IN (SELECT id FROM suppliers WHERE tenant_id = {0});",
                        new object[] { tenantId },
                        ct);
                }

                if (effectiveSuppliers)
                {
                    step = "delete_suppliers";
                    deletedCounts["suppliers"] = await _context.Suppliers
                        .IgnoreQueryFilters()
                        .Where(sup => sup.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }
                else
                {
                    step = "zero_suppliers_balance";
                    resetCounts["suppliersBalanceZeroed"] = await _context.Suppliers
                        .IgnoreQueryFilters()
                        .Where(sup => sup.TenantId == tenantId)
                        .ExecuteUpdateAsync(s => s
                            .SetProperty(sup => sup.CurrentBalance, 0m)
                            .SetProperty(sup => sup.UpdatedAt, nowUtc), ct);
                }
            }

            // 3. Treasury & Expenses (keeps CashBoxes structure, zeros balances)
            if (effectiveTreasuryAndExpenses)
            {
                if (!effectiveSalesAndReturns && await TableExistsAsync("driver_cod_settlements", ct))
                {
                    step = "unlink_driver_cod_settlements_from_treasury";
                    await _context.DriverCodSettlements
                        .IgnoreQueryFilters()
                        .Where(dcs => dcs.TenantId == tenantId && dcs.TreasuryTransactionId != null)
                        .ExecuteUpdateAsync(s => s
                            .SetProperty(dcs => dcs.TreasuryTransactionId, (Guid?)null), ct);
                }
                else if (effectiveSalesAndReturns && await TableExistsAsync("driver_cod_settlements", ct))
                {
                    step = "delete_driver_cod_settlements";
                    deletedCounts["driverCodSettlements"] = await _context.DriverCodSettlements
                        .IgnoreQueryFilters()
                        .Where(dcs => dcs.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("treasury_transactions", ct))
                {
                    step = "delete_treasury_transactions";
                    deletedCounts["treasuryTransactions"] = await _context.TreasuryTransactions
                        .IgnoreQueryFilters()
                        .Where(t => t.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("expense_allocations", ct))
                {
                    step = "delete_expense_allocations";
                    deletedCounts["expenseAllocations"] = await _context.ExpenseAllocations
                        .IgnoreQueryFilters()
                        .Where(ea => ea.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("expense_budgets", ct))
                {
                    step = "delete_expense_budgets";
                    deletedCounts["expenseBudgets"] = await _context.ExpenseBudgets
                        .IgnoreQueryFilters()
                        .Where(eb => eb.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("expense_vouchers", ct))
                {
                    step = "unlink_and_delete_expense_vouchers";
                    await _context.ExpenseVouchers
                        .IgnoreQueryFilters()
                        .Where(ev => ev.TenantId == tenantId && ev.ReversalOfExpenseId != null)
                        .ExecuteDeleteAsync(ct);
                    deletedCounts["expenseVouchers"] = await _context.ExpenseVouchers
                        .IgnoreQueryFilters()
                        .Where(ev => ev.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("cash_expenses", ct))
                {
                    step = "delete_cash_expenses";
                    deletedCounts["cashExpenses"] = await _context.CashExpenses
                        .IgnoreQueryFilters()
                        .Where(ce => ce.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("recurring_expenses", ct))
                {
                    step = "delete_recurring_expenses";
                    deletedCounts["recurringExpenses"] = await _context.RecurringExpenses
                        .IgnoreQueryFilters()
                        .Where(re => re.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                step = "zero_cash_boxes_balance";
                resetCounts["cashBoxesBalanceZeroed"] = await _context.CashBoxes
                    .IgnoreQueryFilters()
                    .Where(cb => cb.TenantId == tenantId)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(cb => cb.CurrentBalance, 0m)
                        .SetProperty(cb => cb.UpdatedAt, nowUtc), ct);

                step = "reset_treasury_sequences";
                await ResetSequenceAsync(tenantId, "ReceiptVoucher", 1000, nowOffsetUtc, resetSequenceKeys, ct);
                await ResetSequenceAsync(tenantId, "PaymentVoucher", 1000, nowOffsetUtc, resetSequenceKeys, ct);
                if (effectiveSalesAndReturns)
                {
                    await ResetSequenceAsync(tenantId, "DriverSettlement", 1000, nowOffsetUtc, resetSequenceKeys, ct);
                }
            }

            // 4. Products, Categories, Price Lists, Bundles, Tiers, Stocks, Movements, Serials
            if (effectiveProductsAndStock)
            {
                if (await TableExistsAsync("loyalty_rewards", ct))
                {
                    step = "unlink_loyalty_rewards_products";
                    await _context.LoyaltyRewards
                        .IgnoreQueryFilters()
                        .Where(r => r.TenantId == tenantId && r.ProductId != null)
                        .ExecuteUpdateAsync(s => s.SetProperty(r => r.ProductId, (Guid?)null), ct);
                }

                step = "unlink_customers_price_list";
                await _context.Customers
                    .IgnoreQueryFilters()
                    .Where(c => c.TenantId == tenantId && c.PriceListId != null)
                    .ExecuteUpdateAsync(s => s.SetProperty(c => c.PriceListId, (Guid?)null), ct);

                if (await TableExistsAsync("warehouse_floor_bin_allocations", ct))
                {
                    step = "delete_floor_bin_allocations";
                    deletedCounts["warehouseFloorBinAllocations"] = await _context.WarehouseFloorBinAllocations
                        .IgnoreQueryFilters()
                        .Where(b => b.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("product_serials", ct))
                {
                    step = "delete_product_serials";
                    deletedCounts["productSerials"] = await _context.ProductSerials
                        .IgnoreQueryFilters()
                        .Where(ps => ps.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("opening_balance_equity_entries", ct))
                {
                    step = "delete_opening_balance_equity_entries";
                    deletedCounts["openingBalanceEquityEntries"] = await _context.OpeningBalanceEquityEntries
                        .IgnoreQueryFilters()
                        .Where(e => e.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("opening_balance_batch_items", ct))
                {
                    step = "delete_opening_balance_batch_items";
                    deletedCounts["openingBalanceBatchItems"] = await _context.OpeningBalanceBatchItems
                        .IgnoreQueryFilters()
                        .Where(i => i.TenantId == tenantId ||
                                    _context.OpeningBalanceBatches.IgnoreQueryFilters()
                                        .Any(b => b.Id == i.BatchId && b.TenantId == tenantId))
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("opening_balance_batches", ct))
                {
                    step = "delete_opening_balance_batches";
                    deletedCounts["openingBalanceBatches"] = await _context.OpeningBalanceBatches
                        .IgnoreQueryFilters()
                        .Where(b => b.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("stock_movement_items", ct))
                {
                    step = "delete_stock_movement_items";
                    deletedCounts["stockMovementItems"] = await _context.StockMovementItems
                        .IgnoreQueryFilters()
                        .Where(i => i.TenantId == tenantId ||
                                    _context.StockMovements.IgnoreQueryFilters()
                                        .Any(m => m.Id == i.MovementId && m.TenantId == tenantId))
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("stock_movements", ct))
                {
                    step = "delete_stock_movements";
                    deletedCounts["stockMovements"] = await _context.StockMovements
                        .IgnoreQueryFilters()
                        .Where(m => m.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("inventory_transactions", ct))
                {
                    step = "delete_inventory_transactions";
                    deletedCounts["inventoryTransactions"] = await _context.InventoryTransactions
                        .IgnoreQueryFilters()
                        .Where(t => t.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("inventory_batches", ct))
                {
                    step = "delete_inventory_batches";
                    deletedCounts["inventoryBatches"] = await _context.InventoryBatches
                        .IgnoreQueryFilters()
                        .Where(b => b.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                step = "delete_warehouse_stocks";
                deletedCounts["warehouseStocks"] = await _context.WarehouseStocks
                    .IgnoreQueryFilters()
                    .Where(ws => ws.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                if (await TableExistsAsync("product_quantity_tiers", ct))
                {
                    step = "delete_product_quantity_tiers";
                    deletedCounts["productQuantityTiers"] = await _context.ProductQuantityTiers
                        .IgnoreQueryFilters()
                        .Where(qt => qt.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("product_bundle_items", ct))
                {
                    step = "delete_product_bundle_items";
                    deletedCounts["productBundleItems"] = await _context.ProductBundleItems
                        .IgnoreQueryFilters()
                        .Where(bi => bi.TenantId == tenantId ||
                                     _context.Products.IgnoreQueryFilters()
                                         .Any(p => (p.Id == bi.ParentProductId || p.Id == bi.ComponentProductId) &&
                                                   p.TenantId == tenantId))
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("price_list_items", ct))
                {
                    step = "delete_price_list_items";
                    deletedCounts["priceListItems"] = await _context.PriceListItems
                        .IgnoreQueryFilters()
                        .Where(pli => pli.TenantId == tenantId ||
                                      _context.PriceLists.IgnoreQueryFilters()
                                          .Any(pl => pl.Id == pli.PriceListId && pl.TenantId == tenantId))
                        .ExecuteDeleteAsync(ct);
                }

                // Clear legacy non-EF tables referencing products(id) with ON DELETE RESTRICT
                if (await TableExistsAsync("stock_transactions", ct))
                {
                    step = "delete_legacy_stock_transactions";
                    await _context.Database.ExecuteSqlRawAsync(
                        @"DELETE FROM stock_transactions
                          WHERE product_id IN (SELECT id FROM products WHERE tenant_id = {0});",
                        new object[] { tenantId },
                        ct);
                }

                if (await TableExistsAsync("inventory_audit_ledger", ct))
                {
                    step = "delete_legacy_inventory_audit_ledger";
                    await _context.Database.ExecuteSqlRawAsync(
                        @"DELETE FROM inventory_audit_ledger
                          WHERE tenant_id = {0}
                             OR product_id IN (SELECT id FROM products WHERE tenant_id = {0});",
                        new object[] { tenantId },
                        ct);
                }

                if (await TableExistsAsync("inventory_balances", ct))
                {
                    step = "delete_legacy_inventory_balances";
                    await _context.Database.ExecuteSqlRawAsync(
                        @"DELETE FROM inventory_balances
                          WHERE tenant_id = {0}
                             OR product_id IN (SELECT id FROM products WHERE tenant_id = {0});",
                        new object[] { tenantId },
                        ct);
                }

                // Clear any remaining child references linked specifically to this tenant's products
                step = "delete_orphan_product_refs";
                await _context.SalesInvoiceItems
                    .IgnoreQueryFilters()
                    .Where(i => _context.Products.IgnoreQueryFilters()
                        .Any(p => p.Id == i.ProductId && p.TenantId == tenantId))
                    .ExecuteDeleteAsync(ct);

                await _context.PurchaseBillItems
                    .IgnoreQueryFilters()
                    .Where(i => _context.Products.IgnoreQueryFilters()
                        .Any(p => p.Id == i.ProductId && p.TenantId == tenantId))
                    .ExecuteDeleteAsync(ct);

                step = "delete_products";
                deletedCounts["products"] = await _context.Products
                    .IgnoreQueryFilters()
                    .Where(p => p.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                if (await TableExistsAsync("price_lists", ct))
                {
                    step = "delete_price_lists";
                    deletedCounts["priceLists"] = await _context.PriceLists
                        .IgnoreQueryFilters()
                        .Where(pl => pl.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                step = "delete_categories";
                deletedCounts["categories"] = await _context.Categories
                    .IgnoreQueryFilters()
                    .Where(cat => cat.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                step = "reset_inventory_sequences";
                await ResetSequenceAsync(tenantId, "Product", 1000, nowOffsetUtc, resetSequenceKeys, ct);
                await ResetSequenceAsync(tenantId, "StockTransfer", 1000, nowOffsetUtc, resetSequenceKeys, ct);
            }

            // 5. Customers & Loyalty (keeps default walk-in cash customer, zeroes its balance/points)
            if (effectiveCustomersAndLoyalty)
            {
                if (!effectiveTreasuryAndExpenses && await TableExistsAsync("treasury_transactions", ct))
                {
                    step = "unlink_treasury_from_customers";
                    await _context.TreasuryTransactions
                        .IgnoreQueryFilters()
                        .Where(t => t.TenantId == tenantId && t.CustomerId != null)
                        .ExecuteUpdateAsync(s => s.SetProperty(t => t.CustomerId, (Guid?)null), ct);
                }

                if (!effectiveProductsAndStock && await TableExistsAsync("product_serials", ct))
                {
                    step = "unlink_serials_from_customers";
                    await _context.ProductSerials
                        .IgnoreQueryFilters()
                        .Where(ps => ps.TenantId == tenantId && ps.CustomerId != null)
                        .ExecuteUpdateAsync(s => s.SetProperty(ps => ps.CustomerId, (Guid?)null), ct);
                }

                if (await TableExistsAsync("loyalty_redemption_vouchers", ct))
                {
                    step = "delete_loyalty_redemption_vouchers";
                    deletedCounts["loyaltyRedemptionVouchers"] = await _context.LoyaltyRedemptionVouchers
                        .IgnoreQueryFilters()
                        .Where(v => v.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("loyalty_transactions", ct))
                {
                    step = "delete_loyalty_transactions";
                    deletedCounts["loyaltyTransactions"] = await _context.LoyaltyTransactions
                        .IgnoreQueryFilters()
                        .Where(lt => lt.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("loyalty_notifications", ct))
                {
                    step = "delete_loyalty_notifications";
                    deletedCounts["loyaltyNotifications"] = await _context.LoyaltyNotifications
                        .IgnoreQueryFilters()
                        .Where(n => n.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("loyalty_push_subscriptions", ct))
                {
                    step = "delete_loyalty_push_subscriptions";
                    deletedCounts["loyaltyPushSubscriptions"] = await _context.LoyaltyPushSubscriptions
                        .IgnoreQueryFilters()
                        .Where(ps => ps.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("customer_ledgers", ct))
                {
                    step = "delete_customer_ledgers";
                    deletedCounts["customerLedgers"] = await _context.CustomerLedgers
                        .IgnoreQueryFilters()
                        .Where(cl => cl.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                step = "delete_customers";
                deletedCounts["customers"] = await _context.Customers
                    .IgnoreQueryFilters()
                    .Where(c => c.TenantId == tenantId && !c.IsDefaultCashCustomer)
                    .ExecuteDeleteAsync(ct);

                step = "reset_walk_in_customers";
                resetCounts["walkInCustomersReset"] = await _context.Customers
                    .IgnoreQueryFilters()
                    .Where(c => c.TenantId == tenantId && c.IsDefaultCashCustomer)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(c => c.CurrentBalance, 0m)
                        .SetProperty(c => c.LoyaltyPointsBalance, 0m)
                        .SetProperty(c => c.PendingLoyaltyPointsBalance, 0m)
                        .SetProperty(c => c.UpdatedAt, nowUtc), ct);

                step = "reset_customer_sequences";
                await ResetSequenceAsync(tenantId, "Customer", 1000, nowOffsetUtc, resetSequenceKeys, ct);
                await ResetSequenceAsync(tenantId, "LoyaltyCard", 1000, nowOffsetUtc, resetSequenceKeys, ct);
            }

            // 6. Partners & Partner Transactions
            if (effectivePartners)
            {
                if (await TableExistsAsync("partner_transactions", ct))
                {
                    step = "delete_partner_transactions";
                    deletedCounts["partnerTransactions"] = await _context.PartnerTransactions
                        .IgnoreQueryFilters()
                        .Where(pt => pt.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }

                if (await TableExistsAsync("partners", ct))
                {
                    step = "delete_partners";
                    deletedCounts["partners"] = await _context.Partners
                        .IgnoreQueryFilters()
                        .Where(p => p.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }
            }

            var summary = new SelectiveTenantResetSummaryDto(
                effectiveSalesAndReturns,
                effectivePurchases,
                effectiveSuppliers,
                effectiveTreasuryAndExpenses,
                effectiveProductsAndStock,
                effectiveCustomersAndLoyalty,
                effectivePartners,
                deletedCounts,
                resetCounts,
                resetSequenceKeys,
                nowOffsetUtc);

            step = "write_audit_log";
            _auditLogService.QueueLog(
                "TENANT_SELECTIVE_RESET",
                "Tenant",
                tenantId.ToString(),
                oldValues: null,
                newValues: summary,
                tenantIdOverride: tenantId,
                userIdOverride: callerUserId.ToString(),
                usernameOverride: callerUsername);

            await _context.SaveChangesAsync(ct);
            step = "commit_transaction";
            await transaction.CommitAsync(ct);

            await PublishPostResetEventsAsync(tenantId, summary, ct);

            return ApiResponse<SelectiveTenantResetSummaryDto>.Ok(summary);
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync(ct);

            var pgEx = FindPostgresException(ex);
            _logger.LogError(
                ex,
                "Selective tenant reset failed for tenant {TenantId} at step {Step} (SqlState={SqlState}, Table={Table}, Constraint={Constraint})",
                tenantId,
                step,
                pgEx?.SqlState ?? "N/A",
                pgEx?.TableName ?? "N/A",
                pgEx?.ConstraintName ?? "N/A");

            var (errorCode, metadata) = MapResetFailure(step, ex);
            return ApiResponse<SelectiveTenantResetSummaryDto>.Fail(
                errorCode,
                "SYSTEM",
                metadata);
        }
    }

    internal static (string ErrorCode, Dictionary<string, object> Metadata) MapResetFailure(string step, Exception ex)
    {
        var pgEx = FindPostgresException(ex);
        var metadata = new Dictionary<string, object>
        {
            ["step"] = step,
            ["sqlState"] = pgEx?.SqlState ?? ex.GetType().Name
        };
        if (!string.IsNullOrWhiteSpace(pgEx?.TableName))
        {
            metadata["table"] = pgEx.TableName;
        }
        if (!string.IsNullOrWhiteSpace(pgEx?.ConstraintName))
        {
            metadata["constraint"] = pgEx.ConstraintName;
        }

        var errorCode = pgEx?.SqlState switch
        {
            PostgresErrorCodes.RestrictViolation or PostgresErrorCodes.ForeignKeyViolation => "ERR_RESET_DEPENDENCY_CONFLICT",
            PostgresErrorCodes.RaiseException => "ERR_RESET_IMMUTABILITY_BLOCKED",
            _ => "ERR_TENANT_RESET_FAILED"
        };

        return (errorCode, metadata);
    }

    private static PostgresException? FindPostgresException(Exception? ex)
    {
        while (ex != null)
        {
            if (ex is PostgresException pg)
            {
                return pg;
            }
            ex = ex.InnerException;
        }
        return null;
    }

    private async Task<bool> TableExistsAsync(string tableName, CancellationToken ct)
    {
        var conn = _context.Database.GetDbConnection();
        if (conn.State != ConnectionState.Open)
        {
            await conn.OpenAsync(ct);
        }

        await using var cmd = conn.CreateCommand();
        cmd.Transaction = _context.Database.CurrentTransaction?.GetDbTransaction();
        cmd.CommandText =
            "SELECT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = @tbl);";
        var param = cmd.CreateParameter();
        param.ParameterName = "@tbl";
        param.Value = tableName;
        cmd.Parameters.Add(param);

        var scalar = await cmd.ExecuteScalarAsync(ct);
        return scalar is true || (scalar != null && Convert.ToBoolean(scalar));
    }

    private async Task ResetSequenceAsync(
        Guid tenantId,
        string entityKey,
        long defaultLastNumber,
        DateTimeOffset nowOffsetUtc,
        List<string> resetKeys,
        CancellationToken ct)
    {
        if (await TableExistsAsync("tenant_sequences", ct))
        {
            await _context.TenantSequences
                .Where(ts => ts.TenantId == tenantId && ts.EntityKey == entityKey)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(ts => ts.LastNumber, defaultLastNumber)
                    .SetProperty(ts => ts.UpdatedAt, nowOffsetUtc), ct);
            resetKeys.Add(entityKey);
        }
    }

    private async Task PublishPostResetEventsAsync(
        Guid tenantId,
        SelectiveTenantResetSummaryDto summary,
        CancellationToken ct)
    {
        if (summary.SalesAndReturns || summary.Purchases || summary.TreasuryAndExpenses || summary.Partners)
        {
            await _realtimePublisher.PublishTenantEventAsync(
                tenantId,
                RealtimeEventTypes.InvoiceOrTreasuryUpdated,
                "tenant-reset",
                ct);
        }

        if (summary.ProductsAndStock)
        {
            await _realtimePublisher.PublishTenantEventAsync(
                tenantId,
                RealtimeEventTypes.InventoryUpdated,
                "tenant-reset",
                ct);
        }

        if (summary.CustomersAndLoyalty)
        {
            await _realtimePublisher.PublishTenantEventAsync(
                tenantId,
                RealtimeEventTypes.LoyaltyUpdated,
                "tenant-reset",
                ct);
            await _realtimePublisher.PublishLoyaltyStoreEventAsync(
                tenantId,
                "tenant-reset",
                ct);
        }
    }
}
