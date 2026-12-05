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
    private readonly IInventoryBatchService _batchService;
    private readonly IRealtimeEventPublisher? _realtimePublisher;
    private readonly IProfitabilityCacheInvalidator? _profitabilityCache;

    public InvoicesController(
        AppDbContext context,
        ISalesReturnService salesReturnService,
        IDiscountEngineService discountEngine,
        ILogger<InvoicesController> logger,
        ITenantSequenceGenerator sequenceGenerator,
        IBranchContextService branchContext,
        IInventoryBatchService batchService,
        IRealtimeEventPublisher? realtimePublisher = null,
        IProfitabilityCacheInvalidator? profitabilityCache = null)
    {
        _context = context;
        _salesReturnService = salesReturnService;
        _discountEngine = discountEngine;
        _logger = logger;
        _sequenceGenerator = sequenceGenerator;
        _branchContext = branchContext;
        _batchService = batchService;
        _realtimePublisher = realtimePublisher;
        _profitabilityCache = profitabilityCache;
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
            var invoiceIds = invoices.Select(i => i.Id).ToList();
            var dispatchStatusMap = invoiceIds.Count > 0
                ? await _context.WarehouseDispatchOrders
                    .AsNoTracking()
                    .Where(d => invoiceIds.Contains(d.InvoiceId))
                    .Select(d => new { d.InvoiceId, d.Status })
                    .ToDictionaryAsync(d => d.InvoiceId, d => d.Status)
                : new Dictionary<Guid, string>();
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
                Status = i.Status,
                CancelledAt = i.CancelledAt,
                CancelReason = i.CancelReason,
                DispatchStatus = dispatchStatusMap.TryGetValue(i.Id, out var ds) ? ds : null,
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
        catch (BatchOperationException ex)
        {
            return StatusCode(ex.StatusCode, ApiResponse<object>.Fail(ex.ErrorCode, ex.Domain, ex.Metadata));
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

        if (string.Equals(invoice.Status, "CANCELLED", StringComparison.OrdinalIgnoreCase))
            return Conflict(new { errorCode = "ERR_INVOICE_ALREADY_CANCELLED", domain = "SALES" });

        if (string.Equals(invoice.DispenseMode, "WAREHOUSE_DISPATCH", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(invoice.FulfillmentStatus, "FULFILLED", StringComparison.OrdinalIgnoreCase))
            return Conflict(new { errorCode = "ERR_CANNOT_RETURN_UNDISPATCHED_INVOICE", domain = "INVENTORY" });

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
    /// POST /api/invoices/{id}/cancel
    /// Cancels an invoice BEFORE warehouse preparation/dispatch, releasing reserved stock (or posting a formal reversal),
    /// cancelling the dispatch order &amp; un-dispatched delivery shipment, reversing treasury/customer balance &amp; loyalty,
    /// recording audit log, and publishing a real-time PREP_ORDER_CANCELLED alert.
    /// </summary>
    [HttpPost("invoices/{id:guid}/cancel")]
    [HttpPost("{id:guid}/cancel")]
    [HasPermission(Permissions.Sales.InvoicesDelete)]
    public async Task<IActionResult> CancelSalesInvoice(Guid id, [FromBody] CancelSalesInvoiceRequestDto? request)
    {
        var reason = (request?.Reason ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(reason))
        {
            return BadRequest(new { errorCode = "ERR_CANCEL_REASON_REQUIRED", domain = "SALES" });
        }

        await using var tx = await _context.Database.BeginTransactionAsync();
        try
        {
            var currentTenantId = _context.CurrentTenantId;
            var invoice = await _context.SalesInvoices
                .FromSqlInterpolated($@"SELECT * FROM sales_invoices WHERE id = {id} FOR UPDATE")
                .Include(i => i.Items)
                    .ThenInclude(it => it.Product)
                        .ThenInclude(p => p!.BundleComponents)
                            .ThenInclude(bc => bc.ComponentProduct)
                .Include(i => i.Customer)
                .FirstOrDefaultAsync();

            if (invoice == null || (currentTenantId.HasValue && invoice.TenantId != currentTenantId.Value))
            {
                await tx.RollbackAsync();
                return NotFound(new { errorCode = "ERR_INVOICE_NOT_FOUND", domain = "SALES" });
            }

            if (invoice.BranchId.HasValue)
            {
                var branchAccess = await _branchContext.ResolveBranchContextAsync(invoice.BranchId, requireSingleBranch: false);
                if (!branchAccess.Success)
                {
                    await tx.RollbackAsync();
                    return StatusCode(branchAccess.HttpStatusCode, new
                    {
                        success = false,
                        errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                        domain = branchAccess.Domain ?? "BRANCH"
                    });
                }
            }

            if (string.Equals(invoice.Status, "CANCELLED", StringComparison.OrdinalIgnoreCase))
            {
                await tx.RollbackAsync();
                return Conflict(new { errorCode = "ERR_INVOICE_ALREADY_CANCELLED", domain = "SALES" });
            }

            if (!string.Equals(invoice.ReturnStatus, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                await tx.RollbackAsync();
                return BadRequest(new { errorCode = "ERR_INVOICE_HAS_RETURNS", domain = "SALES" });
            }

            var dispatchOrder = await _context.WarehouseDispatchOrders
                .FromSqlInterpolated($@"SELECT * FROM warehouse_dispatch_orders WHERE invoice_id = {invoice.Id} FOR UPDATE")
                .FirstOrDefaultAsync();

            if (dispatchOrder != null &&
                (string.Equals(dispatchOrder.Status, "PREPARED", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(dispatchOrder.Status, "FULFILLED", StringComparison.OrdinalIgnoreCase)))
            {
                await tx.RollbackAsync();
                return Conflict(new { errorCode = "ERR_CANNOT_CANCEL_AFTER_PREPARATION", domain = "INVENTORY" });
            }

            if (string.Equals(invoice.DispenseMode, "WAREHOUSE_DISPATCH", StringComparison.OrdinalIgnoreCase) &&
                (string.Equals(invoice.FulfillmentStatus, "PREPARED", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(invoice.FulfillmentStatus, "FULFILLED", StringComparison.OrdinalIgnoreCase)))
            {
                await tx.RollbackAsync();
                return Conflict(new { errorCode = "ERR_CANNOT_CANCEL_AFTER_PREPARATION", domain = "INVENTORY" });
            }

            var linkedShipments = await _context.DeliveryShipments
                .FromSqlInterpolated($@"SELECT * FROM delivery_shipments WHERE sales_invoice_id = {invoice.Id} FOR UPDATE")
                .ToListAsync();

            if (linkedShipments.Any(s =>
                string.Equals(s.Status, DeliveryStatuses.Dispatched, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(s.Status, DeliveryStatuses.DeliveredCollected, StringComparison.OrdinalIgnoreCase)))
            {
                await tx.RollbackAsync();
                return Conflict(new { errorCode = "ERR_CANNOT_CANCEL_AFTER_DISPATCH", domain = "DELIVERY" });
            }

            var now = DateTime.UtcNow;
            var nowOffset = DateTimeOffset.UtcNow;
            var defaultWarehouse = await _context.Warehouses.AsNoTracking().FirstOrDefaultAsync();
            var fallbackWhId = invoice.WarehouseId != Guid.Empty
                ? invoice.WarehouseId
                : (defaultWarehouse?.Id ?? Guid.Empty);
            if (fallbackWhId == Guid.Empty)
            {
                await tx.RollbackAsync();
                return BadRequest(new { errorCode = "ERR_WAREHOUSE_NOT_FOUND", domain = "INVENTORY" });
            }

            var isStagedDispatch = string.Equals(invoice.DispenseMode, "WAREHOUSE_DISPATCH", StringComparison.OrdinalIgnoreCase);

            // Build deterministic sorted physical (warehouseId, productId) deltas
            var physicalAdjustments = new List<(Guid WarehouseId, Guid ProductId, int Quantity, decimal UnitCost)>();
            foreach (var item in invoice.Items)
            {
                var whId = item.SourceWarehouseId ?? fallbackWhId;
                if (item.Product != null && item.Product.IsBundle && item.Product.BundleComponents.Count > 0)
                {
                    foreach (var comp in item.Product.BundleComponents)
                    {
                        var compQty = (int)Math.Ceiling(comp.Quantity * item.Quantity);
                        if (compQty > 0)
                        {
                            physicalAdjustments.Add((whId, comp.ComponentProductId, compQty, comp.ComponentProduct?.CostPrice ?? 0m));
                        }
                    }
                }
                else
                {
                    physicalAdjustments.Add((whId, item.ProductId, item.Quantity, item.UnitCostPrice));
                }
            }

            var groupedAdjustments = physicalAdjustments
                .GroupBy(x => new { x.WarehouseId, x.ProductId })
                .Select(g => (g.Key.WarehouseId, g.Key.ProductId, Qty: g.Sum(i => i.Quantity), UnitCost: g.First().UnitCost))
                .OrderBy(x => x.WarehouseId)
                .ThenBy(x => x.ProductId)
                .ToList();

            StockMovement? cancelReversalMovement = null;
            if (!isStagedDispatch && groupedAdjustments.Count > 0)
            {
                cancelReversalMovement = new StockMovement
                {
                    MovementNumber = $"MOV-CANC-{now:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}",
                    TenantId = invoice.TenantId,
                    BranchId = invoice.BranchId,
                    MovementType = "SalesCancelReversal",
                    FromWarehouseId = null,
                    ToWarehouseId = groupedAdjustments[0].WarehouseId,
                    ReferenceType = "INVOICE_CANCELLED",
                    ReferenceNumber = invoice.InvoiceNumber,
                    Notes = $"عكس مخزني لإلغاء فاتورة {invoice.InvoiceNumber} قبل التسليم: {reason}",
                    CreatedBy = CurrentActorName,
                    MovementDate = now,
                    Items = new List<StockMovementItem>()
                };
            }

            var effectiveCancelTenantId = invoice.TenantId ?? currentTenantId ?? Guid.Empty;
            if (isStagedDispatch && effectiveCancelTenantId != Guid.Empty)
            {
                await _batchService.ReleaseReservedAllocationsInTransactionAsync(
                    effectiveCancelTenantId,
                    BatchAllocationDocumentTypes.DispatchOrder,
                    invoice.Id);
            }

            foreach (var (whId, prodId, qty, unitCost) in groupedAdjustments)
            {
                var stock = await _context.WarehouseStocks
                    .FromSqlInterpolated($@"SELECT * FROM warehouse_stock WHERE warehouse_id = {whId} AND product_id = {prodId} FOR UPDATE")
                    .FirstOrDefaultAsync();

                if (isStagedDispatch)
                {
                    if (stock != null)
                    {
                        if (stock.ReservedQuantity < qty)
                        {
                            _logger.LogWarning("ReservedQuantity ({Reserved}) < invoice qty ({Qty}) while cancelling dispatch invoice {InvoiceId}", stock.ReservedQuantity, qty, invoice.Id);
                            stock.ReservedQuantity = 0;
                        }
                        else
                        {
                            stock.ReservedQuantity -= qty;
                        }
                        stock.LastCountedAt = now;
                    }

                    _context.InventoryTransactions.Add(new InventoryTransaction
                    {
                        ProductId = prodId,
                        WarehouseId = whId,
                        QuantityChange = 0,
                        TransactionType = "RESERVATION_RELEASED",
                        Reason = $"تحرير حجز مخزني لإلغاء فاتورة {invoice.InvoiceNumber} ({qty} قطعة) — {reason}",
                        ReferenceUserId = CurrentActorName,
                        Notes = reason,
                        CreatedAt = now
                    });
                }
                else
                {
                    Guid? restoredBatchId = null;
                    int sellableRestored = qty;
                    if (effectiveCancelTenantId != Guid.Empty)
                    {
                        var prodEntity = await _context.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == prodId);
                        if (prodEntity != null && prodEntity.HasExpiryDate)
                        {
                            var batchRes = await _batchService.HandleSalesReturnBatchInTransactionAsync(
                                effectiveCancelTenantId,
                                whId,
                                invoice.Id,
                                prodEntity,
                                qty,
                                0,
                                null,
                                null,
                                invoice.InvoiceNumber,
                                reason,
                                CurrentActorName);
                            restoredBatchId = batchRes.RestoredBatchId;
                            sellableRestored = batchRes.SellableRestoredQty;
                        }
                    }

                    if (sellableRestored > 0)
                    {
                        if (stock == null)
                        {
                            stock = new WarehouseStock
                            {
                                WarehouseId = whId,
                                ProductId = prodId,
                                Quantity = sellableRestored,
                                ReservedQuantity = 0,
                                ShelfLocation = "A-01",
                                LastCountedAt = now
                            };
                            _context.WarehouseStocks.Add(stock);
                        }
                        else
                        {
                            stock.Quantity += sellableRestored;
                            stock.LastCountedAt = now;
                        }

                        cancelReversalMovement?.Items.Add(new StockMovementItem
                        {
                            ProductId = prodId,
                            BatchId = restoredBatchId,
                            Quantity = sellableRestored,
                            UnitCost = unitCost
                        });
                    }

                    _context.InventoryTransactions.Add(new InventoryTransaction
                    {
                        ProductId = prodId,
                        WarehouseId = whId,
                        QuantityChange = sellableRestored,
                        TransactionType = "SALES_CANCEL_REVERSAL",
                        Reason = $"عكس صرف لإلغاء فاتورة {invoice.InvoiceNumber} — {reason}",
                        ReferenceUserId = CurrentActorName,
                        Notes = reason,
                        CreatedAt = now
                    });
                }
            }

            if (cancelReversalMovement != null && cancelReversalMovement.Items.Count > 0)
            {
                _context.StockMovements.Add(cancelReversalMovement);
            }

            // Release any serial numbers bound to this invoice
            var invoiceSerials = await _context.ProductSerials
                .Where(ps => ps.SalesInvoiceId == invoice.Id)
                .ToListAsync();
            foreach (var ps in invoiceSerials)
            {
                ps.Status = "InStock";
                ps.SalesInvoiceId = null;
                ps.CustomerId = null;
                ps.SoldDate = null;
                ps.WarrantyStartDate = null;
                ps.WarrantyEndDate = null;
                ps.UpdatedAt = now;
                ps.Notes = string.IsNullOrWhiteSpace(ps.Notes)
                    ? $"Cancelled invoice {invoice.InvoiceNumber}"
                    : $"{ps.Notes} | Cancelled {invoice.InvoiceNumber}";
            }

            // Cancel Dispatch Order (preserve record in database for CANCELLED tab)
            if (dispatchOrder != null)
            {
                dispatchOrder.Status = "CANCELLED";
                dispatchOrder.CancelledAt = now;
                dispatchOrder.CancelledBy = CurrentActorName;
                dispatchOrder.CancelReason = reason;
            }

            // Close un-dispatched delivery shipments cleanly without violating DB CHECK constraints
            foreach (var shipment in linkedShipments)
            {
                var prevShipStatus = shipment.Status;
                shipment.Status = DeliveryStatuses.Returned;
                shipment.ReturnReason = $"إلغاء الفاتورة قبل التجهيز: {reason}";
                shipment.ReturnedAtUtc = now;
                shipment.StockReturned = true;
                shipment.StockReturnedAtUtc = now;
                shipment.StockReturnedBy = CurrentActorName;
                shipment.UpdatedAtUtc = now;
                _context.DeliveryStatusLogs.Add(new DeliveryStatusLog
                {
                    TenantId = invoice.TenantId,
                    ShipmentId = shipment.Id,
                    PreviousStatus = prevShipStatus,
                    NewStatus = DeliveryStatuses.Returned,
                    Source = DeliveryStatusSources.System,
                    ActorName = CurrentActorName,
                    Notes = $"تم إغلاق الشحنة تلقائياً بسبب إلغاء الفاتورة قبل التجهيز: {reason}",
                    CreatedAtUtc = now
                });
            }

            // Financial reversal
            var refundableAmount = Math.Round(invoice.TotalAmount - invoice.ReturnedAmount, 4, MidpointRounding.AwayFromZero);
            var methodUpper = (invoice.PaymentMethod ?? "CASH").Trim().ToUpperInvariant();
            bool isCreditOrInstallment = methodUpper is "CREDIT" or "INSTALLMENT" or "CUSTOMER_ACCOUNT_DEBIT" or "COD";

            if (refundableAmount > 0m)
            {
                if (isCreditOrInstallment)
                {
                    if (invoice.CustomerId.HasValue && invoice.CustomerId.Value != Guid.Empty)
                    {
                        var cust = await _context.Customers
                            .FromSqlInterpolated($@"SELECT * FROM customers WHERE id = {invoice.CustomerId.Value} FOR UPDATE")
                            .FirstOrDefaultAsync();
                        if (cust != null)
                        {
                            cust.CurrentBalance = Math.Round(cust.CurrentBalance - refundableAmount, 4, MidpointRounding.AwayFromZero);
                            cust.UpdatedAt = now;
                            _context.CustomerLedgers.Add(new CustomerLedger
                            {
                                TenantId = invoice.TenantId,
                                CustomerId = cust.Id,
                                TransactionType = CustomerLedgerTransactionTypes.CreditNote,
                                ReferenceId = invoice.Id,
                                ReferenceNumber = invoice.InvoiceNumber,
                                Debit = 0m,
                                Credit = refundableAmount,
                                RunningBalance = cust.CurrentBalance,
                                Notes = $"إلغاء فاتورة آجلة قبل التجهيز {invoice.InvoiceNumber}: {reason}",
                                CreatedAt = now
                            });
                        }
                    }

                    var contract = await _context.InstallmentContracts
                        .FirstOrDefaultAsync(c => c.InvoiceId == invoice.Id);
                    if (contract != null)
                    {
                        contract.RemainingAmount = 0m;
                        contract.Status = InstallmentContractStatus.Cancelled;
                        contract.UpdatedAt = now;
                    }
                }
                else if (string.Equals(invoice.PaymentStatus, "PAID", StringComparison.OrdinalIgnoreCase))
                {
                    var targetCashBoxId = request?.RefundCashBoxId ?? invoice.TreasuryAccountId;
                    // The box must belong to the invoice's tenant. The raw SQL carries the condition itself:
                    // the global tenant filter is skipped for platform super admins.
                    var invoiceTenantId = invoice.TenantId;
                    CashBox? cashBox = null;
                    if (targetCashBoxId.HasValue && targetCashBoxId.Value != Guid.Empty)
                    {
                        cashBox = await _context.CashBoxes
                            .FromSqlInterpolated($@"SELECT * FROM cash_boxes WHERE id = {targetCashBoxId.Value} AND tenant_id = {invoiceTenantId} AND is_active = true FOR UPDATE")
                            .FirstOrDefaultAsync();
                    }
                    else
                    {
                        var defaultBoxId = await _context.CashBoxes
                            .Where(cb => cb.IsActive && cb.TenantId == invoiceTenantId)
                            .OrderByDescending(cb => cb.IsDefaultPos)
                            .ThenBy(cb => cb.Code)
                            .Select(cb => (Guid?)cb.Id)
                            .FirstOrDefaultAsync();
                        if (defaultBoxId.HasValue)
                        {
                            cashBox = await _context.CashBoxes
                                .FromSqlInterpolated($@"SELECT * FROM cash_boxes WHERE id = {defaultBoxId.Value} AND tenant_id = {invoiceTenantId} FOR UPDATE")
                                .FirstOrDefaultAsync();
                        }
                    }

                    if (cashBox == null)
                    {
                        await tx.RollbackAsync();
                        return BadRequest(new { errorCode = "ERR_CASHBOX_NOT_FOUND", domain = "TREASURY" });
                    }

                    if (cashBox.CurrentBalance < refundableAmount)
                    {
                        await tx.RollbackAsync();
                        return Conflict(new { errorCode = "ERR_INSUFFICIENT_FUNDS", domain = "TREASURY" });
                    }

                    cashBox.CurrentBalance = Math.Round(cashBox.CurrentBalance - refundableAmount, 4, MidpointRounding.AwayFromZero);
                    cashBox.UpdatedAt = now;

                    _context.TreasuryTransactions.Add(new TreasuryTransaction
                    {
                        TenantId = invoice.TenantId,
                        BranchId = invoice.BranchId ?? cashBox.BranchId,
                        CashBoxId = cashBox.Id,
                        CustomerId = invoice.CustomerId,
                        TransactionType = "REFUND",
                        Amount = refundableAmount,
                        BalanceAfter = cashBox.CurrentBalance,
                        ReferenceNumber = invoice.InvoiceNumber,
                        PartyName = invoice.CustomerName ?? invoice.Customer?.Name,
                        Notes = $"استرداد إلغاء فاتورة {invoice.InvoiceNumber} قبل التجهيز: {reason}",
                        CreatedBy = CurrentActorName,
                        VoucherDate = nowOffset,
                        CreatedAt = nowOffset
                    });
                }
            }

            // Reverse loyalty earned & redeemed points cleanly (without deleting history)
            if (invoice.CustomerId.HasValue && invoice.CustomerId.Value != Guid.Empty &&
                (invoice.LoyaltyPointsEarned > 0m || invoice.LoyaltyPointsRedeemed > 0m))
            {
                var loyaltyCustomer = await _context.Customers
                    .FromSqlInterpolated($@"SELECT * FROM customers WHERE id = {invoice.CustomerId.Value} FOR UPDATE")
                    .FirstOrDefaultAsync();

                if (loyaltyCustomer != null)
                {
                    if (invoice.LoyaltyPointsEarned > 0m)
                    {
                        var earned = invoice.LoyaltyPointsEarned;
                        var fromPending = Math.Min(loyaltyCustomer.PendingLoyaltyPointsBalance, earned);
                        loyaltyCustomer.PendingLoyaltyPointsBalance -= fromPending;
                        var remEarned = earned - fromPending;
                        if (remEarned > 0m)
                        {
                            loyaltyCustomer.LoyaltyPointsBalance = Math.Max(0m, loyaltyCustomer.LoyaltyPointsBalance - remEarned);
                        }
                        _context.LoyaltyTransactions.Add(new LoyaltyTransaction
                        {
                            CustomerId = loyaltyCustomer.Id,
                            Type = LoyaltyTransactionTypes.ReversedOnReturn,
                            Status = "Active",
                            PointsChange = -earned,
                            BalanceAfter = loyaltyCustomer.LoyaltyPointsBalance,
                            InvoiceId = invoice.Id,
                            Notes = $"عكس نقاط مكتسبة لإلغاء فاتورة {invoice.InvoiceNumber}",
                            CreatedBy = CurrentActorName,
                            CreatedAt = now
                        });
                    }

                    if (invoice.LoyaltyPointsRedeemed > 0m)
                    {
                        loyaltyCustomer.LoyaltyPointsBalance += invoice.LoyaltyPointsRedeemed;
                        _context.LoyaltyTransactions.Add(new LoyaltyTransaction
                        {
                            CustomerId = loyaltyCustomer.Id,
                            Type = LoyaltyTransactionTypes.Refunded,
                            Status = "Active",
                            PointsChange = invoice.LoyaltyPointsRedeemed,
                            BalanceAfter = loyaltyCustomer.LoyaltyPointsBalance,
                            InvoiceId = invoice.Id,
                            Notes = $"إرجاع نقاط مستبدلة لإلغاء فاتورة {invoice.InvoiceNumber}",
                            CreatedBy = CurrentActorName,
                            CreatedAt = now
                        });
                    }
                    loyaltyCustomer.UpdatedAt = now;
                }
            }

            var oldStatusSnapshot = new
            {
                status = invoice.Status,
                fulfillmentStatus = invoice.FulfillmentStatus,
                paymentStatus = invoice.PaymentStatus,
                dispatchStatus = dispatchOrder?.Status
            };

            invoice.Status = "CANCELLED";
            invoice.FulfillmentStatus = "CANCELLED";
            // VOID is the only cancelled value sales_invoices_payment_status_check allows. Whether money
            // went back is recorded by the REFUND treasury row or the CREDIT_NOTE customer ledger row above.
            invoice.PaymentStatus = "VOID";
            invoice.CancelledAt = now;
            invoice.CancelledBy = CurrentActorName;
            invoice.CancelReason = reason;
            if (linkedShipments.Count > 0)
            {
                invoice.DeliveryStatus = DeliveryStatuses.Returned;
            }

            _context.AuditLogs.Add(new AuditLog
            {
                TenantId = invoice.TenantId ?? _context.CurrentTenantId,
                UserId = User.FindFirst("sub")?.Value ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? CurrentActorName,
                Username = CurrentActorName,
                Action = "INVOICE_CANCELLED",
                EntityName = "sales_invoices",
                EntityId = invoice.Id.ToString(),
                OldValues = System.Text.Json.JsonSerializer.Serialize(oldStatusSnapshot),
                NewValues = System.Text.Json.JsonSerializer.Serialize(new
                {
                    invoiceNumber = invoice.InvoiceNumber,
                    status = invoice.Status,
                    fulfillmentStatus = invoice.FulfillmentStatus,
                    paymentStatus = invoice.PaymentStatus,
                    reason,
                    cancelledBy = CurrentActorName,
                    cancelledAt = now,
                    refundableAmount,
                    releasedReservation = isStagedDispatch,
                    movementNumber = cancelReversalMovement?.MovementNumber
                }),
                Timestamp = nowOffset
            });

            await _context.SaveChangesAsync();
            await tx.CommitAsync();

            var rtTenantId = invoice.TenantId ?? _context.CurrentTenantId;
            if (_profitabilityCache != null && rtTenantId.HasValue && rtTenantId.Value != Guid.Empty)
            {
                await _profitabilityCache.InvalidateTenantCacheAsync(rtTenantId.Value);
            }
            if (_realtimePublisher != null && rtTenantId.HasValue && rtTenantId.Value != Guid.Empty)
            {
                var targetId = dispatchOrder?.Id.ToString() ?? invoice.Id.ToString();
                var targetWhId = dispatchOrder?.WarehouseId ?? (invoice.WarehouseId != Guid.Empty ? invoice.WarehouseId : fallbackWhId);
                await _realtimePublisher.PublishWarehouseAlertAsync(
                    rtTenantId.Value,
                    RealtimeEventTypes.PrepOrderCancelled,
                    targetWhId,
                    targetId,
                    invoice.InvoiceNumber,
                    dispatchOrder?.TotalQuantity ?? invoice.Items.Sum(i => i.Quantity),
                    reason);
                await _realtimePublisher.PublishTenantEventAsync(rtTenantId.Value, RealtimeEventTypes.InvoiceOrTreasuryUpdated, invoice.Id.ToString());
                if (invoice.CustomerId.HasValue)
                {
                    await _realtimePublisher.PublishTenantEventAsync(rtTenantId.Value, RealtimeEventTypes.LoyaltyUpdated, invoice.CustomerId.Value.ToString());
                }
            }

            return Ok(new
            {
                success = true,
                invoiceId = invoice.Id,
                invoiceNumber = invoice.InvoiceNumber,
                status = invoice.Status,
                dispatchOrderId = dispatchOrder?.Id,
                dispatchStatus = dispatchOrder?.Status,
                cancelledAt = now,
                cancelledBy = CurrentActorName,
                cancelReason = reason
            });
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync();
            _logger.LogError(ex, "Failed to cancel sales invoice {InvoiceId}", id);
            return StatusCode(500, new { errorCode = "ERR_CANCEL_INVOICE_FAILED", domain = "SALES" });
        }
    }

    /// <summary>
    /// PUT /api/sales/invoices/{id}
    /// Atomic invoice edit with dispatch-aware reservation vs deduction handling, row locking,
    /// live pick-list revision snapshot, treasury/customer reconciliation, and PREP_ORDER_UPDATED alert.
    /// </summary>
    [HttpPut("invoices/{id:guid}")]
    [HttpPut("{id:guid}")]
    [HasPermission(Permissions.Sales.InvoicesEdit)]
    public async Task<IActionResult> EditSalesInvoice(Guid id, [FromBody] EditSalesInvoiceRequestDto request)
    {
        if (request?.Items == null || request.Items.Count == 0 || request.Items.Any(i => i.Quantity <= 0))
            return BadRequest(new { errorCode = "ERR_INVALID_INVOICE_ITEMS" });

        var defaultWarehouse = await _context.Warehouses.AsNoTracking().FirstOrDefaultAsync();
        if (defaultWarehouse == null)
            return BadRequest(new { errorCode = "ERR_WAREHOUSE_NOT_FOUND" });

        var productIds = request.Items.Select(i => i.ProductId).Distinct().ToList();
        var products = await _context.Products
            .Where(p => productIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id);

        if (products.Count != productIds.Count)
            return BadRequest(new { errorCode = "ERR_PRODUCT_NOT_FOUND" });

        await using var tx = await _context.Database.BeginTransactionAsync();
        try
        {
            var currentTenantId = _context.CurrentTenantId;
            var invoice = await _context.SalesInvoices
                .FromSqlInterpolated($@"SELECT * FROM sales_invoices WHERE id = {id} FOR UPDATE")
                .Include(i => i.Items)
                    .ThenInclude(item => item.Product)
                .Include(i => i.Customer)
                .FirstOrDefaultAsync();

            if (invoice == null || (currentTenantId.HasValue && invoice.TenantId != currentTenantId.Value))
            {
                await tx.RollbackAsync();
                return NotFound(new { errorCode = "ERR_INVOICE_NOT_FOUND" });
            }

            if (invoice.BranchId.HasValue)
            {
                var branchAccess = await _branchContext.ResolveBranchContextAsync(invoice.BranchId, requireSingleBranch: false);
                if (!branchAccess.Success)
                {
                    await tx.RollbackAsync();
                    return StatusCode(branchAccess.HttpStatusCode, new
                    {
                        success = false,
                        errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                        domain = branchAccess.Domain ?? "BRANCH"
                    });
                }
            }

            if (string.Equals(invoice.Status, "CANCELLED", StringComparison.OrdinalIgnoreCase))
            {
                await tx.RollbackAsync();
                return Conflict(new { errorCode = "ERR_INVOICE_ALREADY_CANCELLED" });
            }

            if (string.Equals(invoice.ReturnStatus, "FULL_RETURN", StringComparison.OrdinalIgnoreCase))
            {
                await tx.RollbackAsync();
                return BadRequest(new { errorCode = "ERR_INVOICE_FULLY_RETURNED" });
            }

            var dispatchOrder = await _context.WarehouseDispatchOrders
                .FromSqlInterpolated($@"SELECT * FROM warehouse_dispatch_orders WHERE invoice_id = {invoice.Id} FOR UPDATE")
                .FirstOrDefaultAsync();

            if (dispatchOrder != null &&
                (string.Equals(dispatchOrder.Status, "PREPARED", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(dispatchOrder.Status, "FULFILLED", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(dispatchOrder.Status, "CANCELLED", StringComparison.OrdinalIgnoreCase)))
            {
                await tx.RollbackAsync();
                return Conflict(new { errorCode = "ERR_CANNOT_EDIT_AFTER_PREPARATION" });
            }

            var oldSnapshot = System.Text.Json.JsonSerializer.Serialize(new
            {
                totalAmount = invoice.TotalAmount,
                items = invoice.Items.Select(i => new { i.ProductId, ProductName = i.Product?.Name, i.Quantity, i.UnitPrice })
            });

            var oldTotal = invoice.TotalAmount;
            var now = DateTime.UtcNow;
            var isStagedDispatch = string.Equals(invoice.DispenseMode, "WAREHOUSE_DISPATCH", StringComparison.OrdinalIgnoreCase);

            // Lock all impacted (warehouseId, productId) rows in sorted order before deciding
            var oldPairs = invoice.Items.Select(oldItem => (
                WhId: oldItem.SourceWarehouseId ?? (invoice.WarehouseId != Guid.Empty ? invoice.WarehouseId : defaultWarehouse.Id),
                ProdId: oldItem.ProductId));
            var newPairs = request.Items.Select(reqItem =>
            {
                var existingOld = invoice.Items.FirstOrDefault(i => i.ProductId == reqItem.ProductId);
                var whId = existingOld?.SourceWarehouseId ?? (invoice.WarehouseId != Guid.Empty ? invoice.WarehouseId : defaultWarehouse.Id);
                return (WhId: whId, ProdId: reqItem.ProductId);
            });

            var lockTargets = oldPairs.Concat(newPairs)
                .Distinct()
                .OrderBy(p => p.WhId)
                .ThenBy(p => p.ProdId)
                .ToList();

            var stockByKey = new Dictionary<(Guid WhId, Guid ProdId), WarehouseStock>();
            foreach (var (whId, prodId) in lockTargets)
            {
                var ws = await _context.WarehouseStocks
                    .FromSqlInterpolated($@"SELECT * FROM warehouse_stock WHERE warehouse_id = {whId} AND product_id = {prodId} FOR UPDATE")
                    .FirstOrDefaultAsync();
                if (ws != null)
                {
                    stockByKey[(whId, prodId)] = ws;
                }
            }

            // 1. Release old reservation (if staged dispatch) or reverse old deduction (if direct)
            foreach (var oldItem in invoice.Items)
            {
                var whId = oldItem.SourceWarehouseId ?? (invoice.WarehouseId != Guid.Empty ? invoice.WarehouseId : defaultWarehouse.Id);
                if (stockByKey.TryGetValue((whId, oldItem.ProductId), out var stock))
                {
                    if (isStagedDispatch)
                    {
                        stock.ReservedQuantity = stock.ReservedQuantity >= oldItem.Quantity ? stock.ReservedQuantity - oldItem.Quantity : 0;
                    }
                    else
                    {
                        stock.Quantity += oldItem.Quantity;
                    }
                    stock.LastCountedAt = now;
                }
            }

            // 2. Validate & apply new reservation or deduction
            var newItems = new List<SalesInvoiceItem>();
            decimal newSubtotal = 0m;
            var newDispatchSnapshotList = new List<object>();

            foreach (var reqItem in request.Items)
            {
                var product = products[reqItem.ProductId];
                var existingOld = invoice.Items.FirstOrDefault(i => i.ProductId == reqItem.ProductId);
                var whId = existingOld?.SourceWarehouseId ?? (invoice.WarehouseId != Guid.Empty ? invoice.WarehouseId : defaultWarehouse.Id);

                stockByKey.TryGetValue((whId, reqItem.ProductId), out var stock);
                var availableForSale = stock == null ? 0 : stock.Quantity - stock.ReservedQuantity;
                if (stock == null || availableForSale < reqItem.Quantity)
                {
                    await tx.RollbackAsync();
                    return BadRequest(new { errorCode = "ERR_INSUFFICIENT_STOCK" });
                }

                if (isStagedDispatch)
                {
                    stock.ReservedQuantity += reqItem.Quantity;
                }
                else
                {
                    stock.Quantity -= reqItem.Quantity;
                }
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

                newDispatchSnapshotList.Add(new
                {
                    productId = product.Id,
                    productName = product.Name,
                    sku = product.Sku,
                    quantity = reqItem.Quantity,
                    shelfLocation = string.IsNullOrWhiteSpace(stock.ShelfLocation) ? "A-01" : stock.ShelfLocation.Trim()
                });
            }

            if (!isStagedDispatch)
            {
                var oldByProd = invoice.Items.GroupBy(i => i.ProductId).ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));
                var newByProd = newItems.GroupBy(i => i.ProductId).ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));
                var allChangedIds = oldByProd.Keys.Union(newByProd.Keys).ToList();
                var editMovement = new StockMovement
                {
                    MovementNumber = $"MOV-EDIT-{now:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}",
                    TenantId = invoice.TenantId,
                    BranchId = invoice.BranchId,
                    MovementType = "SalesInvoiceEdit",
                    FromWarehouseId = invoice.WarehouseId != Guid.Empty ? invoice.WarehouseId : defaultWarehouse.Id,
                    ToWarehouseId = invoice.WarehouseId != Guid.Empty ? invoice.WarehouseId : defaultWarehouse.Id,
                    ReferenceType = "INVOICE_EDITED",
                    ReferenceNumber = invoice.InvoiceNumber,
                    Notes = request.Notes ?? $"تعديل بنود فاتورة {invoice.InvoiceNumber}",
                    CreatedBy = CurrentActorName,
                    MovementDate = now,
                    Items = new List<StockMovementItem>()
                };
                foreach (var pid in allChangedIds)
                {
                    var deltaQty = newByProd.GetValueOrDefault(pid, 0) - oldByProd.GetValueOrDefault(pid, 0);
                    if (deltaQty == 0) continue;
                    editMovement.Items.Add(new StockMovementItem
                    {
                        ProductId = pid,
                        Quantity = Math.Abs(deltaQty),
                        UnitCost = products.TryGetValue(pid, out var prod) ? prod.CostPrice : 0m
                    });
                }
                if (editMovement.Items.Count > 0)
                {
                    _context.StockMovements.Add(editMovement);
                }
            }

            // Replace items
            _context.SalesInvoiceItems.RemoveRange(invoice.Items);
            invoice.Items = newItems;
            invoice.Subtotal = newSubtotal;
            invoice.TotalAmount = Math.Max(0m, newSubtotal - invoice.DiscountAmount);

            // Live-update pending dispatch pick list & store previous snapshot for diff highlighting
            if (dispatchOrder != null)
            {
                dispatchOrder.PreviousItemsSnapshot = dispatchOrder.ItemsSnapshot;
                dispatchOrder.ItemsSnapshot = System.Text.Json.JsonSerializer.Serialize(newDispatchSnapshotList);
                dispatchOrder.TotalQuantity = newItems.Sum(i => i.Quantity);
                dispatchOrder.RevisionNumber += 1;
                dispatchOrder.LastEditedAt = now;
                if (!string.IsNullOrWhiteSpace(request.Notes))
                {
                    dispatchOrder.Notes = request.Notes.Trim();
                }
            }

            var delta = invoice.TotalAmount - oldTotal;
            if (delta != 0m)
            {
                var isCreditOrInstallment =
                    string.Equals(invoice.PaymentMethod, "CREDIT", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(invoice.PaymentMethod, "INSTALLMENT", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(invoice.PaymentMethod, "CUSTOMER_ACCOUNT_DEBIT", StringComparison.OrdinalIgnoreCase);

                if (isCreditOrInstallment && invoice.CustomerId.HasValue)
                {
                    var lockedCustomer = await _context.Customers
                        .FromSqlInterpolated($@"SELECT * FROM customers WHERE id = {invoice.CustomerId.Value} FOR UPDATE")
                        .FirstOrDefaultAsync();
                    if (lockedCustomer != null)
                    {
                        lockedCustomer.CurrentBalance = Math.Max(0m, lockedCustomer.CurrentBalance + delta);
                        lockedCustomer.UpdatedAt = now;
                        _context.CustomerLedgers.Add(new CustomerLedger
                        {
                            TenantId = invoice.TenantId,
                            CustomerId = lockedCustomer.Id,
                            TransactionType = delta > 0 ? CustomerLedgerTransactionTypes.CreditSale : CustomerLedgerTransactionTypes.CreditNote,
                            ReferenceId = invoice.Id,
                            ReferenceNumber = invoice.InvoiceNumber,
                            Debit = delta > 0 ? delta : 0m,
                            Credit = delta < 0 ? Math.Abs(delta) : 0m,
                            RunningBalance = lockedCustomer.CurrentBalance,
                            Notes = $"فرق تعديل فاتورة {invoice.InvoiceNumber}",
                            CreatedAt = now
                        });
                    }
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
                    CashBox? cashBox = null;
                    if (invoice.TreasuryAccountId.HasValue)
                    {
                        cashBox = await _context.CashBoxes
                            .FromSqlInterpolated($@"SELECT * FROM cash_boxes WHERE id = {invoice.TreasuryAccountId.Value} FOR UPDATE")
                            .FirstOrDefaultAsync();
                    }
                    else
                    {
                        var defaultBoxId = await _context.CashBoxes
                            .Where(cb => cb.IsActive)
                            .OrderByDescending(cb => cb.IsDefaultPos)
                            .ThenBy(cb => cb.Code)
                            .Select(cb => (Guid?)cb.Id)
                            .FirstOrDefaultAsync();
                        if (defaultBoxId.HasValue)
                        {
                            cashBox = await _context.CashBoxes
                                .FromSqlInterpolated($@"SELECT * FROM cash_boxes WHERE id = {defaultBoxId.Value} FOR UPDATE")
                                .FirstOrDefaultAsync();
                        }
                    }

                    if (cashBox != null)
                    {
                        if (delta < 0m && cashBox.CurrentBalance < Math.Abs(delta))
                        {
                            await tx.RollbackAsync();
                            return Conflict(new { errorCode = "ERR_INSUFFICIENT_FUNDS", domain = "TREASURY" });
                        }
                        cashBox.CurrentBalance += delta;
                        cashBox.UpdatedAt = now;
                        _context.TreasuryTransactions.Add(new TreasuryTransaction
                        {
                            TenantId = invoice.TenantId,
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
                TenantId = invoice.TenantId ?? _context.CurrentTenantId,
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
                if (dispatchOrder != null)
                {
                    await _realtimePublisher.PublishWarehouseAlertAsync(
                        editTenantId.Value,
                        RealtimeEventTypes.PrepOrderUpdated,
                        dispatchOrder.WarehouseId,
                        dispatchOrder.Id.ToString(),
                        invoice.InvoiceNumber,
                        dispatchOrder.TotalQuantity,
                        request.Notes);
                }
            }

            return Ok(new
            {
                invoiceId = invoice.Id,
                invoiceNumber = invoice.InvoiceNumber,
                totalAmount = invoice.TotalAmount,
                delta,
                revisionNumber = dispatchOrder?.RevisionNumber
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
    public string Status { get; set; } = "ACTIVE";
    public DateTime? CancelledAt { get; set; }
    public string? CancelReason { get; set; }
    public string? DispatchStatus { get; set; }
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
    public string? ConditionGrade { get; set; } // SELLABLE, DAMAGED, PARTIAL
    public int? SellableQuantity { get; set; }
    public int? DamagedQuantity { get; set; }
    public string? InspectionNotes { get; set; }
    public string? Notes { get; set; }
}

public class CancelSalesInvoiceRequestDto
{
    public string? Reason { get; set; }
    public Guid? RefundCashBoxId { get; set; }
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
    public string? ConditionGrade { get; set; }
    public int SellableQuantity { get; set; }
    public int DamagedQuantity { get; set; }
    public string? InspectionNotes { get; set; }
    public DateTime? InspectedAt { get; set; }
    public string? InspectedBy { get; set; }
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

