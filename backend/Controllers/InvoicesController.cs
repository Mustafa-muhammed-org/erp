using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;

namespace ERP.Warehouse.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/invoices")]
[Route("api/v1/invoices")]
[Route("api/sales")]
public class InvoicesController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly ISalesReturnService _salesReturnService;
    private readonly IDiscountEngineService _discountEngine;
    private readonly ILogger<InvoicesController> _logger;
    private readonly ITenantSequenceGenerator _sequenceGenerator;
    private readonly IBranchContextService _branchContext;
    private readonly IRealtimeEventPublisher? _realtimePublisher;

    public InvoicesController(
        AppDbContext context,
        ISalesReturnService salesReturnService,
        IDiscountEngineService discountEngine,
        ILogger<InvoicesController> logger,
        ITenantSequenceGenerator sequenceGenerator,
        IBranchContextService branchContext,
        IRealtimeEventPublisher? realtimePublisher = null)
    {
        _context = context;
        _salesReturnService = salesReturnService;
        _discountEngine = discountEngine;
        _logger = logger;
        _sequenceGenerator = sequenceGenerator;
        _branchContext = branchContext;
        _realtimePublisher = realtimePublisher;
    }

    private string CurrentActorName =>
        User.FindFirst(ClaimTypes.Name)?.Value
        ?? User.FindFirst("username")?.Value
        ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value
        ?? "System";

    /// <summary>
    /// GET /api/invoices
    /// Returns sales invoices for search and linking.
    /// </summary>
    [HttpGet]
    [HasPermission(Permissions.Sales.InvoicesView)]
    public async Task<ActionResult<IEnumerable<InvoiceSummaryDto>>> GetInvoices(
        [FromQuery] string? search,
        [FromQuery] int limit = 200,
        [FromQuery] Guid? branchId = null)
    {
        try
        {
            var branchAccess = await _branchContext.ResolveBranchContextAsync(branchId, requireSingleBranch: false);
            if (!branchAccess.Success)
            {
                return StatusCode(branchAccess.HttpStatusCode, new
                {
                    success = false,
                    errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                    domain = branchAccess.Domain ?? "BRANCH"
                });
            }

            var query = _context.SalesInvoices
                .Include(i => i.Items)
                    .ThenInclude(it => it.Product)
                .Include(i => i.Customer)
                .AsNoTracking()
                .OrderByDescending(i => i.CreatedAt)
                .AsQueryable();

            if (branchAccess.EffectiveBranchId.HasValue)
            {
                var filterBranchId = branchAccess.EffectiveBranchId.Value;
                query = query.Where(i => i.BranchId == filterBranchId);
            }
            else if (!branchAccess.AllBranchesAllowed)
            {
                var allowedIds = branchAccess.AllowedBranchIds;
                query = query.Where(i => i.BranchId.HasValue && allowedIds.Contains(i.BranchId.Value));
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                var s = search.Trim().ToLower();
                query = query.Where(i => 
                    i.InvoiceNumber.ToLower().Contains(s) ||
                    (i.CustomerName != null && i.CustomerName.ToLower().Contains(s)) ||
                    (i.CashierName != null && i.CashierName.ToLower().Contains(s)));
            }

            var invoices = await query.Take(limit).ToListAsync();
            var warehouseNames = await _context.Warehouses
                .AsNoTracking()
                .ToDictionaryAsync(w => w.Id, w => w.Name);
            var branchNames = await _context.Branches
                .AsNoTracking()
                .ToDictionaryAsync(b => b.Id, b => b.Name);

            var result = invoices.Select(i => new InvoiceSummaryDto
            {
                Id = i.Id,
                InvoiceNumber = i.InvoiceNumber,
                BranchId = i.BranchId,
                BranchName = i.BranchId.HasValue ? branchNames.GetValueOrDefault(i.BranchId.Value, string.Empty) : string.Empty,
                CashierName = i.CashierName ?? "الكاشير",
                CustomerId = i.CustomerId,
                CustomerName = i.CustomerName ?? i.Customer?.Name,
                CustomerPhone = i.Customer?.Phone,
                WarehouseName = warehouseNames.GetValueOrDefault(i.WarehouseId, string.Empty),
                Subtotal = i.Subtotal,
                TaxAmount = i.TaxAmount,
                DiscountAmount = i.DiscountAmount,
                TotalAmount = i.TotalAmount,
                PaymentStatus = i.PaymentStatus,
                PaymentMethod = i.PaymentMethod,
                DispenseMode = i.DispenseMode,
                FulfillmentStatus = i.FulfillmentStatus,
                ReturnStatus = i.ReturnStatus,
                ReturnedAmount = i.ReturnedAmount,
                ShiftId = i.ShiftId,
                Source = i.Source,
                CreatedAt = i.CreatedAt,
                ItemsCount = i.Items.Count,
                Items = i.Items.Select(it => new InvoiceSummaryItemDto
                {
                    ProductId = it.ProductId,
                    ProductName = it.Product?.Name ?? string.Empty,
                    Sku = it.Product?.Sku ?? string.Empty,
                    Quantity = it.Quantity,
                    UnitPrice = it.UnitPrice,
                    TotalPrice = it.TotalPrice
                }).ToList()
            });

            return Ok(result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to fetch invoices");
            return StatusCode(500, new { errorCode = "ERR_FETCH_INVOICES", message = "حدث خطأ أثناء تحميل الفواتير" });
        }
    }

    /// <summary>
    /// POST /api/invoices
    /// Creates a Standard Sales Invoice strictly requiring an active open ShiftId (ERR_NO_ACTIVE_SHIFT if missing).
    /// Binds SalesInvoice.ShiftId to the active shift for unified drawer &amp; Z-Report tracking.
    /// </summary>
    [HttpPost]
    [HasPermission(Permissions.Sales.InvoicesCreate)]
    public async Task<ActionResult<PosInvoiceResponse>> CreateStandardInvoice([FromBody] CreatePosInvoiceRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.ShiftId))
        {
            return BadRequest(new { errorCode = "ERR_NO_ACTIVE_SHIFT" });
        }

        request.Source = InvoiceSource.StandardInvoice;

        var branchAccess = await _branchContext.ResolveBranchContextAsync(request.BranchId, requireSingleBranch: true);
        if (!branchAccess.Success)
        {
            return StatusCode(branchAccess.HttpStatusCode, new
            {
                success = false,
                errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                domain = branchAccess.Domain ?? "BRANCH"
            });
        }
        request.BranchId = branchAccess.EffectiveBranchId;

        try
        {
            var created = await _discountEngine.CreatePosInvoiceAsync(request);
            return CreatedAtAction(nameof(GetInvoices), new { id = created.InvoiceId }, created);
        }
        catch (PaymentAccountException ex)
        {
            return StatusCode(ex.StatusCode, new { success = false, errorCode = ex.ErrorCode, domain = "PAYMENT" });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, new
            {
                errorCode = ex.Message.Contains("ERR_WAREHOUSE_ACCESS_DENIED", StringComparison.Ordinal)
                    ? "ERR_WAREHOUSE_ACCESS_DENIED"
                    : ex.Message.Contains("ERR_WAREHOUSE_NOT_LINKED_TO_BRANCH", StringComparison.Ordinal)
                    ? "ERR_WAREHOUSE_NOT_LINKED_TO_BRANCH"
                    : ex.Message.Contains("ERR_BRANCH_ACCESS_DENIED", StringComparison.Ordinal)
                    ? "ERR_BRANCH_ACCESS_DENIED"
                    : "ERR_UNAUTHORIZED_TENANT_OP",
                message = ex.Message
            });
        }
        catch (ApplicationException ex)
        {
            var errorCode = ex.Message.Contains("ERR_BRANCH_REQUIRED")
                ? "ERR_BRANCH_REQUIRED"
                : ex.Message.Contains("ERR_BRANCH_INACTIVE")
                ? "ERR_BRANCH_INACTIVE"
                : ex.Message.Contains("ERR_BRANCH_NOT_FOUND")
                ? "ERR_BRANCH_NOT_FOUND"
                : ex.Message.Contains("ERR_LINKED_WAREHOUSE_SALES_DISABLED")
                ? "ERR_LINKED_WAREHOUSE_SALES_DISABLED"
                : ex.Message.Contains("ERR_NO_ACTIVE_SHIFT")
                ? "ERR_NO_ACTIVE_SHIFT"
                : ex.Message.Contains("ERR_INSUFFICIENT_LOYALTY_POINTS")
                ? "ERR_INSUFFICIENT_LOYALTY_POINTS"
                : ex.Message.Contains("ERR_BELOW_MIN_REDEEM_POINTS")
                ? "ERR_BELOW_MIN_REDEEM_POINTS"
                : ex.Message.Contains("ERR_LOYALTY_SYSTEM_DISABLED")
                ? "ERR_LOYALTY_SYSTEM_DISABLED"
                : ex.Message.Contains("ERR_LOYALTY_DISABLED")
                ? "ERR_LOYALTY_DISABLED"
                : ex.Message.Contains("ERR_LOYALTY_WALKIN_NOT_ALLOWED")
                ? "ERR_LOYALTY_WALKIN_NOT_ALLOWED"
                : ex.Message.Contains("ERR_CREDIT_SALE_REQUIRES_CUSTOMER")
                ? "ERR_CREDIT_SALE_REQUIRES_CUSTOMER"
                : ex.Message.Contains("ERR_CUSTOMER_NOT_FOUND")
                ? "ERR_CUSTOMER_NOT_FOUND"
                : ex.Message.Contains("ERR_CREDIT_LIMIT_EXCEEDED")
                ? "ERR_CREDIT_LIMIT_EXCEEDED"
                : ex.Message.Contains("ERR_SERIAL_ALREADY_SOLD")
                ? "ERR_SERIAL_ALREADY_SOLD"
                : ex.Message.Contains("ERR_SERIAL_NOT_AVAILABLE_FOR_SALE")
                ? "ERR_SERIAL_NOT_AVAILABLE_FOR_SALE"
                : ex.Message.Contains("ERR_SERIAL_NOT_FOUND")
                ? "ERR_SERIAL_NOT_FOUND"
                : (ex.Message.Contains("ERR_INSUFFICIENT_STOCK") || ex.Message.Contains("غير كافٍ") || ex.Message.Contains("الرصيد"))
                ? "ERR_INSUFFICIENT_STOCK"
                : (ex.Message.Contains("INVALID_WAREHOUSE") || ex.Message.Contains("المستودع") || ex.Message.Contains("مستودع"))
                ? "INVALID_WAREHOUSE"
                : ex.Message.StartsWith("ERR_DELIVERY_", StringComparison.Ordinal) ||
                  ex.Message.StartsWith("ERR_INVALID_DELIVERY", StringComparison.Ordinal) ||
                  ex.Message.StartsWith("ERR_INVALID_FEE_BEARER", StringComparison.Ordinal)
                ? ex.Message.Trim()
                : "ERR_CREATE_STANDARD_INVOICE_FAILED";

            return BadRequest(new { errorCode, message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create standard sales invoice");
            return StatusCode(500, new { errorCode = "ERR_INTERNAL_INVOICE", message = "حدث خطأ أثناء إنشاء فاتورة المبيعات" });
        }
    }

    /// <summary>
    /// GET /api/invoices/{invoiceId}/returnable-items
    /// Returns strictly the items sold in this specific invoice with return eligibility and warranty analysis.
    /// </summary>
    [HttpGet("{invoiceId}/returnable-items")]
    public async Task<ActionResult<IEnumerable<ReturnableInvoiceItemDto>>> GetReturnableItems([FromRoute] string invoiceId)
    {
        try
        {
            // Support lookup by Guid or Invoice Number (e.g. INV-12345)
            SalesInvoice? invoice = null;
            if (Guid.TryParse(invoiceId, out var idGuid))
            {
                invoice = await _context.SalesInvoices
                    .Include(i => i.Items)
                    .ThenInclude(it => it.Product)
                    .FirstOrDefaultAsync(i => i.Id == idGuid);
            }
            
            if (invoice == null)
            {
                invoice = await _context.SalesInvoices
                    .Include(i => i.Items)
                    .ThenInclude(it => it.Product)
                    .FirstOrDefaultAsync(i => i.InvoiceNumber == invoiceId);
            }

            if (invoice == null)
            {
                return NotFound(new 
                { 
                    errorCode = "ERR_INVOICE_NOT_FOUND", 
                    message = $"الفاتورة ({invoiceId}) غير موجودة في سجلات النظام." 
                });
            }

            if (invoice.BranchId.HasValue)
            {
                var branchAccess = await _branchContext.ResolveBranchContextAsync(invoice.BranchId, requireSingleBranch: false);
                if (!branchAccess.Success)
                {
                    return StatusCode(branchAccess.HttpStatusCode, new
                    {
                        success = false,
                        errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                        domain = branchAccess.Domain ?? "BRANCH"
                    });
                }
            }

            // Fetch already processed returns for this invoice
            var existingReturns = await _context.RmaReturnRequests
                .Where(r => (r.InvoiceId == invoice.Id || r.InvoiceNumber == invoice.InvoiceNumber) && r.Decision != "REJECTED")
                .AsNoTracking()
                .ToListAsync();

            // Fetch sold serials bound to this invoice
            var soldSerials = await _context.ProductSerials
                .Where(ps => ps.SalesInvoiceId == invoice.Id && ps.Status == "Sold")
                .AsNoTracking()
                .ToListAsync();

            var now = DateTime.UtcNow;
            var returnableItems = new List<ReturnableInvoiceItemDto>();
            var warehousesMap = await _context.Warehouses.AsNoTracking().ToDictionaryAsync(w => w.Id, w => w.Name);

            foreach (var item in invoice.Items)
            {
                var returnedQty = existingReturns
                    .Where(r => r.ProductId == item.ProductId || (r.Sku == item.Product?.Sku))
                    .Sum(r => r.ReturnQuantity);

                var remainingQty = Math.Max(0, item.Quantity - returnedQty);
                var itemWarehouseId = item.SourceWarehouseId ?? invoice.WarehouseId;
                warehousesMap.TryGetValue(itemWarehouseId, out var itemWarehouseName);

                var itemSerials = soldSerials
                    .Where(ps => ps.ProductId == item.ProductId || ps.SalesInvoiceItemId == item.Id)
                    .ToList();
                var itemSerialStrings = itemSerials.Select(ps => ps.SerialNumber).Distinct().ToList();
                var effectiveMonths = item.Product?.WarrantyMonths ?? 0;
                var firstWithEnd = itemSerials.FirstOrDefault(ps => ps.WarrantyEndDate.HasValue);
                var warrantyExpiresAt = firstWithEnd?.WarrantyEndDate
                    ?? (effectiveMonths > 0 ? invoice.CreatedAt.AddMonths(effectiveMonths) : invoice.CreatedAt);
                var isUnderWarranty = firstWithEnd != null
                    ? (now <= firstWithEnd.WarrantyEndDate!.Value)
                    : (effectiveMonths > 0 && now <= warrantyExpiresAt);

                returnableItems.Add(new ReturnableInvoiceItemDto
                {
                    ItemId = item.Id,
                    ProductId = item.ProductId,
                    ProductName = item.Product?.Name ?? "صنف مبيعات",
                    Sku = item.Product?.Sku ?? "SKU-GEN",
                    SerialNumber = itemSerialStrings.FirstOrDefault() ?? (item.Product?.Barcode ?? string.Empty),
                    RequiresSerialNumber = item.Product?.RequiresSerialNumber ?? false,
                    SoldSerialNumbers = itemSerialStrings,
                    WarehouseId = itemWarehouseId,
                    WarehouseName = itemWarehouseName ?? string.Empty,
                    SoldQty = item.Quantity,
                    AlreadyReturnedQty = returnedQty,
                    RemainingReturnableQty = remainingQty,
                    UnitPrice = item.UnitPrice,
                    Currency = "IQD",
                    WarrantyExpiresAt = warrantyExpiresAt,
                    IsUnderWarranty = isUnderWarranty
                });
            }

            return Ok(returnableItems);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to calculate returnable items for invoice {InvoiceId}", invoiceId);
            return StatusCode(500, new 
            { 
                errorCode = "ERR_CALCULATE_RETURNABLE_ITEMS", 
                message = "حدث خطأ أثناء احتساب المواد القابلة للإرجاع للفاتورة" 
            });
        }
    }

    /// <summary>
    /// GET /api/invoices/returns
    /// Lists all recorded Sales Return (RMA) requests with warehouse and restock audit details.
    /// </summary>
    [HttpGet("returns")]
    public async Task<ActionResult<IEnumerable<RmaReturnResponseDto>>> GetReturns([FromQuery] string? decision)
    {
        var items = await _salesReturnService.GetReturnsAsync(decision);
        return Ok(items);
    }

    /// <summary>
    /// POST /api/invoices/{invoiceId}/returns
    /// Validates and records an RMA return request strictly bound to the invoice line items.
    /// Atomically increments warehouse inventory &amp; serial status inside ACID transaction when Decision is APPROVED_RESTOCKED.
    /// </summary>
    [HttpPost("{invoiceId}/returns")]
    [HasPermission(Permissions.Sales.ReturnsManage)]
    public async Task<ActionResult<RmaReturnResponseDto>> CreateInvoiceReturn(
        [FromRoute] string invoiceId,
        [FromBody] CreateInvoiceReturnRequestDto request)
    {
        var result = await _salesReturnService.CreateInvoiceReturnAsync(invoiceId, request, CurrentActorName);
        if (!result.Success)
        {
            return StatusCode(result.StatusCode, new
            {
                errorCode = result.ErrorCode ?? "ERR_CREATE_RMA_FAILED",
                message = result.Message ?? "حدث خطأ أثناء تسجيل طلب الإرجاع."
            });
        }

        return Ok(result.Data);
    }

    /// <summary>
    /// POST /api/invoices/returns/{rmaId}/approve
    /// Approves a pending RMA request and atomically restores returned inventory stock (including bundles &amp; serials).
    /// </summary>
    [HttpPost("returns/{rmaId:guid}/approve")]
    [HasPermission(Permissions.Sales.ReturnsManage)]
    public async Task<ActionResult<RmaReturnResponseDto>> ApproveInvoiceReturn(
        [FromRoute] Guid rmaId,
        [FromBody] ApproveSalesReturnRequestDto? request = null)
    {
        var result = await _salesReturnService.ApproveAndRestockReturnAsync(rmaId, request, CurrentActorName);
        if (!result.Success)
        {
            return StatusCode(result.StatusCode, new
            {
                errorCode = result.ErrorCode ?? "ERR_APPROVE_RMA_FAILED",
                message = result.Message ?? "حدث خطأ أثناء اعتماد المرتجع وإرجاع البضاعة للمستودع."
            });
        }

        return Ok(result.Data);
    }

    /// <summary>
    /// POST /api/sales/invoices/{id}/return
    /// Structured atomic invoice return with restocking, cashbox/installment refund, loyalty clawback, and audit log.
    /// </summary>
    [HttpPost("invoices/{id:guid}/return")]
    [HttpPost("{id:guid}/return")]
    [HasPermission(Permissions.Sales.ReturnsManage)]
    public async Task<IActionResult> ReturnSalesInvoice(Guid id, [FromBody] StructuredInvoiceReturnRequestDto request)
    {
        if (request?.Items == null || !request.Items.Any(i => i.Quantity > 0))
            return BadRequest(new { errorCode = "ERR_INVALID_RETURN_ITEMS" });

        var invoice = await _context.SalesInvoices
            .Include(i => i.Items)
                .ThenInclude(item => item.Product)
            .Include(i => i.Customer)
            .FirstOrDefaultAsync(i => i.Id == id);

        if (invoice == null)
            return NotFound(new { errorCode = "ERR_INVOICE_NOT_FOUND" });

        if (invoice.BranchId.HasValue)
        {
            var branchAccess = await _branchContext.ResolveBranchContextAsync(invoice.BranchId, requireSingleBranch: false);
            if (!branchAccess.Success)
            {
                return StatusCode(branchAccess.HttpStatusCode, new
                {
                    success = false,
                    errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                    domain = branchAccess.Domain ?? "BRANCH"
                });
            }
        }

        var existingReturns = await _context.RmaReturnRequests
            .Where(r => r.InvoiceId == invoice.Id && r.Decision != "REJECTED")
            .ToListAsync();

        var returnedByProduct = existingReturns
            .GroupBy(r => r.ProductId)
            .ToDictionary(g => g.Key, g => g.Sum(r => r.ReturnQuantity));

        var defaultWarehouse = await _context.Warehouses.FirstOrDefaultAsync();

        if (defaultWarehouse == null)
            return BadRequest(new { errorCode = "ERR_WAREHOUSE_NOT_FOUND" });

        var returnLines = new List<(SalesInvoiceItem Item, int Qty)>();
        foreach (var reqItem in request.Items.Where(i => i.Quantity > 0))
        {
            var invItem = invoice.Items.FirstOrDefault(i => i.ProductId == reqItem.ProductId);
            if (invItem == null)
                return BadRequest(new { errorCode = "ERR_INVOICE_ITEM_NOT_FOUND" });

            var alreadyReturned = returnedByProduct.GetValueOrDefault(invItem.ProductId, 0);
            var remaining = invItem.Quantity - alreadyReturned;
            if (reqItem.Quantity > remaining)
                return BadRequest(new { errorCode = "ERR_RETURN_QTY_EXCEEDS_SOLD" });

            returnLines.Add((invItem, reqItem.Quantity));
        }

        var now = DateTime.UtcNow;

        var invoiceItemsSubtotal = invoice.Items.Sum(i => i.UnitPrice * i.Quantity);
        var returnItemsSubtotal = returnLines.Sum(x => x.Item.UnitPrice * x.Qty);
        var totalRefund = invoiceItemsSubtotal > 0
            ? Math.Round(invoice.TotalAmount * (returnItemsSubtotal / invoiceItemsSubtotal), 2, MidpointRounding.AwayFromZero)
            : returnItemsSubtotal;

        var maxRemainingRefund = Math.Max(0m, invoice.TotalAmount - invoice.ReturnedAmount);
        if (totalRefund > maxRemainingRefund)
            totalRefund = maxRemainingRefund;

        await using var tx = await _context.Database.BeginTransactionAsync();
        try
        {
            var rmaTenantId = invoice.TenantId ?? defaultWarehouse.TenantId ?? _context.CurrentTenantId;
            if (!rmaTenantId.HasValue || rmaTenantId.Value == Guid.Empty)
            {
                await tx.RollbackAsync();
                return Unauthorized(new { errorCode = "ERR_TENANT_REQUIRED" });
            }
            var rmaNumber = await _sequenceGenerator.NextCodeAsync(rmaTenantId.Value, SequenceEntityType.SalesReturn);

            var stockMovement = new StockMovement
            {
                MovementNumber = rmaNumber,
                BranchId = invoice.BranchId ?? defaultWarehouse.BranchId,
                MovementType = "IN",
                ToWarehouseId = defaultWarehouse.Id,
                ReferenceNumber = invoice.InvoiceNumber,
                ReferenceType = "SALES_RETURN",
                Notes = request.Notes ?? $"Sales return for {invoice.InvoiceNumber}",
                CreatedBy = CurrentActorName,
                MovementDate = now,
                Items = new List<StockMovementItem>()
            };

            foreach (var (invItem, retQty) in returnLines)
            {
                var targetWarehouseId = invItem.SourceWarehouseId ?? (invoice.WarehouseId != Guid.Empty ? invoice.WarehouseId : defaultWarehouse.Id);
                var stock = await _context.WarehouseStocks
                    .FirstOrDefaultAsync(ws => ws.WarehouseId == targetWarehouseId && ws.ProductId == invItem.ProductId);

                if (stock == null)
                {
                    stock = new WarehouseStock
                    {
                        WarehouseId = targetWarehouseId,
                        ProductId = invItem.ProductId,
                        Quantity = retQty,
                        ReservedQuantity = 0,
                        ShelfLocation = "A-01",
                        LastCountedAt = now
                    };
                    _context.WarehouseStocks.Add(stock);
                }
                else
                {
                    stock.Quantity += retQty;
                    stock.LastCountedAt = now;
                }

                stockMovement.Items.Add(new StockMovementItem
                {
                    ProductId = invItem.ProductId,
                    Quantity = retQty,
                    UnitCost = invItem.UnitCostPrice
                });

                _context.InventoryTransactions.Add(new InventoryTransaction
                {
                    ProductId = invItem.ProductId,
                    WarehouseId = targetWarehouseId,
                    QuantityChange = retQty,
                    TransactionType = "SALES_RETURN",
                    Reason = $"Sales return {rmaNumber}",
                    ReferenceUserId = CurrentActorName,
                    Notes = request.Notes,
                    CreatedAt = now
                });

                var lineRefund = returnItemsSubtotal > 0
                    ? Math.Round(totalRefund * ((invItem.UnitPrice * retQty) / returnItemsSubtotal), 2, MidpointRounding.AwayFromZero)
                    : 0m;

                _context.RmaReturnRequests.Add(new RmaReturnRequest
                {
                    RmaNumber = rmaNumber,
                    BranchId = invoice.BranchId ?? defaultWarehouse.BranchId,
                    InvoiceId = invoice.Id,
                    InvoiceNumber = invoice.InvoiceNumber,
                    ProductId = invItem.ProductId,
                    Sku = invItem.Product?.Sku ?? string.Empty,
                    ProductName = invItem.Product?.Name ?? string.Empty,
                    SerialNumber = string.Empty,
                    CustomerName = invoice.CustomerName ?? invoice.Customer?.Name ?? "عميل نقدي",
                    CustomerPhone = invoice.Customer?.Phone ?? string.Empty,
                    ReturnQuantity = retQty,
                    RefundAmount = lineRefund,
                    Currency = "IQD",
                    Decision = "RESTOCKED",
                    WarehouseId = targetWarehouseId,
                    RestockedAt = now,
                    RestockedBy = CurrentActorName,
                    ReturnReason = request.Notes ?? "إرجاع مبيعات",
                    CreatedAt = now
                });
            }

            _context.StockMovements.Add(stockMovement);

            // Financial settlement
            var settlement = string.Equals(request.RefundSettlement, "CreditOrInstallmentAdjustment", StringComparison.OrdinalIgnoreCase)
                ? "CreditOrInstallmentAdjustment"
                : "CashBoxRefund";

            if (totalRefund > 0)
            {
                if (settlement == "CreditOrInstallmentAdjustment" && invoice.Customer != null)
                {
                    invoice.Customer.CurrentBalance = Math.Max(0m, invoice.Customer.CurrentBalance - totalRefund);
                    var contract = await _context.InstallmentContracts
                        .FirstOrDefaultAsync(c => c.InvoiceId == invoice.Id);
                    if (contract != null)
                    {
                        contract.RemainingAmount = Math.Max(0m, contract.RemainingAmount - totalRefund);
                        if (contract.RemainingAmount == 0m)
                            contract.Status = InstallmentContractStatus.Completed;
                        contract.UpdatedAt = now;
                    }
                }
                else
                {
                    var cashBox = invoice.TreasuryAccountId.HasValue
                        ? await _context.CashBoxes.FirstOrDefaultAsync(c => c.Id == invoice.TreasuryAccountId.Value)
                        : await _context.CashBoxes.FirstOrDefaultAsync();
                    if (cashBox != null)
                    {
                        cashBox.CurrentBalance -= totalRefund;
                        _context.TreasuryTransactions.Add(new TreasuryTransaction
                        {
                            BranchId = invoice.BranchId ?? cashBox.BranchId,
                            CashBoxId = cashBox.Id,
                            CustomerId = invoice.CustomerId,
                            TransactionType = "REFUND",
                            Amount = totalRefund,
                            BalanceAfter = cashBox.CurrentBalance,
                            ReferenceNumber = rmaNumber,
                            PartyName = invoice.CustomerName ?? invoice.Customer?.Name,
                            Notes = request.Notes ?? $"Refund for {invoice.InvoiceNumber}",
                            CreatedBy = CurrentActorName,
                            VoucherDate = DateTimeOffset.UtcNow
                        });
                    }
                }
            }

            // Proportional loyalty points clawback (Pending first, then Active)
            int loyaltyClawedBack = 0;
            if (invoice.Customer != null && invoice.TotalAmount > 0)
            {
                var earnedTxs = await _context.LoyaltyTransactions
                    .Where(t => t.InvoiceId == invoice.Id
                             && t.Type == LoyaltyTransactionTypes.Earned
                             && t.Status != "Cancelled")
                    .ToListAsync();

                var totalEarned = (int)earnedTxs.Sum(t => t.PointsChange);
                if (totalEarned > 0)
                {
                    loyaltyClawedBack = (int)Math.Round(
                        totalEarned * (double)(totalRefund / invoice.TotalAmount),
                        MidpointRounding.AwayFromZero);
                    if (loyaltyClawedBack > 0)
                    {
                        var fromPending = Math.Min(invoice.Customer.PendingLoyaltyPointsBalance, loyaltyClawedBack);
                        invoice.Customer.PendingLoyaltyPointsBalance -= fromPending;
                        var remainingClawback = loyaltyClawedBack - fromPending;
                        if (remainingClawback > 0)
                        {
                            invoice.Customer.LoyaltyPointsBalance = Math.Max(0m, invoice.Customer.LoyaltyPointsBalance - remainingClawback);
                        }

                        _context.LoyaltyTransactions.Add(new LoyaltyTransaction
                        {
                            CustomerId = invoice.Customer.Id,
                            Type = LoyaltyTransactionTypes.ReversedOnReturn,
                            Status = "Active",
                            PointsChange = -loyaltyClawedBack,
                            BalanceAfter = invoice.Customer.LoyaltyPointsBalance,
                            InvoiceId = invoice.Id,
                            Notes = $"Clawback on return {rmaNumber}",
                            CreatedBy = CurrentActorName,
                            CreatedAt = now
                        });
                    }
                }
            }

            // Update invoice return status
            invoice.ReturnedAmount += totalRefund;
            var totalSoldQty = invoice.Items.Sum(i => i.Quantity);
            var totalReturnedAfter = existingReturns.Sum(r => r.ReturnQuantity) + returnLines.Sum(x => x.Qty);
            invoice.ReturnStatus = totalReturnedAfter >= totalSoldQty ? "FULL_RETURN" : "PARTIAL_RETURN";

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = User.FindFirst("sub")?.Value ?? User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? "system",
                Username = CurrentActorName,
                Action = "INVOICE_RETURNED",
                EntityName = "SalesInvoice",
                EntityId = invoice.Id.ToString(),
                NewValues = System.Text.Json.JsonSerializer.Serialize(new
                {
                    rmaNumber,
                    totalRefund,
                    settlement,
                    returnStatus = invoice.ReturnStatus,
                    loyaltyClawedBack,
                    items = returnLines.Select(x => new { x.Item.ProductId, x.Qty })
                }),
                Timestamp = DateTimeOffset.UtcNow
            });

            await _context.SaveChangesAsync();
            await tx.CommitAsync();

            if (_realtimePublisher != null && rmaTenantId.HasValue && rmaTenantId.Value != Guid.Empty)
            {
                var invIdStr = invoice.Id.ToString();
                await _realtimePublisher.PublishTenantEventAsync(rmaTenantId.Value, RealtimeEventTypes.InventoryUpdated, invIdStr);
                await _realtimePublisher.PublishTenantEventAsync(rmaTenantId.Value, RealtimeEventTypes.InvoiceOrTreasuryUpdated, invIdStr);
                if (loyaltyClawedBack > 0m && invoice.CustomerId.HasValue)
                {
                    await _realtimePublisher.PublishTenantEventAsync(rmaTenantId.Value, RealtimeEventTypes.LoyaltyUpdated, invoice.CustomerId.Value.ToString());
                    await _realtimePublisher.PublishLoyaltyCustomerEventAsync(rmaTenantId.Value, invoice.CustomerId.Value, invIdStr);
                }
            }

            return Ok(new
            {
                invoiceId = invoice.Id,
                rmaNumber,
                returnedAmount = totalRefund,
                returnStatus = invoice.ReturnStatus,
                loyaltyClawedBack
            });
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync();
            _logger.LogError(ex, "Failed to process structured return for invoice {InvoiceId}", id);
            return StatusCode(500, new { errorCode = "ERR_RETURN_INVOICE_FAILED" });
        }
    }

    /// <summary>
    /// PUT /api/sales/invoices/{id}
    /// Atomic invoice edit with stock delta validation, treasury/customer delta reconciliation, and audit log snapshot.
    /// </summary>
    [HttpPut("invoices/{id:guid}")]
    [HttpPut("{id:guid}")]
    [HasPermission(Permissions.Sales.InvoicesEdit)]
    public async Task<IActionResult> EditSalesInvoice(Guid id, [FromBody] EditSalesInvoiceRequestDto request)
    {
        if (request?.Items == null || request.Items.Count == 0 || request.Items.Any(i => i.Quantity <= 0))
            return BadRequest(new { errorCode = "ERR_INVALID_INVOICE_ITEMS" });

        var invoice = await _context.SalesInvoices
            .Include(i => i.Items)
                .ThenInclude(item => item.Product)
            .Include(i => i.Customer)
            .FirstOrDefaultAsync(i => i.Id == id);

        if (invoice == null)
            return NotFound(new { errorCode = "ERR_INVOICE_NOT_FOUND" });

        if (invoice.BranchId.HasValue)
        {
            var branchAccess = await _branchContext.ResolveBranchContextAsync(invoice.BranchId, requireSingleBranch: false);
            if (!branchAccess.Success)
            {
                return StatusCode(branchAccess.HttpStatusCode, new
                {
                    success = false,
                    errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                    domain = branchAccess.Domain ?? "BRANCH"
                });
            }
        }

        if (string.Equals(invoice.ReturnStatus, "FULL_RETURN", StringComparison.OrdinalIgnoreCase))
            return BadRequest(new { errorCode = "ERR_INVOICE_FULLY_RETURNED" });

        var defaultWarehouse = await _context.Warehouses.FirstOrDefaultAsync();
        if (defaultWarehouse == null)
            return BadRequest(new { errorCode = "ERR_WAREHOUSE_NOT_FOUND" });

        var productIds = request.Items.Select(i => i.ProductId).Distinct().ToList();
        var products = await _context.Products
            .Where(p => productIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id);

        if (products.Count != productIds.Count)
            return BadRequest(new { errorCode = "ERR_PRODUCT_NOT_FOUND" });

        var oldSnapshot = System.Text.Json.JsonSerializer.Serialize(new
        {
            totalAmount = invoice.TotalAmount,
            items = invoice.Items.Select(i => new { i.ProductId, ProductName = i.Product?.Name, i.Quantity, i.UnitPrice })
        });

        var oldTotal = invoice.TotalAmount;
        var now = DateTime.UtcNow;

        await using var tx = await _context.Database.BeginTransactionAsync();
        try
        {
            // 1. Reverse old stock deductions
            foreach (var oldItem in invoice.Items)
            {
                var whId = oldItem.SourceWarehouseId ?? (invoice.WarehouseId != Guid.Empty ? invoice.WarehouseId : defaultWarehouse.Id);
                var stock = await _context.WarehouseStocks
                    .FirstOrDefaultAsync(ws => ws.WarehouseId == whId && ws.ProductId == oldItem.ProductId);
                if (stock != null)
                {
                    stock.Quantity += oldItem.Quantity;
                    stock.LastCountedAt = now;
                }
            }

            // 2. Validate & apply new stock deductions
            var newItems = new List<SalesInvoiceItem>();
            decimal newSubtotal = 0m;

            foreach (var reqItem in request.Items)
            {
                var product = products[reqItem.ProductId];
                var existingOld = invoice.Items.FirstOrDefault(i => i.ProductId == reqItem.ProductId);
                var whId = existingOld?.SourceWarehouseId ?? (invoice.WarehouseId != Guid.Empty ? invoice.WarehouseId : defaultWarehouse.Id);

                var stock = await _context.WarehouseStocks
                    .FirstOrDefaultAsync(ws => ws.WarehouseId == whId && ws.ProductId == reqItem.ProductId);

                if (stock == null || stock.Quantity < reqItem.Quantity)
                {
                    await tx.RollbackAsync();
                    return BadRequest(new { errorCode = "ERR_INSUFFICIENT_STOCK" });
                }

                stock.Quantity -= reqItem.Quantity;
                stock.LastCountedAt = now;

                var unitPrice = reqItem.UnitPrice ?? product.SellingPrice;
                var lineTotal = unitPrice * reqItem.Quantity;
                newSubtotal += lineTotal;

                newItems.Add(new SalesInvoiceItem
                {
                    InvoiceId = invoice.Id,
                    ProductId = product.Id,
                    SourceWarehouseId = whId,
                    Quantity = reqItem.Quantity,
                    OriginalPrice = product.SellingPrice,
                    UnitPrice = unitPrice,
                    UnitCostPrice = product.CostPrice,
                    TotalPrice = lineTotal
                });
            }

            // Replace items
            _context.SalesInvoiceItems.RemoveRange(invoice.Items);
            invoice.Items = newItems;
            invoice.Subtotal = newSubtotal;
            invoice.TotalAmount = Math.Max(0m, newSubtotal - invoice.DiscountAmount);

            var delta = invoice.TotalAmount - oldTotal;
            if (delta != 0m)
            {
                var isCreditOrInstallment =
                    string.Equals(invoice.PaymentMethod, "CREDIT", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(invoice.PaymentMethod, "INSTALLMENT", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(invoice.PaymentMethod, "CUSTOMER_ACCOUNT_DEBIT", StringComparison.OrdinalIgnoreCase);

                if (isCreditOrInstallment && invoice.Customer != null)
                {
                    invoice.Customer.CurrentBalance = Math.Max(0m, invoice.Customer.CurrentBalance + delta);
                    var contract = await _context.InstallmentContracts
                        .FirstOrDefaultAsync(c => c.InvoiceId == invoice.Id);
                    if (contract != null)
                    {
                        contract.TotalCashPrice = invoice.TotalAmount;
                        contract.RemainingAmount = Math.Max(0m, contract.RemainingAmount + delta);
                        contract.UpdatedAt = now;
                    }
                }
                else
                {
                    var cashBox = invoice.TreasuryAccountId.HasValue
                        ? await _context.CashBoxes.FirstOrDefaultAsync(c => c.Id == invoice.TreasuryAccountId.Value)
                        : await _context.CashBoxes.FirstOrDefaultAsync();
                    if (cashBox != null)
                    {
                        cashBox.CurrentBalance += delta;
                        _context.TreasuryTransactions.Add(new TreasuryTransaction
                        {
                            BranchId = invoice.BranchId ?? cashBox.BranchId,
                            CashBoxId = cashBox.Id,
                            CustomerId = invoice.CustomerId,
                            TransactionType = delta > 0 ? "RECEIPT" : "REFUND",
                            Amount = Math.Abs(delta),
                            BalanceAfter = cashBox.CurrentBalance,
                            ReferenceNumber = invoice.InvoiceNumber,
                            PartyName = invoice.CustomerName ?? invoice.Customer?.Name,
                            Notes = $"Invoice edit delta for {invoice.InvoiceNumber}",
                            CreatedBy = CurrentActorName,
                            VoucherDate = DateTimeOffset.UtcNow
                        });
                    }
                }
            }

            var newSnapshot = System.Text.Json.JsonSerializer.Serialize(new
            {
                totalAmount = invoice.TotalAmount,
                delta,
                items = newItems.Select(i => new { i.ProductId, ProductName = products[i.ProductId].Name, i.Quantity, i.UnitPrice })
            });

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = User.FindFirst("sub")?.Value ?? User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? "system",
                Username = CurrentActorName,
                Action = "INVOICE_EDITED",
                EntityName = "SalesInvoice",
                EntityId = invoice.Id.ToString(),
                OldValues = oldSnapshot,
                NewValues = newSnapshot,
                Timestamp = DateTimeOffset.UtcNow
            });

            await _context.SaveChangesAsync();
            await tx.CommitAsync();

            var editTenantId = invoice.TenantId ?? _context.CurrentTenantId;
            if (_realtimePublisher != null && editTenantId.HasValue && editTenantId.Value != Guid.Empty)
            {
                var invIdStr = invoice.Id.ToString();
                await _realtimePublisher.PublishTenantEventAsync(editTenantId.Value, RealtimeEventTypes.InventoryUpdated, invIdStr);
                await _realtimePublisher.PublishTenantEventAsync(editTenantId.Value, RealtimeEventTypes.InvoiceOrTreasuryUpdated, invIdStr);
            }

            return Ok(new
            {
                invoiceId = invoice.Id,
                invoiceNumber = invoice.InvoiceNumber,
                totalAmount = invoice.TotalAmount,
                delta
            });
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync();
            _logger.LogError(ex, "Failed to edit invoice {InvoiceId}", id);
            return StatusCode(500, new { errorCode = "ERR_EDIT_INVOICE_FAILED" });
        }
    }
}

