using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;

namespace ERP.Warehouse.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
[Route("api/purchases")]
[Route("api/v1/purchases")]
public class PurchaseBillsController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly IInvoiceOcrService _invoiceOcrService;
    private readonly ILogger<PurchaseBillsController> _logger;
    private readonly ITenantSequenceGenerator _sequenceGenerator;
    private readonly IBranchContextService _branchContext;
    private readonly IInventoryBatchService _batchService;
    private readonly IInventoryCostService _costService;
    private readonly IRealtimeEventPublisher? _realtimePublisher;

    public PurchaseBillsController(
        AppDbContext context,
        IInvoiceOcrService invoiceOcrService,
        ILogger<PurchaseBillsController> logger,
        ITenantSequenceGenerator sequenceGenerator,
        IBranchContextService branchContext,
        IInventoryBatchService batchService,
        IInventoryCostService costService,
        IRealtimeEventPublisher? realtimePublisher = null)
    {
        _context = context;
        _invoiceOcrService = invoiceOcrService;
        _logger = logger;
        _sequenceGenerator = sequenceGenerator;
        _branchContext = branchContext;
        _batchService = batchService;
        _costService = costService;
        _realtimePublisher = realtimePublisher;
    }

    private string CurrentActorName
    {
        get
        {
            var fullName = User.FindFirst("full_name")?.Value?.Trim();
            if (!string.IsNullOrWhiteSpace(fullName))
            {
                return fullName;
            }
            return User.FindFirst(ClaimTypes.Name)?.Value
                ?? User.FindFirst("username")?.Value
                ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value
                ?? "System";
        }
    }

    /// <summary>
    /// Largest difference accepted between an amount the client shows and the one computed here.
    /// It only absorbs floating-point rounding in the browser; anything larger is a real disagreement.
    /// </summary>
    private const decimal ClientTotalTolerance = 0.01m;

    private sealed record PurchaseBillLine(PurchaseBillItemInputDto Item, int Quantity, decimal UnitCost, decimal LineTotal);

    private sealed record PurchaseBillTotals(
        IReadOnlyList<PurchaseBillLine> Lines,
        decimal Subtotal,
        decimal DiscountAmount,
        decimal ShippingCost,
        decimal NetTotal,
        string? ErrorCode = null,
        int StatusCode = StatusCodes.Status400BadRequest,
        decimal? ExpectedNetTotal = null);

    /// <summary>
    /// Validates the lines and computes every amount of a purchase bill:
    /// line total = quantity × unit cost, subtotal = Σ line totals, net = subtotal − discount + shipping.
    /// Quantities must be whole and positive (stock is counted in whole units); unit cost, discount and
    /// shipping must not be negative and the discount cannot exceed the subtotal. The client's line
    /// totals, subtotal and net total are compared with the result and the bill is refused when they differ.
    /// </summary>
    private static PurchaseBillTotals ComputePurchaseBillTotals(CreatePurchaseBillDto dto)
    {
        PurchaseBillTotals Fail(string code, int status = StatusCodes.Status400BadRequest, decimal? expectedNet = null) =>
            new(Array.Empty<PurchaseBillLine>(), 0m, 0m, 0m, 0m, code, status, expectedNet);

        var lines = new List<PurchaseBillLine>(dto.Items.Count);
        foreach (var item in dto.Items)
        {
            if (item.Quantity <= 0m || item.Quantity != decimal.Truncate(item.Quantity) || item.Quantity > int.MaxValue)
            {
                return Fail("ERR_INVALID_PURCHASE_QUANTITY");
            }
            if (item.UnitCost < 0m)
            {
                return Fail("ERR_INVALID_PURCHASE_UNIT_COST");
            }

            var quantity = (int)item.Quantity;
            var unitCost = Math.Round(item.UnitCost, 4, MidpointRounding.AwayFromZero);
            var lineTotal = Math.Round(quantity * unitCost, 4, MidpointRounding.AwayFromZero);
            lines.Add(new PurchaseBillLine(item, quantity, unitCost, lineTotal));
        }

        var subtotal = lines.Sum(l => l.LineTotal);
        var discount = Math.Round(dto.DiscountAmount, 4, MidpointRounding.AwayFromZero);
        var shipping = Math.Round(dto.ShippingCost, 4, MidpointRounding.AwayFromZero);
        if (discount < 0m || discount > subtotal)
        {
            return Fail("ERR_INVALID_PURCHASE_DISCOUNT");
        }
        if (shipping < 0m)
        {
            return Fail("ERR_INVALID_PURCHASE_SHIPPING_COST");
        }

        var netTotal = subtotal - discount + shipping;

        var linesDisagree = lines.Any(l => Math.Abs(l.Item.LineTotal - l.LineTotal) > ClientTotalTolerance);
        if (linesDisagree ||
            Math.Abs(dto.Subtotal - subtotal) > ClientTotalTolerance ||
            Math.Abs(dto.NetTotal - netTotal) > ClientTotalTolerance)
        {
            return Fail("ERR_PURCHASE_TOTAL_MISMATCH", StatusCodes.Status422UnprocessableEntity, netTotal);
        }

        return new PurchaseBillTotals(lines, subtotal, discount, shipping, netTotal);
    }

    /// <summary>
    /// POST /api/purchases/extract-from-image
    /// Extracts purchase invoice data via Vision AI (Gemini) and performs strictly read-only supplier/catalog matching.
    /// NEVER mutates inventory or supplier balances.
    /// </summary>
    [HttpPost("extract-from-image")]
    [HasPermission(Permissions.Purchases.BillsCreate)]
    [RequestSizeLimit(10 * 1024 * 1024)]
    public async Task<IActionResult> ExtractFromImage(
        IFormFile? file,
        [FromForm] Guid? warehouseId = null,
        CancellationToken ct = default)
    {
        if (file == null || file.Length == 0)
        {
            return BadRequest(new { errorCode = "ERR_INVALID_FILE_FORMAT" });
        }

        if (file.Length > 10 * 1024 * 1024)
        {
            return BadRequest(new { errorCode = "ERR_FILE_TOO_LARGE" });
        }

        try
        {
            using var ms = new MemoryStream();
            await file.CopyToAsync(ms, ct);
            var extracted = await _invoiceOcrService.ExtractAndMatchAsync(
                ms.ToArray(),
                file.ContentType,
                file.FileName,
                warehouseId,
                ct);

            return Ok(extracted);
        }
        catch (OcrExtractionException ex)
        {
            return StatusCode(ex.StatusCode, new { errorCode = ex.ErrorCode });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected failure during purchase invoice AI OCR extraction");
            return StatusCode(500, new { errorCode = "ERR_OCR_EXTRACTION_FAILED" });
        }
    }

    /// <summary>
    /// Get purchase bills list with supplier, warehouse, treasury cashbox, and items summary.
    /// </summary>
    [HttpGet]
    [HasPermission(Permissions.Purchases.BillsView)]
    public async Task<ActionResult<IEnumerable<object>>> GetPurchaseBills([FromQuery] Guid? branchId = null)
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

        var tenantId = _context.CurrentTenantId;
        var query = _context.PurchaseBills
            .AsNoTracking()
            .Where(b => !tenantId.HasValue || b.TenantId == tenantId.Value);

        if (branchAccess.EffectiveBranchId.HasValue)
        {
            var filterBranchId = branchAccess.EffectiveBranchId.Value;
            query = query.Where(b => b.BranchId == filterBranchId);
        }
        else if (!branchAccess.AllBranchesAllowed)
        {
            var allowedIds = branchAccess.AllowedBranchIds;
            query = query.Where(b => b.BranchId.HasValue && allowedIds.Contains(b.BranchId.Value));
        }

        var branchNames = await _context.Branches
            .AsNoTracking()
            .Where(br => !tenantId.HasValue || br.TenantId == tenantId.Value)
            .ToDictionaryAsync(br => br.Id, br => br.Name);

        var bills = await query
            .Include(b => b.Supplier)
            .Include(b => b.TargetWarehouse)
            .Include(b => b.CashAccount)
            .Include(b => b.Items)
            .OrderByDescending(b => b.CreatedAt)
            .Select(b => new
            {
                b.Id,
                b.BillNumber,
                b.BranchId,
                BranchName = b.BranchId.HasValue ? branchNames.GetValueOrDefault(b.BranchId.Value, string.Empty) : string.Empty,
                b.SupplierRefNo,
                b.InvoiceDate,
                SupplierId = b.SupplierId,
                SupplierName = b.Supplier != null ? b.Supplier.CompanyName : string.Empty,
                TargetWarehouseId = b.TargetWarehouseId,
                TargetWarehouseName = b.TargetWarehouse != null ? b.TargetWarehouse.Name : string.Empty,
                b.PaymentType,
                b.PaymentTerms,
                b.Subtotal,
                b.DiscountAmount,
                b.ShippingCost,
                b.NetTotal,
                b.PaidAmount,
                b.RemainingAmount,
                b.BalanceDue,
                b.CashAccountId,
                CashAccountName = b.CashAccount != null ? b.CashAccount.Name : null,
                CashAccountCode = b.CashAccount != null ? b.CashAccount.Code : null,
                b.TreasuryAccountId,
                b.BillStatus,
                b.ReceivingStatus,
                b.GoodsReceiptId,
                b.HasReceivingDiscrepancy,
                b.CancelledAt,
                b.CancelReason,
                b.Notes,
                ItemsCount = b.Items.Count,
                TotalQuantity = b.Items.Sum(i => i.Quantity),
                Items = b.Items.Select(i => new
                {
                    i.Id,
                    i.ProductId,
                    i.ItemSku,
                    i.ItemBarcode,
                    i.ItemName,
                    i.UnitOfMeasure,
                    i.Quantity,
                    i.UnitCost,
                    i.SellingPrice,
                    i.LineTotal,
                    i.IsNewlyCreatedProduct
                }),
                b.CreatedAt
            })
            .ToListAsync();

        return Ok(bills);
    }

    /// <summary>
    /// Atomic Inbound Purchase Bill Transaction:
    /// 1. Validate payment terms (Cash / Credit / Partial) & treasury cashbox coverage
    /// 2. Create Inline Products/SKUs if new
    /// 3. Post Purchase Bill and Line Items
    /// 4. Update Warehouse Stock, Stock Movement & FIFO Cost Batches
    /// 5. Deduct PaidAmount from CashBox & log TreasuryTransaction outflow
    /// 6. Post Supplier Ledger & Accounts Payable for RemainingAmount
    /// </summary>
    [HttpPost]
    [HasPermission(Permissions.Purchases.BillsCreate)]
    public async Task<IActionResult> CreateAndPostPurchaseBill([FromBody] CreatePurchaseBillDto dto)
    {
        if (dto.Items == null || dto.Items.Count == 0)
        {
            return BadRequest(new { errorCode = "ERR_PURCHASE_ITEMS_REQUIRED" });
        }

        if (string.IsNullOrWhiteSpace(dto.SupplierRefNo))
        {
            return BadRequest(new { errorCode = "ERR_SUPPLIER_REF_REQUIRED" });
        }

        foreach (var itemDto in dto.Items)
        {
            if (itemDto.IsNewProduct && (!itemDto.SellingPrice.HasValue || itemDto.SellingPrice.Value <= 0m))
            {
                return BadRequest(new { errorCode = "ERR_SELLING_PRICE_REQUIRED" });
            }
        }

        // Every amount of the bill is computed here from the lines; the client's totals are only
        // compared against the result, so a bill is never posted for an amount the server did not compute.
        var computed = ComputePurchaseBillTotals(dto);
        if (computed.ErrorCode != null)
        {
            return StatusCode(computed.StatusCode, new
            {
                success = false,
                errorCode = computed.ErrorCode,
                domain = "PURCHASES",
                expectedNetTotal = computed.ExpectedNetTotal
            });
        }

        var rawPaymentType = !string.IsNullOrWhiteSpace(dto.PaymentType)
            ? dto.PaymentType.Trim()
            : (!string.IsNullOrWhiteSpace(dto.PaymentTerms) ? dto.PaymentTerms.Trim() : "Cash");

        string normalizedPaymentType = rawPaymentType.ToUpperInvariant() switch
        {
            "CASH" => "Cash",
            "CREDIT" => "Credit",
            "PARTIAL" => "Partial",
            _ => string.Empty
        };

        if (string.IsNullOrEmpty(normalizedPaymentType))
        {
            return BadRequest(new { errorCode = "ERR_INVALID_PAYMENT_TYPE" });
        }

        var netTotal = computed.NetTotal;
        if (netTotal <= 0m)
        {
            return BadRequest(new { errorCode = "ERR_INVALID_PAYMENT_AMOUNT" });
        }

        Guid? requestedCashAccountId = dto.CashAccountId.HasValue && dto.CashAccountId.Value != Guid.Empty
            ? dto.CashAccountId.Value
            : (Guid.TryParse(dto.TreasuryAccountId, out var parsedCashGuid) && parsedCashGuid != Guid.Empty
                ? parsedCashGuid
                : null);

        var hasCashAccountHint = requestedCashAccountId.HasValue || !string.IsNullOrWhiteSpace(dto.TreasuryAccountId);
        decimal paidAmount;
        decimal remainingAmount;

        switch (normalizedPaymentType)
        {
            case "Cash":
                if (!hasCashAccountHint)
                {
                    return BadRequest(new { errorCode = "ERR_TREASURY_ACCOUNT_REQUIRED" });
                }
                paidAmount = Math.Round(dto.PaidAmount, 4, MidpointRounding.AwayFromZero);
                if (Math.Abs(paidAmount - netTotal) > ClientTotalTolerance)
                {
                    return BadRequest(new { errorCode = "ERR_INVALID_PAYMENT_AMOUNT" });
                }
                paidAmount = netTotal;
                remainingAmount = 0.0000m;
                break;

            case "Credit":
                paidAmount = Math.Round(dto.PaidAmount, 4, MidpointRounding.AwayFromZero);
                if (paidAmount != 0m)
                {
                    return BadRequest(new { errorCode = "ERR_INVALID_PAYMENT_AMOUNT" });
                }
                paidAmount = 0.0000m;
                remainingAmount = netTotal;
                requestedCashAccountId = null;
                break;

            case "Partial":
                if (!hasCashAccountHint)
                {
                    return BadRequest(new { errorCode = "ERR_TREASURY_ACCOUNT_REQUIRED" });
                }
                paidAmount = Math.Round(dto.PaidAmount, 4, MidpointRounding.AwayFromZero);
                if (paidAmount <= 0m || paidAmount >= netTotal)
                {
                    return BadRequest(new { errorCode = "ERR_INVALID_PARTIAL_PAYMENT_AMOUNT" });
                }
                remainingAmount = Math.Round(netTotal - paidAmount, 4, MidpointRounding.AwayFromZero);
                if (dto.RemainingAmount.HasValue &&
                    Math.Abs(Math.Round(dto.RemainingAmount.Value, 4, MidpointRounding.AwayFromZero) - remainingAmount) > ClientTotalTolerance)
                {
                    return BadRequest(new { errorCode = "ERR_INVALID_PAYMENT_AMOUNT" });
                }
                break;

            default:
                return BadRequest(new { errorCode = "ERR_INVALID_PAYMENT_TYPE" });
        }

        var tenantId = _context.CurrentTenantId;
        var actorName = CurrentActorName;

        // Begin Atomic Database Transaction
        await using var transaction = await _context.Database.BeginTransactionAsync();

        try
        {
            // The supplier row is locked before its balance is read (lock order: supplier, then cash box,
            // the order the supplier payment uses). Ids are resolved untracked first so the locked load
            // returns fresh values instead of an already-tracked copy.
            Supplier? supplier = null;
            Guid? existingSupplierId = null;
            if (dto.SupplierId.HasValue && dto.SupplierId.Value != Guid.Empty)
            {
                existingSupplierId = await _context.Suppliers
                    .AsNoTracking()
                    .Where(s => s.Id == dto.SupplierId.Value && (!tenantId.HasValue || s.TenantId == tenantId.Value))
                    .Select(s => (Guid?)s.Id)
                    .FirstOrDefaultAsync();
            }

            if (existingSupplierId == null && !string.IsNullOrWhiteSpace(dto.NewSupplierName))
            {
                var trimmedSup = dto.NewSupplierName.Trim();
                existingSupplierId = await _context.Suppliers
                    .AsNoTracking()
                    .Where(s =>
                        s.CompanyName.ToLower() == trimmedSup.ToLower() &&
                        s.IsActive &&
                        (!tenantId.HasValue || s.TenantId == tenantId.Value))
                    .OrderBy(s => s.CreatedAt)
                    .Select(s => (Guid?)s.Id)
                    .FirstOrDefaultAsync();

                if (existingSupplierId == null)
                {
                    supplier = new Supplier
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        Code = $"SUP-{DateTime.UtcNow:yyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                        CompanyName = trimmedSup,
                        ContactPerson = trimmedSup,
                        Phone = dto.NewSupplierPhone?.Trim(),
                        CurrentBalance = 0.0000m,
                        IsActive = true,
                        CreatedAt = DateTime.UtcNow,
                        UpdatedAt = DateTime.UtcNow
                    };
                    _context.Suppliers.Add(supplier);
                }
            }

            if (existingSupplierId.HasValue)
            {
                supplier = await _context.Suppliers
                    .FromSqlInterpolated($@"SELECT * FROM suppliers WHERE id = {existingSupplierId.Value} FOR UPDATE")
                    .FirstOrDefaultAsync();
            }

            if (supplier == null)
            {
                await transaction.RollbackAsync();
                return NotFound(new { errorCode = "ERR_SUPPLIER_NOT_FOUND" });
            }

            ERP.Warehouse.Api.Models.Warehouse? warehouse = null;
            if (dto.TargetWarehouseId.HasValue && dto.TargetWarehouseId.Value != Guid.Empty)
            {
                warehouse = await _context.Warehouses
                    .FirstOrDefaultAsync(w =>
                        w.Id == dto.TargetWarehouseId.Value &&
                        w.IsActive &&
                        (!tenantId.HasValue || w.TenantId == tenantId.Value));
            }
            else if (!string.IsNullOrWhiteSpace(dto.TargetWarehouseCode))
            {
                var whCodeLower = dto.TargetWarehouseCode.Trim().ToLowerInvariant();
                warehouse = await _context.Warehouses
                    .FirstOrDefaultAsync(w =>
                        w.Code.ToLower() == whCodeLower &&
                        w.IsActive &&
                        (!tenantId.HasValue || w.TenantId == tenantId.Value));

                if (warehouse == null && tenantId.HasValue && whCodeLower == "wh-01")
                {
                    var fallbackAccess = await _branchContext.ResolveBranchContextAsync(dto.BranchId, requireSingleBranch: false);
                    if (fallbackAccess.Success && fallbackAccess.EffectiveBranchId.HasValue)
                    {
                        var scopeFallback = await _branchContext.ResolveAccessibleWarehousesAsync(
                            fallbackAccess.TenantId,
                            fallbackAccess.EffectiveBranchId.Value);
                        if (scopeFallback.InternalWarehouseId.HasValue)
                        {
                            warehouse = await _context.Warehouses
                                .IgnoreQueryFilters()
                                .FirstOrDefaultAsync(w => w.Id == scopeFallback.InternalWarehouseId.Value && w.IsActive);
                        }
                    }
                }
            }
            if (warehouse == null)
            {
                await transaction.RollbackAsync();
                return BadRequest(new { errorCode = "INVALID_WAREHOUSE" });
            }

            var branchAccess = await _branchContext.ResolveBranchContextAsync(dto.BranchId ?? warehouse.BranchId, requireSingleBranch: true);
            if (!branchAccess.Success || !branchAccess.EffectiveBranchId.HasValue)
            {
                await transaction.RollbackAsync();
                return StatusCode(branchAccess.HttpStatusCode, new
                {
                    success = false,
                    errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_REQUIRED",
                    domain = branchAccess.Domain ?? "BRANCH"
                });
            }
            var resolvedBranchId = branchAccess.EffectiveBranchId.Value;

            var scope = await _branchContext.ResolveAccessibleWarehousesAsync(branchAccess.TenantId, resolvedBranchId);
            if (!scope.AccessibleWarehouseIds.Contains(warehouse.Id))
            {
                await transaction.RollbackAsync();
                return StatusCode(StatusCodes.Status403Forbidden, new
                {
                    success = false,
                    errorCode = "ERR_WAREHOUSE_NOT_LINKED_TO_BRANCH",
                    domain = "BRANCH"
                });
            }

            // Validate & Lock Treasury CashBox BEFORE mutating stock or ledgers when PaidAmount > 0
            CashBox? selectedCashBox = null;
            decimal previousCashBoxBalance = 0.0000m;
            if (paidAmount > 0m)
            {
                Guid? cashBoxId = null;
                if (requestedCashAccountId.HasValue)
                {
                    cashBoxId = await _context.CashBoxes
                        .AsNoTracking()
                        .Where(cb =>
                            cb.Id == requestedCashAccountId.Value &&
                            cb.IsActive &&
                            (!tenantId.HasValue || cb.TenantId == tenantId.Value))
                        .Select(cb => (Guid?)cb.Id)
                        .FirstOrDefaultAsync();
                }
                else if (!string.IsNullOrWhiteSpace(dto.TreasuryAccountId))
                {
                    var code = dto.TreasuryAccountId.Trim().ToUpperInvariant();
                    cashBoxId = await _context.CashBoxes
                        .AsNoTracking()
                        .OrderBy(cb => cb.Code)
                        .Where(cb =>
                            cb.IsActive &&
                            (!tenantId.HasValue || cb.TenantId == tenantId.Value) &&
                            (cb.Code.ToUpper() == code || (code == "ACC-01" && cb.Code.ToUpper() == "CB-01")))
                        .Select(cb => (Guid?)cb.Id)
                        .FirstOrDefaultAsync();
                }

                // Locked before the balance check, so two bills paid from the same box cannot both
                // pass the check and overwrite each other's deduction.
                if (cashBoxId.HasValue)
                {
                    selectedCashBox = await _context.CashBoxes
                        .FromSqlInterpolated($@"SELECT * FROM cash_boxes WHERE id = {cashBoxId.Value} AND is_active = true FOR UPDATE")
                        .FirstOrDefaultAsync();
                }

                if (selectedCashBox == null)
                {
                    await transaction.RollbackAsync();
                    return BadRequest(new { errorCode = "ERR_TREASURY_ACCOUNT_NOT_FOUND" });
                }

                if (selectedCashBox.CurrentBalance < paidAmount)
                {
                    await transaction.RollbackAsync();
                    return BadRequest(new
                    {
                        errorCode = "ERR_INSUFFICIENT_TREASURY_BALANCE",
                        availableBalance = selectedCashBox.CurrentBalance,
                        requiredAmount = paidAmount
                    });
                }

                previousCashBoxBalance = selectedCashBox.CurrentBalance;
                selectedCashBox.CurrentBalance = Math.Round(selectedCashBox.CurrentBalance - paidAmount, 4, MidpointRounding.AwayFromZero);
                selectedCashBox.UpdatedAt = DateTime.UtcNow;
            }

            // A purchase bill is a money document and must belong to a tenant; its number and the
            // receipt number come from the tenant's sequences inside this transaction (no random fallback).
            var documentTenantId = branchAccess.TenantId != Guid.Empty ? branchAccess.TenantId : (tenantId ?? Guid.Empty);
            if (documentTenantId == Guid.Empty)
            {
                await transaction.RollbackAsync();
                return BadRequest(new { errorCode = "ERR_TENANT_REQUIRED", domain = "PURCHASE" });
            }

            var billNumber = await _sequenceGenerator.NextCodeAsync(documentTenantId, SequenceEntityType.PurchaseBill);
            var purchaseBill = new PurchaseBill
            {
                Id = Guid.NewGuid(),
                TenantId = documentTenantId,
                BranchId = resolvedBranchId,
                BillNumber = billNumber,
                SupplierId = supplier.Id,
                SupplierRefNo = dto.SupplierRefNo.Trim(),
                InvoiceDate = dto.InvoiceDate.Kind == DateTimeKind.Unspecified
                    ? DateTime.SpecifyKind(dto.InvoiceDate, DateTimeKind.Utc)
                    : dto.InvoiceDate.ToUniversalTime(),
                TargetWarehouseId = warehouse.Id,
                PaymentType = normalizedPaymentType,
                PaymentTerms = normalizedPaymentType.ToUpperInvariant(),
                Subtotal = computed.Subtotal,
                DiscountAmount = computed.DiscountAmount,
                ShippingCost = computed.ShippingCost,
                NetTotal = netTotal,
                PaidAmount = paidAmount,
                RemainingAmount = remainingAmount,
                BalanceDue = remainingAmount,
                CashAccountId = selectedCashBox?.Id,
                TreasuryAccountId = selectedCashBox?.Id.ToString(),
                BillStatus = "POSTED",
                ReceivingStatus = PurchaseReceivingStatuses.PendingReceipt,
                HasReceivingDiscrepancy = false,
                Notes = dto.Notes,
                CreatedAt = DateTime.UtcNow
            };

            var receiptNumber = await _sequenceGenerator.NextCodeAsync(documentTenantId, SequenceEntityType.GoodsReceipt);

            var goodsReceipt = new GoodsReceiptOrder
            {
                Id = Guid.NewGuid(),
                TenantId = documentTenantId,
                BranchId = resolvedBranchId,
                WarehouseId = warehouse.Id,
                PurchaseBillId = purchaseBill.Id,
                ReceiptNumber = receiptNumber,
                SourceType = "PURCHASE_BILL",
                SourceReference = purchaseBill.BillNumber,
                SupplierName = supplier.CompanyName,
                Status = GoodsReceiptStatuses.PendingReceipt,
                HasDiscrepancy = false,
                Notes = dto.Notes,
                CreatedByName = actorName,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            };
            purchaseBill.GoodsReceiptId = goodsReceipt.Id;

            _context.PurchaseBills.Add(purchaseBill);
            _context.GoodsReceiptOrders.Add(goodsReceipt);

            // Landed cost per unit (spec D7): each line carries its share of the bill discount and the
            // shipping cost, by line value. This is the cost the goods enter inventory at on receipt.
            var landedUnitCosts = WeightedAverageCost.LandedUnitCosts(
                computed.Lines.Select(l => ((decimal)l.Quantity, l.LineTotal)).ToList(),
                computed.DiscountAmount,
                computed.ShippingCost);
            var lineIndex = -1;

            // Process Each Line Item (quantities, unit costs and line totals validated and computed above)
            foreach (var line in computed.Lines)
            {
                lineIndex++;
                var landedUnitCost = landedUnitCosts[lineIndex];
                var itemDto = line.Item;
                Product? targetProduct = null;

                if (!itemDto.IsNewProduct && itemDto.ProductId.HasValue && itemDto.ProductId.Value != Guid.Empty)
                {
                    targetProduct = await _context.Products
                        .FirstOrDefaultAsync(p => p.Id == itemDto.ProductId.Value && (!tenantId.HasValue || p.TenantId == tenantId.Value));
                }

                if (targetProduct == null && !itemDto.IsNewProduct)
                {
                    if (!string.IsNullOrWhiteSpace(itemDto.Barcode))
                    {
                        var bc = itemDto.Barcode.Trim();
                        targetProduct = await _context.Products
                            .FirstOrDefaultAsync(p => p.Barcode == bc && (!tenantId.HasValue || p.TenantId == tenantId.Value));
                    }
                    if (targetProduct == null && !string.IsNullOrWhiteSpace(itemDto.Sku))
                    {
                        var sku = itemDto.Sku.Trim();
                        targetProduct = await _context.Products
                            .FirstOrDefaultAsync(p => p.Sku == sku && (!tenantId.HasValue || p.TenantId == tenantId.Value));
                    }
                }

                int effectiveQty = line.Quantity;
                bool isNewlyCreated = false;
                decimal resolvedSellingPrice;
                decimal roundedUnitCost = line.UnitCost;

                if (targetProduct == null)
                {
                    if (!itemDto.SellingPrice.HasValue || itemDto.SellingPrice.Value <= 0m)
                    {
                        await transaction.RollbackAsync();
                        return BadRequest(new { errorCode = "ERR_SELLING_PRICE_REQUIRED" });
                    }

                    resolvedSellingPrice = Math.Round(itemDto.SellingPrice.Value, 4, MidpointRounding.AwayFromZero);

                    Guid? catId = null;
                    if (!string.IsNullOrWhiteSpace(itemDto.CategoryName))
                    {
                        var catName = itemDto.CategoryName.Trim();
                        var cat = await _context.Categories
                            .FirstOrDefaultAsync(c => c.Name == catName && (!tenantId.HasValue || c.TenantId == tenantId.Value));
                        if (cat == null)
                        {
                            cat = new Category
                            {
                                Id = Guid.NewGuid(),
                                TenantId = tenantId,
                                Name = catName,
                                Code = $"CAT-{Random.Shared.Next(100, 999)}",
                                CreatedAt = DateTime.UtcNow
                            };
                            _context.Categories.Add(cat);
                        }
                        catId = cat.Id;
                    }

                    var resolvedSku = !string.IsNullOrWhiteSpace(itemDto.Sku)
                        ? itemDto.Sku.Trim().ToUpperInvariant()
                        : (tenantId.HasValue && tenantId.Value != Guid.Empty
                            ? await _sequenceGenerator.NextCodeAsync(tenantId.Value, SequenceEntityType.Product)
                            : throw new InvalidOperationException("ERR_TENANT_REQUIRED"));

                    targetProduct = new Product
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        Sku = resolvedSku,
                        Barcode = string.IsNullOrWhiteSpace(itemDto.Barcode)
                            ? null
                            : itemDto.Barcode.Trim(),
                        Name = itemDto.Name.Trim(),
                        CategoryId = catId,
                        UnitOfMeasure = itemDto.UnitOfMeasure,
                        // No stock yet: the first receipt sets the average to its landed cost.
                        CostPrice = landedUnitCost,
                        SellingPrice = resolvedSellingPrice,
                        RequiresSerialNumber = itemDto.RequiresSerialTracking ?? itemDto.RequiresSerialNumber ?? false,
                        WarrantyMonths = Math.Max(0, itemDto.WarrantyMonths ?? 0),
                        HasExpiryDate = itemDto.HasExpiryDate ?? false,
                        DefaultShelfLifeDays = itemDto.DefaultShelfLifeDays.HasValue && itemDto.DefaultShelfLifeDays.Value > 0 ? itemDto.DefaultShelfLifeDays.Value : null,
                        MinStockLevel = 5,
                        MaxStockLevel = 1000,
                        IsActive = true,
                        CreatedAt = DateTime.UtcNow
                    };

                    _context.Products.Add(targetProduct);
                    isNewlyCreated = true;
                }
                else
                {
                    // The cost of an existing product is not touched here: the bill only orders the
                    // goods. The weighted average moves when they are received (GoodsReceiptService).
                    if (itemDto.RequiresSerialTracking.HasValue)
                    {
                        targetProduct.RequiresSerialNumber = itemDto.RequiresSerialTracking.Value;
                    }
                    else if (itemDto.RequiresSerialNumber.HasValue)
                    {
                        targetProduct.RequiresSerialNumber = itemDto.RequiresSerialNumber.Value;
                    }
                    if (itemDto.WarrantyMonths.HasValue && itemDto.WarrantyMonths.Value >= 0)
                    {
                        targetProduct.WarrantyMonths = itemDto.WarrantyMonths.Value;
                    }
                    if (itemDto.HasExpiryDate.HasValue && itemDto.HasExpiryDate.Value && !targetProduct.HasExpiryDate)
                    {
                        targetProduct.HasExpiryDate = true;
                    }
                    if (itemDto.SellingPrice.HasValue && itemDto.SellingPrice.Value > 0m)
                    {
                        var manualSelling = Math.Round(itemDto.SellingPrice.Value, 4, MidpointRounding.AwayFromZero);
                        if (targetProduct.SellingPrice != manualSelling)
                        {
                            targetProduct.SellingPrice = manualSelling;
                            targetProduct.UpdatedAt = DateTime.UtcNow;
                        }
                        resolvedSellingPrice = manualSelling;
                    }
                    else
                    {
                        resolvedSellingPrice = targetProduct.SellingPrice;
                    }
                }

                // Validate batch splits for expiry-tracked products before creating bill/GRN
                List<BatchSplitInputDto>? resolvedBatchSplits = null;
                if (targetProduct.HasExpiryDate)
                {
                    if (itemDto.BatchSplits != null && itemDto.BatchSplits.Count > 0)
                    {
                        resolvedBatchSplits = itemDto.BatchSplits;
                    }
                    else if (itemDto.ExpiryDate.HasValue)
                    {
                        resolvedBatchSplits = new List<BatchSplitInputDto>
                        {
                            new BatchSplitInputDto
                            {
                                BatchNumber = itemDto.BatchNumber,
                                ProductionDate = itemDto.ProductionDate,
                                ExpiryDate = itemDto.ExpiryDate,
                                Quantity = effectiveQty,
                                AllowExpiredQuarantineOverride = itemDto.AllowExpiredQuarantineOverride
                            }
                        };
                    }

                    if (resolvedBatchSplits == null || resolvedBatchSplits.Count == 0)
                    {
                        await transaction.RollbackAsync();
                        return BadRequest(new
                        {
                            success = false,
                            errorCode = "ERR_BATCH_EXPIRY_REQUIRED",
                            domain = "INVENTORY",
                            metadata = new { productId = targetProduct.Id, sku = targetProduct.Sku }
                        });
                    }

                    decimal splitTotal = 0m;
                    var today = _batchService.GetTenantToday();
                    var canOverrideExpired = ProductsController.HasApproveAdjustmentPermission(User);
                    foreach (var sp in resolvedBatchSplits)
                    {
                        if (sp.Quantity <= 0m)
                        {
                            await transaction.RollbackAsync();
                            return BadRequest(new { success = false, errorCode = "ERR_INVALID_QUANTITY", domain = "INVENTORY" });
                        }
                        if (!sp.ExpiryDate.HasValue)
                        {
                            await transaction.RollbackAsync();
                            return BadRequest(new
                            {
                                success = false,
                                errorCode = "ERR_BATCH_EXPIRY_REQUIRED",
                                domain = "INVENTORY",
                                metadata = new { productId = targetProduct.Id, sku = targetProduct.Sku }
                            });
                        }
                        if (sp.ProductionDate.HasValue && sp.ProductionDate.Value > sp.ExpiryDate.Value)
                        {
                            await transaction.RollbackAsync();
                            return BadRequest(new { success = false, errorCode = "ERR_INVALID_PRODUCTION_DATE", domain = "INVENTORY" });
                        }
                        if (sp.ExpiryDate.Value <= today)
                        {
                            if (!sp.AllowExpiredQuarantineOverride)
                            {
                                await transaction.RollbackAsync();
                                return UnprocessableEntity(new
                                {
                                    success = false,
                                    errorCode = "ERR_PAST_EXPIRY_DATE",
                                    domain = "INVENTORY",
                                    metadata = new { productId = targetProduct.Id, sku = targetProduct.Sku, expiryDate = sp.ExpiryDate.Value.ToString("yyyy-MM-dd") }
                                });
                            }
                            if (!canOverrideExpired)
                            {
                                await transaction.RollbackAsync();
                                return StatusCode(StatusCodes.Status403Forbidden, new
                                {
                                    success = false,
                                    errorCode = "ERR_EXPIRED_RECEIPT_OVERRIDE_FORBIDDEN",
                                    domain = "INVENTORY"
                                });
                            }
                        }
                        splitTotal += sp.Quantity;
                    }

                    if (Math.Abs(splitTotal - effectiveQty) > 0.0001m)
                    {
                        await transaction.RollbackAsync();
                        return BadRequest(new
                        {
                            success = false,
                            errorCode = "ERR_BATCH_SPLIT_QUANTITY_MISMATCH",
                            domain = "INVENTORY",
                            metadata = new { expectedQuantity = effectiveQty, splitQuantity = splitTotal }
                        });
                    }
                }

                string? batchSplitsJson = resolvedBatchSplits != null && resolvedBatchSplits.Count > 0
                    ? JsonSerializer.Serialize(resolvedBatchSplits)
                    : null;

                // Line Item Record
                var billItem = new PurchaseBillItem
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    BillId = purchaseBill.Id,
                    ProductId = targetProduct.Id,
                    ItemSku = targetProduct.Sku,
                    ItemBarcode = targetProduct.Barcode,
                    ItemName = targetProduct.Name,
                    UnitOfMeasure = itemDto.UnitOfMeasure,
                    Quantity = effectiveQty,
                    UnitCost = roundedUnitCost,
                    SellingPrice = resolvedSellingPrice,
                    LineTotal = line.LineTotal,
                    IsNewlyCreatedProduct = isNewlyCreated,
                    BatchSplitsJson = batchSplitsJson,
                    CreatedAt = DateTime.UtcNow
                };
                _context.PurchaseBillItems.Add(billItem);

                // Validate optional pre-entered serials early without activating stock until Storekeeper receipt confirmation
                var rawSerials = (itemDto.SerialNumbers ?? new List<string>())
                    .Where(sn => !string.IsNullOrWhiteSpace(sn))
                    .Select(sn => sn.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (rawSerials.Count > 0)
                {
                    if (rawSerials.Count != effectiveQty)
                    {
                        await transaction.RollbackAsync();
                        return BadRequest(new
                        {
                            errorCode = "ERR_SERIAL_COUNT_MISMATCH",
                            expected = effectiveQty,
                            provided = rawSerials.Count
                        });
                    }

                    var lowerSerials = rawSerials.Select(s => s.ToLowerInvariant()).ToList();
                    var duplicates = await _context.ProductSerials
                        .Where(ps => lowerSerials.Contains(ps.SerialNumber.ToLower()) && (!tenantId.HasValue || ps.TenantId == tenantId.Value))
                        .Select(ps => ps.SerialNumber)
                        .ToListAsync();

                    if (duplicates.Count > 0)
                    {
                        await transaction.RollbackAsync();
                        return BadRequest(new
                        {
                            errorCode = "ERR_SERIAL_ALREADY_EXISTS",
                            conflictingSerials = duplicates
                        });
                    }
                }

                var existingShelf = await _context.WarehouseStocks
                    .AsNoTracking()
                    .Where(ws => ws.WarehouseId == warehouse.Id && ws.ProductId == targetProduct.Id)
                    .Select(ws => ws.ShelfLocation)
                    .FirstOrDefaultAsync();

                var effectiveWarrantyMonths = Math.Max(0, itemDto.WarrantyMonths ?? targetProduct.WarrantyMonths);
                _context.GoodsReceiptOrderItems.Add(new GoodsReceiptOrderItem
                {
                    Id = Guid.NewGuid(),
                    TenantId = documentTenantId,
                    GoodsReceiptOrderId = goodsReceipt.Id,
                    PurchaseBillItemId = billItem.Id,
                    ProductId = targetProduct.Id,
                    OrderedQuantity = effectiveQty,
                    ReceivedQuantity = null,
                    DiscrepancyQuantity = 0.0000m,
                    // Landed cost (supplier price less discount share plus shipping share): the cost
                    // the received units enter the weighted average at.
                    UnitCost = landedUnitCost,
                    ShelfLocation = string.IsNullOrWhiteSpace(existingShelf) ? null : existingShelf.Trim(),
                    SerialNumbersJson = rawSerials.Count > 0 ? JsonSerializer.Serialize(rawSerials) : null,
                    RequiresSerialNumber = targetProduct.RequiresSerialNumber,
                    WarrantyMonths = effectiveWarrantyMonths,
                    BatchSplitsJson = batchSplitsJson
                });
            }

            // Record Treasury Outflow Ledger Entry when PaidAmount > 0
            if (paidAmount > 0m && selectedCashBox != null)
            {
                _context.TreasuryTransactions.Add(new TreasuryTransaction
                {
                    TenantId = tenantId,
                    BranchId = resolvedBranchId,
                    CashBoxId = selectedCashBox.Id,
                    PurchaseBillId = purchaseBill.Id,
                    SupplierId = supplier.Id,
                    TransactionType = "PAYMENT",
                    Amount = paidAmount,
                    BalanceAfter = selectedCashBox.CurrentBalance,
                    ReferenceNumber = purchaseBill.BillNumber,
                    Notes = $"{purchaseBill.BillNumber} - {supplier.CompanyName}",
                    CreatedBy = actorName,
                    CreatedAt = DateTimeOffset.UtcNow
                });
            }

            // Supplier Ledger Posting & Accounts Payable Balance Update
            decimal previousSupplierBalance = supplier.CurrentBalance;
            decimal runningBalance = Math.Round(previousSupplierBalance + netTotal, 4, MidpointRounding.AwayFromZero);

            _context.SupplierLedgers.Add(new SupplierLedger
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                SupplierId = supplier.Id,
                TransactionType = "PURCHASE_BILL",
                ReferenceId = purchaseBill.Id,
                ReferenceNumber = purchaseBill.BillNumber,
                Debit = 0.0000m,
                Credit = netTotal,
                RunningBalance = runningBalance,
                Notes = $"{purchaseBill.BillNumber} ({dto.SupplierRefNo.Trim()})",
                CreatedAt = DateTime.UtcNow
            });

            if (paidAmount > 0m)
            {
                runningBalance = Math.Round(runningBalance - paidAmount, 4, MidpointRounding.AwayFromZero);
                _context.SupplierLedgers.Add(new SupplierLedger
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    SupplierId = supplier.Id,
                    TransactionType = "PAYMENT_VOUCHER",
                    ReferenceId = purchaseBill.Id,
                    ReferenceNumber = purchaseBill.BillNumber,
                    Debit = paidAmount,
                    Credit = 0.0000m,
                    RunningBalance = runningBalance,
                    Notes = selectedCashBox != null
                        ? $"{purchaseBill.BillNumber} - {selectedCashBox.Name}"
                        : purchaseBill.BillNumber,
                    CreatedAt = DateTime.UtcNow
                });
            }

            supplier.CurrentBalance = Math.Round(previousSupplierBalance + remainingAmount, 4, MidpointRounding.AwayFromZero);
            supplier.UpdatedAt = DateTime.UtcNow;

            _context.AuditLogs.Add(new AuditLog
            {
                TenantId = tenantId,
                UserId = actorName,
                Username = actorName,
                Action = "CREATE_PURCHASE_BILL",
                EntityName = "purchase_bills",
                EntityId = purchaseBill.Id.ToString(),
                OldValues = JsonSerializer.Serialize(new
                {
                    SupplierBalance = previousSupplierBalance,
                    CashBoxBalance = previousCashBoxBalance
                }),
                NewValues = JsonSerializer.Serialize(new
                {
                    BillNumber = purchaseBill.BillNumber,
                    PaymentType = purchaseBill.PaymentType,
                    NetTotal = purchaseBill.NetTotal,
                    PaidAmount = purchaseBill.PaidAmount,
                    RemainingAmount = purchaseBill.RemainingAmount,
                    CashBoxId = selectedCashBox?.Id,
                    CashBoxBalance = selectedCashBox?.CurrentBalance,
                    SupplierBalance = supplier.CurrentBalance
                }),
                Timestamp = DateTimeOffset.UtcNow
            });

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            if (_realtimePublisher != null && tenantId.HasValue && tenantId.Value != Guid.Empty)
            {
                var billIdStr = purchaseBill.Id.ToString();
                await _realtimePublisher.PublishTenantEventAsync(tenantId.Value, RealtimeEventTypes.InventoryUpdated, billIdStr);
                await _realtimePublisher.PublishTenantEventAsync(tenantId.Value, RealtimeEventTypes.InvoiceOrTreasuryUpdated, billIdStr);
            }

            _logger.LogInformation(
                "Posted purchase bill {BillNumber} ({PaymentType}) for supplier {SupplierName}: Net={NetTotal}, Paid={PaidAmount}, Remaining={RemainingAmount}",
                purchaseBill.BillNumber, purchaseBill.PaymentType, supplier.CompanyName, netTotal, paidAmount, remainingAmount);

            return Ok(new
            {
                success = true,
                billId = purchaseBill.Id,
                billNumber = purchaseBill.BillNumber,
                receivingStatus = purchaseBill.ReceivingStatus,
                goodsReceiptId = goodsReceipt.Id,
                goodsReceiptNumber = goodsReceipt.ReceiptNumber,
                paymentType = purchaseBill.PaymentType,
                subtotal = purchaseBill.Subtotal,
                discountAmount = purchaseBill.DiscountAmount,
                shippingCost = purchaseBill.ShippingCost,
                netTotal = purchaseBill.NetTotal,
                paidAmount = purchaseBill.PaidAmount,
                remainingAmount = purchaseBill.RemainingAmount,
                balanceDue = purchaseBill.BalanceDue,
                cashAccountId = purchaseBill.CashAccountId,
                cashAccountName = selectedCashBox?.Name,
                cashAccountNewBalance = selectedCashBox?.CurrentBalance,
                supplierId = supplier.Id,
                supplierNewBalance = supplier.CurrentBalance,
                itemsCount = dto.Items.Count
            });
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            _logger.LogError(ex, "Failed to commit atomic purchase bill transaction");
            return StatusCode(500, new
            {
                success = false,
                errorCode = "ERR_PURCHASE_POST_FAILED"
            });
        }
    }

    /// <summary>
    /// Cancels / Voids a confirmed Purchase Bill atomically:
    /// 1. Reverses stock quantities, FIFO batches, and available serials
    /// 2. Reduces Supplier balance by RemainingAmount with SupplierLedger reversal
    /// 3. Refunds PaidAmount back to the linked CashBox with a TreasuryTransaction REFUND entry
    /// </summary>
    [HttpPost("{id:guid}/cancel")]
    [HttpPost("{id:guid}/void")]
    [HasPermission(Permissions.Purchases.BillsDelete)]
    public async Task<IActionResult> CancelPurchaseBill(Guid id, [FromBody] CancelPurchaseBillDto? request)
    {
        var tenantId = _context.CurrentTenantId;
        var actorName = CurrentActorName;
        var reason = string.IsNullOrWhiteSpace(request?.Reason) ? null : request.Reason.Trim();

        await using var transaction = await _context.Database.BeginTransactionAsync();

        try
        {
            var bill = await _context.PurchaseBills
                .Include(b => b.Items)
                .Include(b => b.Supplier)
                .FirstOrDefaultAsync(b => b.Id == id && (!tenantId.HasValue || b.TenantId == tenantId.Value));

            if (bill == null)
            {
                await transaction.RollbackAsync();
                return NotFound(new { errorCode = "ERR_PURCHASE_BILL_NOT_FOUND" });
            }

            if (bill.BranchId.HasValue)
            {
                var branchAccess = await _branchContext.ResolveBranchContextAsync(bill.BranchId, requireSingleBranch: false);
                if (!branchAccess.Success)
                {
                    await transaction.RollbackAsync();
                    return StatusCode(branchAccess.HttpStatusCode, new
                    {
                        success = false,
                        errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                        domain = branchAccess.Domain ?? "BRANCH"
                    });
                }
            }

            if (string.Equals(bill.BillStatus, "CANCELLED", StringComparison.OrdinalIgnoreCase))
            {
                await transaction.RollbackAsync();
                return BadRequest(new { errorCode = "ERR_PURCHASE_ALREADY_CANCELLED" });
            }

            var hasLinkedReturn = await _context.PurchaseReturns
                .AnyAsync(r => r.OriginalBillId == bill.Id && r.Status != "CANCELLED");
            if (hasLinkedReturn)
            {
                await transaction.RollbackAsync();
                return Conflict(new { errorCode = "ERR_PURCHASE_HAS_LINKED_DOCUMENTS" });
            }

            // Ensure no serials from this purchase bill have already been sold
            var billSerials = await _context.ProductSerials
                .Where(ps => ps.PurchaseBillId == bill.Id && (!tenantId.HasValue || ps.TenantId == tenantId.Value))
                .ToListAsync();

            if (billSerials.Any(ps => string.Equals(ps.Status, "Sold", StringComparison.OrdinalIgnoreCase)))
            {
                await transaction.RollbackAsync();
                return BadRequest(new { errorCode = "ERR_SERIAL_ALREADY_SOLD" });
            }

            var linkedReceipt = await _context.GoodsReceiptOrders
                .Include(gr => gr.Items)
                .FirstOrDefaultAsync(gr =>
                    (gr.PurchaseBillId == bill.Id || (bill.GoodsReceiptId.HasValue && gr.Id == bill.GoodsReceiptId.Value))
                    && (!tenantId.HasValue || gr.TenantId == tenantId.Value));

            if (string.Equals(bill.ReceivingStatus, PurchaseReceivingStatuses.PendingReceipt, StringComparison.OrdinalIgnoreCase))
            {
                if (linkedReceipt != null && !string.Equals(linkedReceipt.Status, GoodsReceiptStatuses.Cancelled, StringComparison.OrdinalIgnoreCase))
                {
                    linkedReceipt.Status = GoodsReceiptStatuses.Cancelled;
                    linkedReceipt.UpdatedAtUtc = DateTime.UtcNow;
                }
                bill.ReceivingStatus = PurchaseReceivingStatuses.Cancelled;
            }
            else
            {
                // 1. Reverse Inventory Quantities, Stock Movements & FIFO Batches (using actual received quantities if tracked)
                var receivedByItemId = linkedReceipt?.Items
                    .Where(i => i.PurchaseBillItemId.HasValue)
                    .ToDictionary(i => i.PurchaseBillItemId!.Value, i => (int)Math.Round(i.ReceivedQuantity ?? i.OrderedQuantity, MidpointRounding.AwayFromZero))
                    ?? new Dictionary<Guid, int>();

                // The goods leave at the landed cost they were received at (weighted-average costing).
                var receivedCostByItemId = linkedReceipt?.Items
                    .Where(i => i.PurchaseBillItemId.HasValue)
                    .ToDictionary(i => i.PurchaseBillItemId!.Value, i => i.UnitCost)
                    ?? new Dictionary<Guid, decimal>();

                var costTenantId = bill.TenantId ?? tenantId;
                if (!costTenantId.HasValue || costTenantId.Value == Guid.Empty)
                {
                    await transaction.RollbackAsync();
                    return BadRequest(new { errorCode = "ERR_TENANT_REQUIRED" });
                }

                var reversalMovement = new StockMovement
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    BranchId = bill.BranchId,
                    MovementNumber = $"MOV-VOID-{DateTime.UtcNow:yyyyMMdd}-{Random.Shared.Next(1000, 9999)}",
                    MovementType = "Purchase_Cancellation",
                    FromWarehouseId = bill.TargetWarehouseId,
                    ToWarehouseId = null,
                    ReferenceNumber = bill.BillNumber,
                    Notes = reason ?? bill.BillNumber,
                    CreatedBy = actorName,
                    MovementDate = DateTime.UtcNow
                };

                bool anyReversedMovement = false;
                foreach (var item in bill.Items.OrderBy(i => i.ProductId))
                {
                    var qtyToReverse = receivedByItemId.TryGetValue(item.Id, out var actualRec) ? actualRec : item.Quantity;
                    if (qtyToReverse <= 0) continue;

                    var stock = await _context.WarehouseStocks
                        .FromSqlInterpolated($@"
                            SELECT * FROM warehouse_stock
                            WHERE warehouse_id = {bill.TargetWarehouseId} AND product_id = {item.ProductId}
                            FOR UPDATE")
                        .FirstOrDefaultAsync();

                    if (stock == null || stock.Quantity < qtyToReverse)
                    {
                        await transaction.RollbackAsync();
                        return BadRequest(new { errorCode = "ERR_INSUFFICIENT_STOCK_FOR_VOID" });
                    }

                    var reversedUnitCost = receivedCostByItemId.TryGetValue(item.Id, out var receivedCost)
                        ? receivedCost
                        : item.UnitCost;
                    try
                    {
                        await _costService.ApplyOutboundAtCostAsync(costTenantId.Value, item.ProductId, qtyToReverse, reversedUnitCost);
                    }
                    catch (InventoryCostException ex)
                    {
                        await transaction.RollbackAsync();
                        return StatusCode(ex.StatusCode, ApiResponse<object>.Fail(ex.ErrorCode, ex.Domain, ex.Metadata));
                    }

                    stock.Quantity -= qtyToReverse;
                    stock.LastCountedAt = DateTime.UtcNow;
                    anyReversedMovement = true;

                    _context.StockMovementItems.Add(new StockMovementItem
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        MovementId = reversalMovement.Id,
                        ProductId = item.ProductId,
                        Quantity = qtyToReverse,
                        UnitCost = reversedUnitCost
                    });
                }

                if (anyReversedMovement)
                {
                    _context.StockMovements.Add(reversalMovement);
                }

                foreach (var serial in billSerials)
                {
                    serial.Status = "Returned";
                    serial.UpdatedAt = DateTime.UtcNow;
                }

                if (linkedReceipt != null)
                {
                    linkedReceipt.Status = GoodsReceiptStatuses.Cancelled;
                    linkedReceipt.UpdatedAtUtc = DateTime.UtcNow;
                }
                bill.ReceivingStatus = PurchaseReceivingStatuses.Cancelled;
            }

            // 2. Reduce Supplier Balance by RemainingAmount
            var supplier = bill.Supplier;
            decimal previousSupplierBalance = supplier?.CurrentBalance ?? 0m;
            var remainingToReverse = bill.RemainingAmount > 0m ? bill.RemainingAmount : bill.BalanceDue;

            if (supplier != null && remainingToReverse > 0m)
            {
                supplier.CurrentBalance = Math.Max(0m, Math.Round(supplier.CurrentBalance - remainingToReverse, 4, MidpointRounding.AwayFromZero));
                supplier.UpdatedAt = DateTime.UtcNow;

                _context.SupplierLedgers.Add(new SupplierLedger
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    SupplierId = supplier.Id,
                    TransactionType = "PURCHASE_CANCEL",
                    ReferenceId = bill.Id,
                    ReferenceNumber = bill.BillNumber,
                    Debit = remainingToReverse,
                    Credit = 0.0000m,
                    RunningBalance = supplier.CurrentBalance,
                    Notes = reason ?? bill.BillNumber,
                    CreatedAt = DateTime.UtcNow
                });
            }

            // 3. Refund PaidAmount back to CashAccount with a Treasury REFUND entry
            CashBox? refundedCashBox = null;
            decimal previousCashBoxBalance = 0m;
            if (bill.PaidAmount > 0m)
            {
                Guid? cashBoxGuid = bill.CashAccountId.HasValue && bill.CashAccountId.Value != Guid.Empty
                    ? bill.CashAccountId.Value
                    : (Guid.TryParse(bill.TreasuryAccountId, out var parsed) ? parsed : null);

                if (cashBoxGuid.HasValue)
                {
                    refundedCashBox = await _context.CashBoxes
                        .FirstOrDefaultAsync(cb => cb.Id == cashBoxGuid.Value && (!tenantId.HasValue || cb.TenantId == tenantId.Value));
                }

                if (refundedCashBox != null)
                {
                    previousCashBoxBalance = refundedCashBox.CurrentBalance;
                    refundedCashBox.CurrentBalance = Math.Round(refundedCashBox.CurrentBalance + bill.PaidAmount, 4, MidpointRounding.AwayFromZero);
                    refundedCashBox.UpdatedAt = DateTime.UtcNow;

                    _context.TreasuryTransactions.Add(new TreasuryTransaction
                    {
                        TenantId = tenantId,
                        BranchId = bill.BranchId ?? refundedCashBox.BranchId,
                        CashBoxId = refundedCashBox.Id,
                        PurchaseBillId = bill.Id,
                        SupplierId = bill.SupplierId,
                        TransactionType = "REFUND",
                        Amount = bill.PaidAmount,
                        BalanceAfter = refundedCashBox.CurrentBalance,
                        ReferenceNumber = bill.BillNumber,
                        Notes = reason ?? $"{bill.BillNumber} - {supplier?.CompanyName}",
                        CreatedBy = actorName,
                        CreatedAt = DateTimeOffset.UtcNow
                    });
                }
            }

            bill.BillStatus = "CANCELLED";
            bill.CancelledAt = DateTimeOffset.UtcNow;
            bill.CancelledBy = actorName;
            bill.CancelReason = reason;

            _context.AuditLogs.Add(new AuditLog
            {
                TenantId = tenantId,
                UserId = actorName,
                Username = actorName,
                Action = "CANCEL_PURCHASE_BILL",
                EntityName = "purchase_bills",
                EntityId = bill.Id.ToString(),
                OldValues = JsonSerializer.Serialize(new
                {
                    BillStatus = "POSTED",
                    SupplierBalance = previousSupplierBalance,
                    CashBoxBalance = previousCashBoxBalance
                }),
                NewValues = JsonSerializer.Serialize(new
                {
                    BillStatus = "CANCELLED",
                    CancelReason = reason,
                    RefundedPaidAmount = bill.PaidAmount,
                    ReversedSupplierDebt = remainingToReverse,
                    SupplierBalance = supplier?.CurrentBalance,
                    CashBoxBalance = refundedCashBox?.CurrentBalance
                }),
                Timestamp = DateTimeOffset.UtcNow
            });

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            var cancelTenantId = bill.TenantId ?? tenantId;
            if (_realtimePublisher != null && cancelTenantId.HasValue && cancelTenantId.Value != Guid.Empty)
            {
                var billIdStr = bill.Id.ToString();
                await _realtimePublisher.PublishTenantEventAsync(cancelTenantId.Value, RealtimeEventTypes.InventoryUpdated, billIdStr);
                await _realtimePublisher.PublishTenantEventAsync(cancelTenantId.Value, RealtimeEventTypes.InvoiceOrTreasuryUpdated, billIdStr);
            }

            return Ok(new
            {
                success = true,
                billId = bill.Id,
                billNumber = bill.BillNumber,
                billStatus = bill.BillStatus,
                refundedAmount = bill.PaidAmount,
                reversedSupplierBalance = remainingToReverse,
                cashAccountId = refundedCashBox?.Id,
                cashAccountNewBalance = refundedCashBox?.CurrentBalance,
                supplierNewBalance = supplier?.CurrentBalance
            });
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            _logger.LogError(ex, "Failed to cancel purchase bill {BillId}", id);
            return StatusCode(500, new
            {
                success = false,
                errorCode = "ERR_PURCHASE_CANCEL_FAILED"
            });
        }
    }
}
