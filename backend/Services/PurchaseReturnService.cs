using Microsoft.EntityFrameworkCore;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;

namespace ERP.Warehouse.Api.Services;

public interface IPurchaseReturnService
{
    Task<List<PurchaseReturnDto>> GetReturnsAsync(Guid? supplierId, string? status, DateTime? fromDate, DateTime? toDate);
    Task<PurchaseReturnDto?> GetReturnByIdAsync(Guid id);
    Task<List<ReturnableBillItemDto>> GetReturnableItemsAsync(Guid purchaseBillId);
    Task<ApiResponse<PurchaseReturnDto>> CreateReturnAsync(CreatePurchaseReturnRequest request, string? createdBy);
    Task<ApiResponse<PurchaseReturnDto>> ApproveReturnAsync(Guid id, ApprovePurchaseReturnRequest request, string? approvedBy);
}

public class PurchaseReturnService : IPurchaseReturnService
{
    private const string RefundMethodSupplierCredit = "SUPPLIER_CREDIT";
    private const string RefundMethodCashRefund = "CASH_REFUND";
    private const string RefundMethodBankRefund = "BANK_REFUND";
    private const string ReturnCurrency = "IQD";

    private readonly AppDbContext _context;
    private readonly ILogger<PurchaseReturnService> _logger;
    private readonly IBranchContextService? _branchContext;
    private readonly IInventoryCostService _costService;
    private readonly ITenantSequenceGenerator _sequenceGenerator;

    public PurchaseReturnService(
        AppDbContext context,
        ILogger<PurchaseReturnService> logger,
        IInventoryCostService costService,
        ITenantSequenceGenerator sequenceGenerator,
        IBranchContextService? branchContext = null)
    {
        _context = context;
        _logger = logger;
        _costService = costService;
        _sequenceGenerator = sequenceGenerator;
        _branchContext = branchContext;
    }

    public async Task<List<PurchaseReturnDto>> GetReturnsAsync(Guid? supplierId, string? status, DateTime? fromDate, DateTime? toDate)
    {
        var query = _context.PurchaseReturns
            .Include(r => r.Supplier)
            .Include(r => r.Warehouse)
            .Include(r => r.OriginalBill)
            .Include(r => r.CashBox)
            .Include(r => r.Items)
            .AsNoTracking()
            .AsQueryable();

        if (_branchContext != null)
        {
            var branchAccess = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: false, allowAllBranchesMode: false);
            if (!branchAccess.Success || !branchAccess.EffectiveBranchId.HasValue)
            {
                return new List<PurchaseReturnDto>();
            }
            var eff = branchAccess.EffectiveBranchId.Value;
            var scope = await _branchContext.ResolveAccessibleWarehousesAsync(branchAccess.TenantId, eff);
            var accessibleWhIds = scope.AccessibleWarehouseIds;
            query = query.Where(r =>
                (r.OriginalBill != null && r.OriginalBill.BranchId == eff) ||
                accessibleWhIds.Contains(r.WarehouseId));
        }

        if (supplierId.HasValue)
        {
            query = query.Where(r => r.SupplierId == supplierId.Value);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            var s = status.Trim().ToUpper();
            query = query.Where(r => r.Status == s);
        }

        if (fromDate.HasValue)
        {
            var f = fromDate.Value.ToUniversalTime();
            query = query.Where(r => r.ReturnDate >= f);
        }

        if (toDate.HasValue)
        {
            var t = toDate.Value.ToUniversalTime();
            query = query.Where(r => r.ReturnDate <= t);
        }

        var list = await query
            .OrderByDescending(r => r.ReturnDate)
            .ToListAsync();

