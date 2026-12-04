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
    private readonly IBranchContextService _branchContext;

    public InvoicesController(
        AppDbContext context,
        ISalesReturnService salesReturnService,
        IDiscountEngineService discountEngine,
        ILogger<InvoicesController> logger,
        IBranchContextService branchContext)
    {
        _context = context;
        _salesReturnService = salesReturnService;
        _discountEngine = discountEngine;
        _logger = logger;
        _branchContext = branchContext;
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

            // Already returned quantities, per invoice line (pending returns reserve their quantity)
            var existingReturns = await _context.RmaReturnRequests
                .Where(r => (r.InvoiceId == invoice.Id || r.InvoiceNumber == invoice.InvoiceNumber) && r.Decision != "REJECTED")
                .AsNoTracking()
                .ToListAsync();
            var orderedLines = invoice.Items.OrderBy(i => i.Id).ToList();
            var returnedByLine = SalesReturnService.AllocateReturnedQuantities(orderedLines, existingReturns);

            // Fetch sold serials bound to this invoice
            var soldSerials = await _context.ProductSerials
                .Where(ps => ps.SalesInvoiceId == invoice.Id && ps.Status == "Sold")
                .AsNoTracking()
                .ToListAsync();

            var now = DateTime.UtcNow;
            var returnableItems = new List<ReturnableInvoiceItemDto>();
            var warehousesMap = await _context.Warehouses.AsNoTracking().ToDictionaryAsync(w => w.Id, w => w.Name);

            foreach (var item in orderedLines)
            {
                var returnedQty = returnedByLine.GetValueOrDefault(item.Id).Quantity;
                var remainingQty = item.Quantity - returnedQty;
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
                domain = result.Domain,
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
                domain = result.Domain,
                message = result.Message ?? "حدث خطأ أثناء اعتماد المرتجع وإرجاع البضاعة للمستودع."
            });
        }

        return Ok(result.Data);
    }

    /// <summary>
    /// POST /api/sales/invoices/{id}/return
    /// Returns several invoice lines at once: restocks them and refunds the money. Where the money
    /// goes is decided by the server from the invoice's payment method (SalesReturnService).
    /// </summary>
    [HttpPost("invoices/{id:guid}/return")]
    [HttpPost("{id:guid}/return")]
    [HasPermission(Permissions.Sales.ReturnsManage)]
    public async Task<IActionResult> ReturnSalesInvoice(Guid id, [FromBody] StructuredInvoiceReturnRequestDto request)
    {
        var actorUserId = User.FindFirst("sub")?.Value
            ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? CurrentActorName;
        var result = await _salesReturnService.CreateStructuredReturnAsync(id, request, CurrentActorName, actorUserId);
        if (!result.Success)
        {
            return StatusCode(result.StatusCode, new { success = false, errorCode = result.ErrorCode, domain = result.Domain });
        }

        return Ok(result.Data);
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
    /// <summary>The invoice line returned. Required when the product is on more than one line.</summary>
    public Guid? InvoiceItemId { get; set; }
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
    /// <summary>The invoice line returned. Required when the product is on more than one line.</summary>
    public Guid? InvoiceItemId { get; set; }
    public Guid ProductId { get; set; }
    public int Quantity { get; set; }
}

public class StructuredInvoiceReturnRequestDto
{
    public List<StructuredInvoiceReturnItemDto> Items { get; set; } = new();
    public string? Notes { get; set; }
}