public class InvoiceSummaryItemDto
{
    public Guid ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string Sku { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal TotalPrice { get; set; }
}

public class InvoiceSummaryDto
{
    public Guid Id { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public Guid? BranchId { get; set; }
    public string? BranchName { get; set; }
    public string CashierName { get; set; } = string.Empty;
    public Guid? CustomerId { get; set; }
    public string? CustomerName { get; set; }
    public string? CustomerPhone { get; set; }
    public string WarehouseName { get; set; } = string.Empty;
    public decimal Subtotal { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal TotalAmount { get; set; }
    public string PaymentStatus { get; set; } = "PAID";
    public string PaymentMethod { get; set; } = "CASH";
    public string DispenseMode { get; set; } = "IN_STORE";
    public string FulfillmentStatus { get; set; } = "FULFILLED";
    public string ReturnStatus { get; set; } = "NONE";
    public decimal ReturnedAmount { get; set; }
    public string? ShiftId { get; set; }
    public string Source { get; set; } = "POS";
    public DateTime CreatedAt { get; set; }
    public int ItemsCount { get; set; }
    public List<InvoiceSummaryItemDto> Items { get; set; } = new();
}

public class ReturnableInvoiceItemDto
{
    public Guid ItemId { get; set; }
    public Guid ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string Sku { get; set; } = string.Empty;
    public string SerialNumber { get; set; } = string.Empty;
    public bool RequiresSerialNumber { get; set; }
    public List<string> SoldSerialNumbers { get; set; } = new();
    public Guid WarehouseId { get; set; }
    public string WarehouseName { get; set; } = string.Empty;
    public int SoldQty { get; set; }
    public int AlreadyReturnedQty { get; set; }
    public int RemainingReturnableQty { get; set; }
    public decimal UnitPrice { get; set; }
    public string Currency { get; set; } = "IQD";
    public DateTime WarrantyExpiresAt { get; set; }
    public bool IsUnderWarranty { get; set; }
}

public class CreateInvoiceReturnRequestDto
{
    public string? RmaNumber { get; set; }
    public Guid ProductId { get; set; }
    public string Sku { get; set; } = string.Empty;
    public string? SerialNumber { get; set; }
    public string? CustomerName { get; set; }
    public string? CustomerPhone { get; set; }
    public int ReturnQuantity { get; set; } = 1;
    public Guid? WarehouseId { get; set; }
    public string? ReturnReason { get; set; }
    public string? WarrantyStatus { get; set; }
    public string? Decision { get; set; }
    public string? Currency { get; set; }
}

public class ApproveSalesReturnRequestDto
{
    public Guid? WarehouseId { get; set; }
    public string? Notes { get; set; }
}

public class RmaReturnResponseDto
{
    public Guid RmaId { get; set; }
    public string RmaNumber { get; set; } = string.Empty;
    public string InvoiceNumber { get; set; } = string.Empty;
    public Guid ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string Sku { get; set; } = string.Empty;
    public string SerialNumber { get; set; } = string.Empty;
    public string CustomerName { get; set; } = string.Empty;
    public string CustomerPhone { get; set; } = string.Empty;
    public int ReturnQuantity { get; set; }
    public decimal RefundAmount { get; set; }
    public string Currency { get; set; } = "IQD";
    public string WarrantyStatus { get; set; } = "VALID_UNDER_WARRANTY";
    public string Decision { get; set; } = "PENDING_INSPECTION";
    public Guid? WarehouseId { get; set; }
    public string? WarehouseName { get; set; }
    public bool IsRestocked { get; set; }
    public DateTime? RestockedAt { get; set; }
    public string? RestockedBy { get; set; }
    public string ReturnReason { get; set; } = string.Empty;
    public int RemainingReturnableQty { get; set; }
    public decimal LoyaltyPointsReversed { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class StructuredInvoiceReturnItemDto
{
    public Guid ProductId { get; set; }
    public int Quantity { get; set; }
}

public class StructuredInvoiceReturnRequestDto
{
    public List<StructuredInvoiceReturnItemDto> Items { get; set; } = new();
    public string? RefundSettlement { get; set; } = "CashBoxRefund"; // CashBoxRefund | CreditOrInstallmentAdjustment
    public string? Notes { get; set; }
}

public class EditSalesInvoiceItemDto
{
    public Guid ProductId { get; set; }
    public int Quantity { get; set; }
    public decimal? UnitPrice { get; set; }
}

public class EditSalesInvoiceRequestDto
{
    public List<EditSalesInvoiceItemDto> Items { get; set; } = new();
    public string? Notes { get; set; }
}

