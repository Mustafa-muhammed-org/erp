using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;
using Microsoft.EntityFrameworkCore;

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

        // Enforce relational dependencies cleanly so FK constraints never fail or leave orphaned data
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

        await using var transaction = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            // 1. Sales, Returns, Quotations, Installments, Dispatch Orders, Shifts
            if (effectiveSalesAndReturns)
            {
                if (!effectiveCustomersAndLoyalty)
                {
                    await _context.LoyaltyTransactions
                        .IgnoreQueryFilters()
                        .Where(lt => lt.TenantId == tenantId && (lt.InvoiceId != null || lt.ReturnId != null))
                        .ExecuteUpdateAsync(s => s
                            .SetProperty(lt => lt.InvoiceId, (Guid?)null)
                            .SetProperty(lt => lt.ReturnId, (Guid?)null), ct);
                }

                if (!effectiveProductsAndStock)
                {
                    await _context.ProductSerials
                        .IgnoreQueryFilters()
                        .Where(ps => ps.TenantId == tenantId && ps.SalesInvoiceId != null)
                        .ExecuteUpdateAsync(s => s.SetProperty(ps => ps.SalesInvoiceId, (Guid?)null), ct);
                }

                deletedCounts["installmentScheduleItems"] = await _context.InstallmentScheduleItems
                    .IgnoreQueryFilters()
                    .Where(i => i.TenantId == tenantId ||
                                _context.InstallmentContracts.IgnoreQueryFilters()
                                    .Any(c => c.Id == i.ContractId && c.TenantId == tenantId))
                    .ExecuteDeleteAsync(ct);

                deletedCounts["installmentContracts"] = await _context.InstallmentContracts
                    .IgnoreQueryFilters()
                    .Where(c => c.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                deletedCounts["defectiveItems"] = await _context.DefectiveItems
                    .IgnoreQueryFilters()
                    .Where(d => d.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                deletedCounts["rmaReturnRequests"] = await _context.RmaReturnRequests
                    .IgnoreQueryFilters()
                    .Where(r => r.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                deletedCounts["warehouseDispatchOrders"] = await _context.WarehouseDispatchOrders
                    .IgnoreQueryFilters()
                    .Where(d => d.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                deletedCounts["discountAuditLogs"] = await _context.DiscountAuditLogs
                    .IgnoreQueryFilters()
                    .Where(d => d.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                deletedCounts["salesQuotationItems"] = await _context.SalesQuotationItems
                    .IgnoreQueryFilters()
                    .Where(i => i.TenantId == tenantId ||
                                _context.SalesQuotations.IgnoreQueryFilters()
                                    .Any(q => q.Id == i.QuotationId && q.TenantId == tenantId))
                    .ExecuteDeleteAsync(ct);

                deletedCounts["salesQuotations"] = await _context.SalesQuotations
                    .IgnoreQueryFilters()
                    .Where(q => q.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                deletedCounts["salesInvoiceItems"] = await _context.SalesInvoiceItems
                    .IgnoreQueryFilters()
                    .Where(i => i.TenantId == tenantId ||
                                _context.SalesInvoices.IgnoreQueryFilters()
                                    .Any(inv => inv.Id == i.InvoiceId && inv.TenantId == tenantId))
                    .ExecuteDeleteAsync(ct);

                deletedCounts["salesInvoices"] = await _context.SalesInvoices
                    .IgnoreQueryFilters()
                    .Where(inv => inv.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                deletedCounts["cashierShifts"] = await _context.CashierShifts
                    .IgnoreQueryFilters()
                    .Where(cs => cs.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                await ResetSequenceAsync(tenantId, "Invoice", 1000, nowOffsetUtc, resetSequenceKeys, ct);
                await ResetSequenceAsync(tenantId, "SalesReturn", 1000, nowOffsetUtc, resetSequenceKeys, ct);
            }

            // 2. Purchases, Purchase Returns, FIFO Batches, Supplier Ledgers (and optionally Suppliers)
            if (effectivePurchases)
            {
                if (!effectiveTreasuryAndExpenses)
                {
                    await _context.TreasuryTransactions
                        .IgnoreQueryFilters()
                        .Where(t => t.TenantId == tenantId &&
                                    (t.PurchaseBillId != null || (effectiveSuppliers && t.SupplierId != null)))
                        .ExecuteUpdateAsync(s => s
                            .SetProperty(t => t.PurchaseBillId, (Guid?)null)
                            .SetProperty(t => t.SupplierId, (Guid?)null), ct);
                }

                if (!effectiveProductsAndStock)
                {
                    await _context.ProductSerials
                        .IgnoreQueryFilters()
                        .Where(ps => ps.TenantId == tenantId &&
                                     (ps.PurchaseBillId != null || (effectiveSuppliers && ps.SupplierId != null)))
                        .ExecuteUpdateAsync(s => s
                            .SetProperty(ps => ps.PurchaseBillId, (Guid?)null)
                            .SetProperty(ps => ps.SupplierId, (Guid?)null), ct);
                }

                deletedCounts["purchaseReturnItems"] = await _context.PurchaseReturnItems
                    .IgnoreQueryFilters()
                    .Where(i => i.TenantId == tenantId ||
                                _context.PurchaseReturns.IgnoreQueryFilters()
                                    .Any(r => r.Id == i.ReturnId && r.TenantId == tenantId))
                    .ExecuteDeleteAsync(ct);

                deletedCounts["purchaseReturns"] = await _context.PurchaseReturns
                    .IgnoreQueryFilters()
                    .Where(r => r.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                deletedCounts["fifoCostBatches"] = await _context.FifoCostBatches
                    .IgnoreQueryFilters()
                    .Where(b => b.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                deletedCounts["purchaseBillItems"] = await _context.PurchaseBillItems
                    .IgnoreQueryFilters()
                    .Where(i => i.TenantId == tenantId ||
                                _context.PurchaseBills.IgnoreQueryFilters()
                                    .Any(b => b.Id == i.BillId && b.TenantId == tenantId))
                    .ExecuteDeleteAsync(ct);

                deletedCounts["purchaseBills"] = await _context.PurchaseBills
                    .IgnoreQueryFilters()
                    .Where(b => b.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                deletedCounts["supplierLedgers"] = await _context.SupplierLedgers
                    .IgnoreQueryFilters()
                    .Where(l => l.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                if (effectiveSuppliers)
                {
                    deletedCounts["suppliers"] = await _context.Suppliers
                        .IgnoreQueryFilters()
                        .Where(sup => sup.TenantId == tenantId)
                        .ExecuteDeleteAsync(ct);
                }
                else
                {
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
                deletedCounts["treasuryTransactions"] = await _context.TreasuryTransactions
                    .IgnoreQueryFilters()
                    .Where(t => t.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                deletedCounts["expenseVouchers"] = await _context.ExpenseVouchers
                    .IgnoreQueryFilters()
                    .Where(ev => ev.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                deletedCounts["cashExpenses"] = await _context.CashExpenses
                    .IgnoreQueryFilters()
                    .Where(ce => ce.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                deletedCounts["recurringExpenses"] = await _context.RecurringExpenses
                    .IgnoreQueryFilters()
                    .Where(re => re.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                resetCounts["cashBoxesBalanceZeroed"] = await _context.CashBoxes
                    .IgnoreQueryFilters()
                    .Where(cb => cb.TenantId == tenantId)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(cb => cb.CurrentBalance, 0m)
                        .SetProperty(cb => cb.UpdatedAt, nowUtc), ct);

                await ResetSequenceAsync(tenantId, "ReceiptVoucher", 1000, nowOffsetUtc, resetSequenceKeys, ct);
                await ResetSequenceAsync(tenantId, "PaymentVoucher", 1000, nowOffsetUtc, resetSequenceKeys, ct);
            }

            // 4. Products, Categories, Price Lists, Bundles, Tiers, Stocks, Movements, Serials
            if (effectiveProductsAndStock)
            {
                await _context.LoyaltyRewards
                    .IgnoreQueryFilters()
                    .Where(r => r.TenantId == tenantId && r.ProductId != null)
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.ProductId, (Guid?)null), ct);

                await _context.Customers
                    .IgnoreQueryFilters()
                    .Where(c => c.TenantId == tenantId && c.PriceListId != null)
                    .ExecuteUpdateAsync(s => s.SetProperty(c => c.PriceListId, (Guid?)null), ct);

                deletedCounts["warehouseFloorBinAllocations"] = await _context.WarehouseFloorBinAllocations
                    .IgnoreQueryFilters()
                    .Where(b => b.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                deletedCounts["productSerials"] = await _context.ProductSerials
                    .IgnoreQueryFilters()
                    .Where(ps => ps.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                deletedCounts["stockMovementItems"] = await _context.StockMovementItems
                    .IgnoreQueryFilters()
                    .Where(i => i.TenantId == tenantId ||
                                _context.StockMovements.IgnoreQueryFilters()
                                    .Any(m => m.Id == i.MovementId && m.TenantId == tenantId))
                    .ExecuteDeleteAsync(ct);

                deletedCounts["stockMovements"] = await _context.StockMovements
                    .IgnoreQueryFilters()
                    .Where(m => m.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                deletedCounts["inventoryTransactions"] = await _context.InventoryTransactions
                    .IgnoreQueryFilters()
                    .Where(t => t.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                deletedCounts["warehouseStocks"] = await _context.WarehouseStocks
                    .IgnoreQueryFilters()
                    .Where(ws => ws.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                deletedCounts["productQuantityTiers"] = await _context.ProductQuantityTiers
                    .IgnoreQueryFilters()
                    .Where(qt => qt.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                deletedCounts["productBundleItems"] = await _context.ProductBundleItems
                    .IgnoreQueryFilters()
                    .Where(bi => bi.TenantId == tenantId ||
                                 _context.Products.IgnoreQueryFilters()
                                     .Any(p => p.Id == bi.ParentProductId && p.TenantId == tenantId))
                    .ExecuteDeleteAsync(ct);

                deletedCounts["priceListItems"] = await _context.PriceListItems
                    .IgnoreQueryFilters()
                    .Where(pli => pli.TenantId == tenantId ||
                                  _context.PriceLists.IgnoreQueryFilters()
                                      .Any(pl => pl.Id == pli.PriceListId && pl.TenantId == tenantId))
                    .ExecuteDeleteAsync(ct);

                deletedCounts["products"] = await _context.Products
                    .IgnoreQueryFilters()
                    .Where(p => p.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                deletedCounts["priceLists"] = await _context.PriceLists
                    .IgnoreQueryFilters()
                    .Where(pl => pl.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                deletedCounts["categories"] = await _context.Categories
                    .IgnoreQueryFilters()
                    .Where(cat => cat.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                await ResetSequenceAsync(tenantId, "Product", 1000, nowOffsetUtc, resetSequenceKeys, ct);
                await ResetSequenceAsync(tenantId, "StockTransfer", 1000, nowOffsetUtc, resetSequenceKeys, ct);
            }

            // 5. Customers & Loyalty (keeps default walk-in cash customer, zeroes its balance/points)
            if (effectiveCustomersAndLoyalty)
            {
                if (!effectiveTreasuryAndExpenses)
                {
                    await _context.TreasuryTransactions
                        .IgnoreQueryFilters()
                        .Where(t => t.TenantId == tenantId && t.CustomerId != null)
                        .ExecuteUpdateAsync(s => s.SetProperty(t => t.CustomerId, (Guid?)null), ct);
                }

                if (!effectiveProductsAndStock)
                {
                    await _context.ProductSerials
                        .IgnoreQueryFilters()
                        .Where(ps => ps.TenantId == tenantId && ps.CustomerId != null)
                        .ExecuteUpdateAsync(s => s.SetProperty(ps => ps.CustomerId, (Guid?)null), ct);
                }

                deletedCounts["loyaltyRedemptionVouchers"] = await _context.LoyaltyRedemptionVouchers
                    .IgnoreQueryFilters()
                    .Where(v => v.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                deletedCounts["loyaltyTransactions"] = await _context.LoyaltyTransactions
                    .IgnoreQueryFilters()
                    .Where(lt => lt.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                deletedCounts["loyaltyNotifications"] = await _context.LoyaltyNotifications
                    .IgnoreQueryFilters()
                    .Where(n => n.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                deletedCounts["loyaltyPushSubscriptions"] = await _context.LoyaltyPushSubscriptions
                    .IgnoreQueryFilters()
                    .Where(ps => ps.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                deletedCounts["customerLedgers"] = await _context.CustomerLedgers
                    .IgnoreQueryFilters()
                    .Where(cl => cl.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                deletedCounts["customers"] = await _context.Customers
                    .IgnoreQueryFilters()
                    .Where(c => c.TenantId == tenantId && !c.IsDefaultCashCustomer)
                    .ExecuteDeleteAsync(ct);

                resetCounts["walkInCustomersReset"] = await _context.Customers
                    .IgnoreQueryFilters()
                    .Where(c => c.TenantId == tenantId && c.IsDefaultCashCustomer)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(c => c.CurrentBalance, 0m)
                        .SetProperty(c => c.LoyaltyPointsBalance, 0m)
                        .SetProperty(c => c.PendingLoyaltyPointsBalance, 0m)
                        .SetProperty(c => c.UpdatedAt, nowUtc), ct);

                await ResetSequenceAsync(tenantId, "Customer", 1000, nowOffsetUtc, resetSequenceKeys, ct);
                await ResetSequenceAsync(tenantId, "LoyaltyCard", 1000, nowOffsetUtc, resetSequenceKeys, ct);
            }

            // 6. Partners & Partner Transactions
            if (effectivePartners)
            {
                deletedCounts["partnerTransactions"] = await _context.PartnerTransactions
                    .IgnoreQueryFilters()
                    .Where(pt => pt.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);

                deletedCounts["partners"] = await _context.Partners
                    .IgnoreQueryFilters()
                    .Where(p => p.TenantId == tenantId)
                    .ExecuteDeleteAsync(ct);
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
            await transaction.CommitAsync(ct);

            await PublishPostResetEventsAsync(tenantId, summary, ct);

            return ApiResponse<SelectiveTenantResetSummaryDto>.Ok(summary);
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync(ct);
            _logger.LogError(ex, "Selective tenant reset failed for tenant {TenantId}", tenantId);
            return ApiResponse<SelectiveTenantResetSummaryDto>.Fail("ERR_TENANT_RESET_FAILED", "SYSTEM");
        }
    }

    private async Task ResetSequenceAsync(
        Guid tenantId,
        string entityKey,
        long defaultLastNumber,
        DateTimeOffset nowOffsetUtc,
        List<string> resetKeys,
        CancellationToken ct)
    {
        await _context.TenantSequences
            .Where(ts => ts.TenantId == tenantId && ts.EntityKey == entityKey)
            .ExecuteUpdateAsync(s => s
                .SetProperty(ts => ts.LastNumber, defaultLastNumber)
                .SetProperty(ts => ts.UpdatedAt, nowOffsetUtc), ct);
        resetKeys.Add(entityKey);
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