        return list.Select(MapToDto).ToList();
    }

    public async Task<PurchaseReturnDto?> GetReturnByIdAsync(Guid id)
    {
        var r = await _context.PurchaseReturns
            .Include(x => x.Supplier)
            .Include(x => x.Warehouse)
            .Include(x => x.CashBox)
            .Include(x => x.Items)
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id);

        return r == null ? null : MapToDto(r);
    }

    public async Task<List<ReturnableBillItemDto>> GetReturnableItemsAsync(Guid purchaseBillId)
    {
        var bill = await _context.PurchaseBills
            .Include(b => b.Items)
            .ThenInclude(i => i.Product)
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == purchaseBillId);

        if (bill == null) return new List<ReturnableBillItemDto>();

        // Query historical returned items for this bill
        var returnedAggregates = await _context.PurchaseReturnItems
            .Where(pri => pri.Return != null && pri.Return.OriginalBillId == purchaseBillId && pri.Return.Status != "CANCELLED")
            .GroupBy(pri => pri.PurchaseBillItemId)
            .Select(g => new { BillItemId = g.Key, TotalReturned = g.Sum(x => x.ReturnQuantity) })
            .ToDictionaryAsync(x => x.BillItemId, x => x.TotalReturned);

        return bill.Items.Select(item =>
        {
            returnedAggregates.TryGetValue(item.Id, out var previouslyReturned);
            var purchasedQty = (decimal)item.Quantity;
            var availableToReturn = Math.Max(0, purchasedQty - previouslyReturned);

            return new ReturnableBillItemDto(
                PurchaseBillItemId: item.Id,
                ProductId: item.ProductId,
                ProductSku: item.ItemSku,
                ProductBarcode: item.ItemBarcode,
                ProductName: item.ItemName,
                UnitOfMeasure: item.UnitOfMeasure,
                PurchasedQuantity: purchasedQty,
                PreviouslyReturnedQuantity: previouslyReturned,
                AvailableToReturnQuantity: availableToReturn,
                UnitCost: item.UnitCost,
                RequiresSerialNumber: item.Product?.RequiresSerialNumber ?? false
            );
        }).ToList();
    }

    public async Task<ApiResponse<PurchaseReturnDto>> CreateReturnAsync(CreatePurchaseReturnRequest request, string? createdBy)
    {
        if (request.Items == null || request.Items.Count == 0)
        {
            return ApiResponse<PurchaseReturnDto>.Fail("ERR_RETURN_EMPTY_ITEMS", "PURCHASES");
        }

        var refundMethod = (request.RefundMethod ?? string.Empty).Trim().ToUpperInvariant();
        if (refundMethod == RefundMethodBankRefund)
        {
            return ApiResponse<PurchaseReturnDto>.Fail("ERR_REFUND_METHOD_NOT_SUPPORTED", "PURCHASES",
                new Dictionary<string, object> { ["refundMethod"] = refundMethod });
        }
        if (refundMethod != RefundMethodSupplierCredit && refundMethod != RefundMethodCashRefund)
        {
            return ApiResponse<PurchaseReturnDto>.Fail("ERR_INVALID_REFUND_METHOD", "PURCHASES");
        }

        // Purchase bills carry no currency of their own: they are recorded in the system currency,
        // so a return against one is too. A client asking for another currency is refused, not ignored.
        var requestedCurrency = string.IsNullOrWhiteSpace(request.Currency)
            ? ReturnCurrency
            : request.Currency.Trim().ToUpperInvariant();
        if (requestedCurrency != ReturnCurrency)
        {
            return ApiResponse<PurchaseReturnDto>.Fail("ERR_CURRENCY_MISMATCH", "PURCHASES",
                new Dictionary<string, object> { ["expected"] = ReturnCurrency, ["actual"] = requestedCurrency });
        }

        if (refundMethod == RefundMethodCashRefund && (!request.CashBoxId.HasValue || request.CashBoxId.Value == Guid.Empty))
        {
            return ApiResponse<PurchaseReturnDto>.Fail("ERR_RETURN_CASHBOX_REQUIRED", "PURCHASES");
        }

        var requestedQtyByBillItem = new Dictionary<Guid, decimal>();
        foreach (var reqItem in request.Items)
        {
            if (reqItem.ReturnQuantity <= 0)
            {
                return ApiResponse<PurchaseReturnDto>.Fail("ERR_INVALID_RETURN_QTY", "PURCHASES");
            }
            // Warehouse stock and bill lines are whole units; a fractional return cannot be booked.
            if (decimal.Truncate(reqItem.ReturnQuantity) != reqItem.ReturnQuantity)
            {
                return ApiResponse<PurchaseReturnDto>.Fail("ERR_RETURN_QTY_MUST_BE_WHOLE", "PURCHASES",
                    new Dictionary<string, object> { ["requestedReturnQty"] = reqItem.ReturnQuantity });
            }
            requestedQtyByBillItem[reqItem.PurchaseBillItemId] =
                requestedQtyByBillItem.GetValueOrDefault(reqItem.PurchaseBillItemId) + reqItem.ReturnQuantity;
        }

        var bill = await _context.PurchaseBills
            .Include(b => b.Items)
            .Include(b => b.Supplier)
            .FirstOrDefaultAsync(b => b.Id == request.OriginalBillId);

        if (bill == null)
        {
            return ApiResponse<PurchaseReturnDto>.Fail("ERR_PURCHASE_BILL_NOT_FOUND", "PURCHASES");
        }

        if (bill.BillStatus != "POSTED")
        {
            return ApiResponse<PurchaseReturnDto>.Fail("ERR_BILL_NOT_POSTED", "PURCHASES",
                new Dictionary<string, object> { ["billStatus"] = bill.BillStatus });
        }

        if (bill.ReceivingStatus != PurchaseReceivingStatuses.Received
            && bill.ReceivingStatus != PurchaseReceivingStatuses.ReceivedWithDiscrepancy)
        {
            return ApiResponse<PurchaseReturnDto>.Fail("ERR_BILL_NOT_RECEIVED", "PURCHASES",
                new Dictionary<string, object> { ["receivingStatus"] = bill.ReceivingStatus });
        }

        var tenantId = bill.TenantId ?? _context.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return ApiResponse<PurchaseReturnDto>.Fail("ERR_TENANT_REQUIRED", "SECURITY");
        }

        if (_branchContext != null)
        {
            var branchAccess = await _branchContext.ResolveBranchContextAsync(bill.BranchId, requireSingleBranch: true);
            if (!branchAccess.Success || !branchAccess.EffectiveBranchId.HasValue)
            {
                return ApiResponse<PurchaseReturnDto>.Fail(branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED", branchAccess.Domain ?? "BRANCH");
            }
            var scope = await _branchContext.ResolveAccessibleWarehousesAsync(branchAccess.TenantId, branchAccess.EffectiveBranchId.Value);
            if (!scope.AccessibleWarehouseIds.Contains(request.WarehouseId))
            {
                return ApiResponse<PurchaseReturnDto>.Fail("ERR_WAREHOUSE_NOT_LINKED_TO_BRANCH", "BRANCH");
            }
        }

        var warehouse = await _context.Warehouses
            .FirstOrDefaultAsync(w => w.Id == request.WarehouseId && w.IsActive);
        if (warehouse == null)
        {
            return ApiResponse<PurchaseReturnDto>.Fail("ERR_WAREHOUSE_NOT_FOUND", "INVENTORY");
        }

        if (refundMethod == RefundMethodCashRefund)
        {
            var cashBox = await _context.CashBoxes
                .AsNoTracking()
                .Where(cb => cb.Id == request.CashBoxId!.Value && cb.IsActive)
                .Select(cb => new { cb.Currency })
                .FirstOrDefaultAsync();
            if (cashBox == null)
            {
                return ApiResponse<PurchaseReturnDto>.Fail("ERR_CASHBOX_NOT_FOUND", "TREASURY");
            }
            if (!string.Equals(cashBox.Currency, ReturnCurrency, StringComparison.OrdinalIgnoreCase))
            {
                return ApiResponse<PurchaseReturnDto>.Fail("ERR_CURRENCY_MISMATCH", "PURCHASES",
                    new Dictionary<string, object> { ["expected"] = ReturnCurrency, ["actual"] = cashBox.Currency });
            }
        }

        await using var transaction = await _context.Database.BeginTransactionAsync();

        // Serialise returns against the same bill: draft returns reserve their quantity, so two
        // concurrent requests must not both read the same "available to return" figure.
        await _context.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM purchase_bills WHERE id = {bill.Id} AND tenant_id = {tenantId.Value} FOR UPDATE");

        var returnableItems = (await GetReturnableItemsAsync(bill.Id)).ToDictionary(i => i.PurchaseBillItemId);

        foreach (var (billItemId, totalRequested) in requestedQtyByBillItem)
        {
            if (!returnableItems.TryGetValue(billItemId, out var eligibleItem))
            {
                return ApiResponse<PurchaseReturnDto>.Fail("ERR_BILL_ITEM_NOT_FOUND", "PURCHASES",
                    new Dictionary<string, object> { ["purchaseBillItemId"] = billItemId });
            }

            if (totalRequested > eligibleItem.AvailableToReturnQuantity)
            {
                return ApiResponse<PurchaseReturnDto>.Fail("ERR_RETURN_QTY_EXCEEDS_PURCHASED", "PURCHASES",
                    new Dictionary<string, object>
                    {
                        ["sku"] = eligibleItem.ProductSku,
                        ["productName"] = eligibleItem.ProductName,
                        ["requestedReturnQty"] = totalRequested,
                        ["availableToReturn"] = eligibleItem.AvailableToReturnQuantity
                    });
            }
        }

        decimal subtotal = 0;
        var returnItems = new List<PurchaseReturnItem>();

        foreach (var reqItem in request.Items)
        {
            var eligibleItem = returnableItems[reqItem.PurchaseBillItemId];
            var lineTotal = reqItem.ReturnQuantity * eligibleItem.UnitCost;
            subtotal += lineTotal;

            returnItems.Add(new PurchaseReturnItem
            {
                PurchaseBillItemId = eligibleItem.PurchaseBillItemId,
                ProductId = eligibleItem.ProductId,
                ProductSku = eligibleItem.ProductSku,
                ProductName = eligibleItem.ProductName,
                UnitOfMeasure = eligibleItem.UnitOfMeasure,
                PurchasedQuantity = eligibleItem.PurchasedQuantity,
                PreviouslyReturnedQuantity = eligibleItem.PreviouslyReturnedQuantity,
                ReturnQuantity = reqItem.ReturnQuantity,
                UnitCost = eligibleItem.UnitCost,
                LineTotal = lineTotal,
                Reason = reqItem.Reason?.Trim(),
                SerialNumber = reqItem.SerialNumber?.Trim()
            });
        }

        var returnNumber = await _sequenceGenerator.NextCodeAsync(tenantId.Value, SequenceEntityType.PurchaseReturn);

        var purchaseReturn = new PurchaseReturn
        {
            TenantId = tenantId.Value,
            ReturnNumber = returnNumber,
            OriginalBillId = bill.Id,
            OriginalBillNumber = bill.BillNumber,
            SupplierId = bill.SupplierId,
            WarehouseId = request.WarehouseId,
            ReturnDate = request.ReturnDate?.ToUniversalTime() ?? DateTime.UtcNow,
            Status = "DRAFT",
            Subtotal = subtotal,
            TaxAmount = 0.0000m,
            TotalAmount = subtotal,
            Currency = ReturnCurrency,
            ExchangeRate = 1.0000m,
            RefundMethod = refundMethod,
            CashBoxId = refundMethod == RefundMethodCashRefund ? request.CashBoxId : null,
            ReturnReason = request.ReturnReason?.Trim(),
            Notes = request.Notes?.Trim(),
            CreatedBy = createdBy ?? "System",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
            Items = returnItems
        };

        _context.PurchaseReturns.Add(purchaseReturn);
        await _context.SaveChangesAsync();
        await transaction.CommitAsync();

        var created = await GetReturnByIdAsync(purchaseReturn.Id);
        return ApiResponse<PurchaseReturnDto>.Ok(created!);
    }

    public async Task<ApiResponse<PurchaseReturnDto>> ApproveReturnAsync(Guid id, ApprovePurchaseReturnRequest request, string? approvedBy)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            var pReturn = await _context.PurchaseReturns
                .Include(r => r.Items)
                .Include(r => r.Supplier)
                .Include(r => r.Warehouse)
                .FirstOrDefaultAsync(r => r.Id == id);

            if (pReturn == null)
            {
                return ApiResponse<PurchaseReturnDto>.Fail("ERR_PURCHASE_RETURN_NOT_FOUND", "PURCHASES");
            }

            // Lock the return row and re-read its status under the lock, so two concurrent approvals
            // of the same return cannot both move stock and money.
            var lockedStatus = await _context.Database
                .SqlQuery<string>($@"SELECT status AS ""Value"" FROM purchase_returns WHERE id = {pReturn.Id} FOR UPDATE")
                .FirstOrDefaultAsync();
            if (lockedStatus == null)
            {
                return ApiResponse<PurchaseReturnDto>.Fail("ERR_PURCHASE_RETURN_NOT_FOUND", "PURCHASES");
            }

            if (lockedStatus == "APPROVED" || lockedStatus == "COMPLETED")
            {
                return ApiResponse<PurchaseReturnDto>.Fail("ERR_RETURN_ALREADY_APPROVED", "PURCHASES");
            }

            if (lockedStatus != "DRAFT")
            {
                return ApiResponse<PurchaseReturnDto>.Fail("ERR_RETURN_NOT_IN_DRAFT", "PURCHASES");
            }

            var costTenantId = pReturn.TenantId ?? _context.CurrentTenantId;
            if (!costTenantId.HasValue || costTenantId.Value == Guid.Empty)
            {
                await transaction.RollbackAsync();
                return ApiResponse<PurchaseReturnDto>.Fail("ERR_TENANT_REQUIRED", "SECURITY");
            }

            if (pReturn.RefundMethod != RefundMethodSupplierCredit && pReturn.RefundMethod != RefundMethodCashRefund)
            {
                await transaction.RollbackAsync();
                return ApiResponse<PurchaseReturnDto>.Fail("ERR_REFUND_METHOD_NOT_SUPPORTED", "PURCHASES",
                    new Dictionary<string, object> { ["refundMethod"] = pReturn.RefundMethod });
            }

            // The goods go back at the landed cost they were received at (weighted-average costing);
            // lines received before landed costs existed fall back to the bill's unit cost.
            var returnedBillItemIds = pReturn.Items.Select(i => i.PurchaseBillItemId).Distinct().ToList();
            var receivedCostByBillItemId = await _context.GoodsReceiptOrderItems
                .AsNoTracking()
                .Where(gi => gi.PurchaseBillItemId.HasValue && returnedBillItemIds.Contains(gi.PurchaseBillItemId.Value)
                    && gi.GoodsReceiptOrder != null && gi.GoodsReceiptOrder.Status == GoodsReceiptStatuses.Received)
                .Select(gi => new { BillItemId = gi.PurchaseBillItemId!.Value, gi.UnitCost })
                .ToListAsync();
            var receivedCostLookup = receivedCostByBillItemId
                .GroupBy(x => x.BillItemId)
                .ToDictionary(g => g.Key, g => g.First().UnitCost);

            // 1. Warehouse Stock Verification & Deduction
            foreach (var item in pReturn.Items)
            {
                if (item.ReturnQuantity <= 0 || decimal.Truncate(item.ReturnQuantity) != item.ReturnQuantity)
                {
                    await transaction.RollbackAsync();
                    return ApiResponse<PurchaseReturnDto>.Fail("ERR_RETURN_QTY_MUST_BE_WHOLE", "PURCHASES",
                        new Dictionary<string, object> { ["sku"] = item.ProductSku, ["requestedReturnQty"] = item.ReturnQuantity });
                }
                var requiredQty = (int)item.ReturnQuantity;

                // Stock row first, product row second (inside the cost service): the lock order every stock path uses.
                var stock = await _context.WarehouseStocks
                    .FromSqlInterpolated($@"SELECT * FROM warehouse_stock WHERE warehouse_id = {pReturn.WarehouseId} AND product_id = {item.ProductId} FOR UPDATE")
                    .FirstOrDefaultAsync();

                if (stock == null || stock.AvailableToPromise < requiredQty)
                {
                    await transaction.RollbackAsync();
                    return ApiResponse<PurchaseReturnDto>.Fail("ERR_INSUFFICIENT_STOCK_FOR_RETURN", "INVENTORY",
                        new Dictionary<string, object>
                        {
                            ["sku"] = item.ProductSku,
                            ["productName"] = item.ProductName,
                            ["requestedReturnQty"] = requiredQty,
                            ["availableStock"] = stock?.AvailableToPromise ?? 0
                        });
                }

                var returnedUnitCost = receivedCostLookup.TryGetValue(item.PurchaseBillItemId, out var receivedCost)
                    ? receivedCost
                    : item.UnitCost;
                try
                {
                    await _costService.ApplyOutboundAtCostAsync(costTenantId.Value, item.ProductId, requiredQty, returnedUnitCost);
                }
                catch (InventoryCostException ex)
                {
                    await transaction.RollbackAsync();
                    return ApiResponse<PurchaseReturnDto>.Fail(ex.ErrorCode, ex.Domain, ex.Metadata);
                }

                stock.Quantity -= requiredQty;
                stock.LastCountedAt = DateTime.UtcNow;

                _context.InventoryTransactions.Add(new InventoryTransaction
                {
                    ProductId = item.ProductId,
                    WarehouseId = pReturn.WarehouseId,
                    QuantityChange = -requiredQty,
                    TransactionType = "PURCHASE_RETURN",
                    Reason = $"إرجاع بضاعة للمورد بموجب سند {pReturn.ReturnNumber}",
                    ReferenceUserId = approvedBy ?? "System",
                    CreatedAt = DateTime.UtcNow
                });

                // Update serialized units if present
                if (!string.IsNullOrWhiteSpace(item.SerialNumber))
                {
                    var serial = await _context.ProductSerials
                        .FirstOrDefaultAsync(ps => ps.ProductId == item.ProductId && ps.SerialNumber == item.SerialNumber.Trim());
                    if (serial != null)
                    {
                        serial.Status = "Returned";
                        serial.Notes = $"{serial.Notes} | تم إرجاعه للمورد بسند {pReturn.ReturnNumber}".Trim(' ', '|');
                        serial.UpdatedAt = DateTime.UtcNow;
                    }
                }
            }

            // 2. Single Financial Effect: Either Cash Refund into Treasury OR Reduce Supplier Payable (never both)
            var supplierName = pReturn.Supplier?.CompanyName
                ?? await _context.Suppliers.AsNoTracking().Where(s => s.Id == pReturn.SupplierId).Select(s => s.CompanyName).FirstOrDefaultAsync();

            if (pReturn.RefundMethod == RefundMethodCashRefund)
            {
                if (!pReturn.CashBoxId.HasValue)
                {
                    await transaction.RollbackAsync();
                    return ApiResponse<PurchaseReturnDto>.Fail("ERR_RETURN_CASHBOX_REQUIRED", "PURCHASES");
                }

                var cashBox = await _context.CashBoxes
                    .FromSqlInterpolated($@"SELECT * FROM cash_boxes WHERE id = {pReturn.CashBoxId.Value} AND tenant_id = {costTenantId.Value} AND is_active = true FOR UPDATE")
                    .FirstOrDefaultAsync();
                if (cashBox == null)
                {
                    await transaction.RollbackAsync();
                    return ApiResponse<PurchaseReturnDto>.Fail("ERR_CASHBOX_NOT_FOUND", "TREASURY");
                }
                if (!string.Equals(cashBox.Currency, pReturn.Currency, StringComparison.OrdinalIgnoreCase))
                {
                    await transaction.RollbackAsync();
                    return ApiResponse<PurchaseReturnDto>.Fail("ERR_CURRENCY_MISMATCH", "PURCHASES",
                        new Dictionary<string, object> { ["expected"] = pReturn.Currency, ["actual"] = cashBox.Currency });
                }

                cashBox.CurrentBalance = Math.Round(cashBox.CurrentBalance + pReturn.TotalAmount, 4, MidpointRounding.AwayFromZero);
                cashBox.UpdatedAt = DateTime.UtcNow;

                _context.TreasuryTransactions.Add(new TreasuryTransaction
                {
                    TenantId = costTenantId.Value,
                    CashBoxId = cashBox.Id,
                    SupplierId = pReturn.SupplierId,
                    TransactionType = "RECEIPT",
                    Amount = pReturn.TotalAmount,
                    BalanceAfter = cashBox.CurrentBalance,
                    ReferenceNumber = pReturn.ReturnNumber,
                    PartyName = supplierName,
                    VoucherDate = DateTimeOffset.UtcNow,
                    Notes = $"استرداد نقدي لمردودات مشتريات {pReturn.OriginalBillNumber} ({pReturn.ReturnNumber})",
                    CreatedBy = approvedBy ?? "Manager",
                    CreatedAt = DateTimeOffset.UtcNow
                });
            }
            else
            {
                var supplier = await _context.Suppliers
                    .FromSqlInterpolated($@"SELECT * FROM suppliers WHERE id = {pReturn.SupplierId} AND tenant_id = {costTenantId.Value} FOR UPDATE")
                    .FirstOrDefaultAsync();
                if (supplier == null)
                {
                    await transaction.RollbackAsync();
                    return ApiResponse<PurchaseReturnDto>.Fail("ERR_SUPPLIER_NOT_FOUND", "PURCHASES");
                }

                supplier.CurrentBalance = Math.Round(supplier.CurrentBalance - pReturn.TotalAmount, 4, MidpointRounding.AwayFromZero);
                supplier.UpdatedAt = DateTime.UtcNow;

                _context.SupplierLedgers.Add(new SupplierLedger
                {
                    TenantId = costTenantId.Value,
                    SupplierId = supplier.Id,
                    TransactionType = "PURCHASE_RETURN",
                    ReferenceId = pReturn.Id,
                    ReferenceNumber = pReturn.ReturnNumber,
                    Debit = pReturn.TotalAmount, // المدين يقلل من رصيد المورد الدائن
                    Credit = 0.00m,
                    RunningBalance = supplier.CurrentBalance,
                    Notes = $"مردودات مشتريات عن الفاتورة {pReturn.OriginalBillNumber}",
                    CreatedAt = DateTime.UtcNow
                });
            }

            // 4. Update Return Status
            pReturn.Status = "COMPLETED";
            pReturn.ApprovedBy = approvedBy ?? "Manager";
            pReturn.ApprovedAt = DateTime.UtcNow;
            if (!string.IsNullOrWhiteSpace(request.Notes))
            {
                pReturn.Notes = $"{pReturn.Notes} | {request.Notes}".Trim(' ', '|');
            }
            pReturn.UpdatedAt = DateTime.UtcNow;

            // 5. Audit Trail
            _context.AuditLogs.Add(new AuditLog
            {
                UserId = approvedBy ?? "Manager",
                Username = approvedBy ?? "Manager",
                Action = "APPROVE",
                EntityName = "purchase_returns",
                EntityId = pReturn.Id.ToString(),
                NewValues = System.Text.Json.JsonSerializer.Serialize(new
                {
                    Status = "COMPLETED",
                    TotalAmount = pReturn.TotalAmount,
                    Supplier = supplierName,
                    Warehouse = pReturn.Warehouse?.Name
                }),
                Timestamp = DateTimeOffset.UtcNow
            });

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            var completed = await GetReturnByIdAsync(id);
            return ApiResponse<PurchaseReturnDto>.Ok(completed!);
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            _logger.LogError(ex, "Failed to approve purchase return {ReturnId}", id);
            return ApiResponse<PurchaseReturnDto>.Fail("ERR_APPROVE_RETURN_FAILED", "PURCHASES");
        }
    }

    private static PurchaseReturnDto MapToDto(PurchaseReturn r)
    {
        return new PurchaseReturnDto(
            r.Id,
            r.ReturnNumber,
            r.OriginalBillId,
            r.OriginalBillNumber,
            r.SupplierId,
            r.Supplier?.CompanyName ?? "",
            r.WarehouseId,
            r.Warehouse?.Name ?? "",
            r.ReturnDate,
            r.Status,
            r.Subtotal,
            r.TaxAmount,
            r.TotalAmount,
            r.Currency,
            r.ExchangeRate,
            r.RefundMethod,
            r.CashBoxId,
            r.CashBox?.Name,
            r.ReturnReason,
            r.ApprovedBy,
            r.ApprovedAt,
            r.Notes,
            r.CreatedBy,
            r.CreatedAt,
            r.Items.Select(i => new PurchaseReturnItemDto(
                i.Id,
                i.PurchaseBillItemId,
                i.ProductId,
                i.ProductSku,
                i.ProductName,
                i.UnitOfMeasure,
                i.PurchasedQuantity,
                i.PreviouslyReturnedQuantity,
                i.ReturnQuantity,
                i.UnitCost,
                i.LineTotal,
                i.Reason,
                i.SerialNumber
            )).ToList()
        );
    }
}
