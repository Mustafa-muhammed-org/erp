using System.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;

namespace ERP.Warehouse.Api.Services;

public sealed class OpeningBalanceDomainException : Exception
{
    public string ErrorCode { get; }
    public int HttpStatusCode { get; }
    public object? Details { get; }

    public OpeningBalanceDomainException(string errorCode, int httpStatusCode = 400, object? details = null)
        : base(errorCode)
    {
        ErrorCode = errorCode;
        HttpStatusCode = httpStatusCode;
        Details = details;
    }
}

public interface IOpeningBalanceService
{
    Task<OpeningBalanceSummaryDto> GetBatchesAsync(Guid tenantId, Guid? warehouseId, int page, int pageSize, CancellationToken ct = default);
    Task<OpeningBalanceBatchDto?> GetBatchByIdAsync(Guid tenantId, Guid batchId, CancellationToken ct = default);
    Task<OpeningBalanceBatchDto> CreateManualBatchAsync(
        Guid tenantId,
        Guid? actorUserId,
        string actorName,
        CreateOpeningBalanceBatchRequest request,
        CancellationToken ct = default);
    Task<OpeningBalanceImportResultDto> ImportExcelAsync(
        Guid tenantId,
        Guid? actorUserId,
        string actorName,
        Guid warehouseId,
        IFormFile? file,
        bool dryRun,
        DateTime? effectiveDate,
        string? notes,
        IReadOnlyDictionary<int, string>? columnOverrides = null,
        CancellationToken ct = default);
    byte[] GenerateTemplateXlsx();
    byte[] GenerateTemplateCsv();
}

public sealed class OpeningBalanceService : IOpeningBalanceService
{
    private static readonly string[] TemplateHeaders =
    {
        "SKU",
        "Barcode",
        "Name",
        "Unit",
        "Category",
        "Quantity",
        "CostPrice",
        "SellingPrice",
        "ShelfCode",
        "MinStockLevel"
    };

    private static readonly IReadOnlySet<string> CanonicalFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "name",
        "quantity",
        "costprice",
        "sellingprice",
        "barcode",
        "sku",
        "category",
        "unit",
        "shelfcode",
        "minstocklevel"
    };

    private static readonly IReadOnlyDictionary<string, string> HeaderAliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        // Product Name
        ["name"] = "name",
        ["product"] = "name",
        ["productname"] = "name",
        ["item"] = "name",
        ["itemname"] = "name",
        ["title"] = "name",
        ["اسمالصنف"] = "name",
        ["اسميمادة"] = "name",
        ["اسميماده"] = "name",
        ["اسمالمادة"] = "name",
        ["اسمالماده"] = "name",
        ["الاسم"] = "name",
        ["الصنف"] = "name",
        ["المادة"] = "name",
        ["الماده"] = "name",
        ["البيان"] = "name",

        // Quantity
        ["quantity"] = "quantity",
        ["qty"] = "quantity",
        ["stock"] = "quantity",
        ["count"] = "quantity",
        ["openingstock"] = "quantity",
        ["openingquantity"] = "quantity",
        ["الكمية"] = "quantity",
        ["الكميه"] = "quantity",
        ["العدد"] = "quantity",
        ["الرصيد"] = "quantity",
        ["الموجود"] = "quantity",
        ["الكميةالافتتاحية"] = "quantity",
        ["الكميهالافتتاحيه"] = "quantity",

        // Cost Price
        ["cost"] = "costprice",
        ["costprice"] = "costprice",
        ["purchaseprice"] = "costprice",
        ["unitcost"] = "costprice",
        ["سعرالتكلفة"] = "costprice",
        ["سعرالتكلفه"] = "costprice",
        ["التكلفة"] = "costprice",
        ["التكلفه"] = "costprice",
        ["الكلفة"] = "costprice",
        ["الكلفه"] = "costprice",
        ["سعرالشراء"] = "costprice",
        ["شراء"] = "costprice",
        ["سعرالجملة"] = "costprice",
        ["سعرالجمله"] = "costprice",

        // Selling Price
        ["price"] = "sellingprice",
        ["sellingprice"] = "sellingprice",
        ["saleprice"] = "sellingprice",
        ["retailprice"] = "sellingprice",
        ["سعرالبيع"] = "sellingprice",
        ["السعر"] = "sellingprice",
        ["سعرالمفرد"] = "sellingprice",
        ["بيع"] = "sellingprice",

        // Barcode
        ["barcode"] = "barcode",
        ["الباركود"] = "barcode",
        ["باركود"] = "barcode",

        // SKU / Item Code
        ["sku"] = "sku",
        ["code"] = "sku",
        ["itemcode"] = "sku",
        ["الرمز"] = "sku",
        ["الكود"] = "sku",
        ["رمزالصف"] = "sku",
        ["رمزالصنف"] = "sku",
        ["كود"] = "sku",

        // Category
        ["category"] = "category",
        ["group"] = "category",
        ["department"] = "category",
        ["التصنيف"] = "category",
        ["الفئة"] = "category",
        ["الفئه"] = "category",
        ["القسم"] = "category",
        ["المجموعة"] = "category",
        ["المجموعه"] = "category",

        // Unit
        ["unit"] = "unit",
        ["uom"] = "unit",
        ["unitofmeasure"] = "unit",
        ["الوحدة"] = "unit",
        ["الوحده"] = "unit",
        ["وحدةالقياس"] = "unit",
        ["وحدهالقياس"] = "unit",

        // Shelf / Bin Location
        ["shelf"] = "shelfcode",
        ["shelfcode"] = "shelfcode",
        ["location"] = "shelfcode",
        ["bin"] = "shelfcode",
        ["الرف"] = "shelfcode",
        ["رمزالرف"] = "shelfcode",
        ["رمزوالرف"] = "shelfcode",
        ["الموقع"] = "shelfcode",
        ["موقعالرف"] = "shelfcode",

        // Min Stock Level
        ["minstocklevel"] = "minstocklevel",
        ["minstock"] = "minstocklevel",
        ["الحدالادنى"] = "minstocklevel",
        ["الحدالأدنى"] = "minstocklevel"
    };

    private readonly AppDbContext _context;
    private readonly ITenantSequenceGenerator _sequenceGenerator;
    private readonly IBranchContextService _branchContext;
    private readonly IAuditLogService _auditLogService;
    private readonly IRealtimeEventPublisher? _realtimePublisher;
    private readonly IInventoryBatchService _batchService;
    private readonly ILogger<OpeningBalanceService> _logger;

    public OpeningBalanceService(
        AppDbContext context,
        ITenantSequenceGenerator sequenceGenerator,
        IBranchContextService branchContext,
        IAuditLogService auditLogService,
        IInventoryBatchService batchService,
        ILogger<OpeningBalanceService> logger,
        IRealtimeEventPublisher? realtimePublisher = null)
    {
        _context = context;
        _sequenceGenerator = sequenceGenerator;
        _branchContext = branchContext;
        _auditLogService = auditLogService;
        _batchService = batchService;
        _logger = logger;
        _realtimePublisher = realtimePublisher;
    }

    public static decimal CalculateWeightedAverageCost(
        int existingQty,
        decimal existingUnitCost,
        int addedQty,
        decimal addedUnitCost)
    {
        var roundedAdded = Math.Round(Math.Max(0m, addedUnitCost), 4, MidpointRounding.AwayFromZero);
        if (addedQty <= 0)
        {
            return Math.Round(Math.Max(0m, existingUnitCost), 4, MidpointRounding.AwayFromZero);
        }

        if (existingQty <= 0)
        {
            return roundedAdded;
        }

        var safeExistingCost = Math.Max(0m, existingUnitCost);
        var totalCost = (existingQty * safeExistingCost) + (addedQty * roundedAdded);
        var totalQty = existingQty + addedQty;
        return Math.Round(totalCost / totalQty, 4, MidpointRounding.AwayFromZero);
    }

    public byte[] GenerateTemplateXlsx() =>
        SpreadsheetXmlHelper.GenerateXlsxTemplate(
            "OpeningBalances",
            TemplateHeaders,
            new[] { 18, 18, 28, 16, 18, 14, 16, 16, 16, 14 });

    public byte[] GenerateTemplateCsv() =>
        SpreadsheetXmlHelper.GenerateCsvTemplate(TemplateHeaders);

    public async Task<OpeningBalanceSummaryDto> GetBatchesAsync(
        Guid tenantId,
        Guid? warehouseId,
        int page,
        int pageSize,
        CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = _context.OpeningBalanceBatches
            .AsNoTracking()
            .Include(b => b.Warehouse)
            .Include(b => b.Items)
                .ThenInclude(i => i.Product)
            .Where(b => b.TenantId == tenantId);

        if (warehouseId.HasValue && warehouseId.Value != Guid.Empty)
        {
            query = query.Where(b => b.WarehouseId == warehouseId.Value);
        }

        var totalBatches = await query.CountAsync(ct);
        var totalUnits = await query.SumAsync(b => (int?)b.TotalUnitsCount, ct) ?? 0;
        var totalEquityValuation = await query.SumAsync(b => (decimal?)b.TotalValuation, ct) ?? 0m;

        var batches = await query
            .OrderByDescending(b => b.EffectiveDate)
            .ThenByDescending(b => b.CreatedAtUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return new OpeningBalanceSummaryDto(
            totalBatches,
            totalUnits,
            Math.Round(totalEquityValuation, 4, MidpointRounding.AwayFromZero),
            batches.Select(MapBatchDto).ToList());
    }

    public async Task<OpeningBalanceBatchDto?> GetBatchByIdAsync(
        Guid tenantId,
        Guid batchId,
        CancellationToken ct = default)
    {
        var batch = await _context.OpeningBalanceBatches
            .AsNoTracking()
            .Include(b => b.Warehouse)
            .Include(b => b.Items)
                .ThenInclude(i => i.Product)
            .FirstOrDefaultAsync(b => b.TenantId == tenantId && b.Id == batchId, ct);

        return batch == null ? null : MapBatchDto(batch);
    }

    public static (Dictionary<string, int> FieldMap, IReadOnlyList<OpeningBalanceDetectedColumnDto> DetectedColumns) DetectSpreadsheetColumns(
        string[] headerRow,
        IReadOnlyDictionary<int, string>? columnOverrides = null)
    {
        var fieldMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var detected = new List<OpeningBalanceDetectedColumnDto>();

        for (int i = 0; i < headerRow.Length; i++)
        {
            var rawHeader = (headerRow[i] ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(rawHeader))
            {
                rawHeader = $"Column {i + 1}";
            }

            string? mappedField = null;
            bool autoMatched = false;

            if (columnOverrides != null && columnOverrides.TryGetValue(i, out var overrideVal))
            {
                var trimmed = (overrideVal ?? string.Empty).Trim().ToLowerInvariant();
                if (trimmed != "ignore" && CanonicalFields.Contains(trimmed))
                {
                    mappedField = trimmed;
                }
            }
            else
            {
                var clean = NormalizeArabicHeaderKey(rawHeader);
                if (!string.IsNullOrEmpty(clean) && HeaderAliases.TryGetValue(clean, out var aliasField))
                {
                    mappedField = aliasField;
                    autoMatched = true;
                }
            }

            if (!string.IsNullOrEmpty(mappedField) && !fieldMap.ContainsKey(mappedField))
            {
                fieldMap[mappedField] = i;
            }
            else if (!string.IsNullOrEmpty(mappedField) && fieldMap.ContainsKey(mappedField))
            {
                mappedField = null;
                autoMatched = false;
            }

            detected.Add(new OpeningBalanceDetectedColumnDto(
                ColumnIndex: i,
                HeaderName: rawHeader,
                MappedField: mappedField,
                AutoMatched: autoMatched));
        }

        return (fieldMap, detected);
    }

    private static string NormalizeArabicHeaderKey(string raw)
    {
        var clean = SpreadsheetXmlHelper.NormalizeHeaderKey(raw)
            .Replace("ـ", "")
            .Replace("أ", "ا")
            .Replace("إ", "ا")
            .Replace("آ", "ا");
        return clean;
    }

    public async Task<OpeningBalanceBatchDto> CreateManualBatchAsync(
        Guid tenantId,
        Guid? actorUserId,
        string actorName,
        CreateOpeningBalanceBatchRequest request,
        CancellationToken ct = default)
    {
        if (request == null || request.WarehouseId == Guid.Empty)
        {
            throw new OpeningBalanceDomainException("ERR_WAREHOUSE_REQUIRED", 400);
        }

        if (request.Items == null || request.Items.Count == 0)
        {
            throw new OpeningBalanceDomainException("ERR_OPENING_BALANCE_EMPTY", 400);
        }

        var sourceMode = string.Equals(request.SourceMode, OpeningBalanceSourceModes.ExcelImport, StringComparison.OrdinalIgnoreCase)
            ? OpeningBalanceSourceModes.ExcelImport
            : OpeningBalanceSourceModes.Manual;

        return await ExecuteCommitAsync(
            tenantId,
            actorUserId,
            actorName,
            request.WarehouseId,
            request.EffectiveDate,
            request.Notes,
            sourceMode,
            request.Items,
            ct);
    }

    public async Task<OpeningBalanceImportResultDto> ImportExcelAsync(
        Guid tenantId,
        Guid? actorUserId,
        string actorName,
        Guid warehouseId,
        IFormFile? file,
        bool dryRun,
        DateTime? effectiveDate,
        string? notes,
        IReadOnlyDictionary<int, string>? columnOverrides = null,
        CancellationToken ct = default)
    {
        if (warehouseId == Guid.Empty)
        {
            throw new OpeningBalanceDomainException("ERR_WAREHOUSE_REQUIRED", 400);
        }

        if (file == null || file.Length == 0)
        {
            throw new OpeningBalanceDomainException("ERR_IMPORT_EMPTY_FILE", 400);
        }

        var ext = Path.GetExtension(file.FileName ?? string.Empty).ToLowerInvariant();
        if (ext != ".csv" && ext != ".xlsx")
        {
            throw new OpeningBalanceDomainException("ERR_IMPORT_INVALID_FORMAT", 400);
        }

        var warehouse = await ValidateWarehouseScopeAsync(tenantId, warehouseId, ct);

        List<string[]> rawRows;
        try
        {
            await using var stream = file.OpenReadStream();
            rawRows = ext == ".csv"
                ? await SpreadsheetXmlHelper.ParseCsvRowsAsync(stream, ct)
                : SpreadsheetXmlHelper.ParseXlsxRows(stream);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to parse opening balance spreadsheet {FileName}", file.FileName);
            throw new OpeningBalanceDomainException("ERR_IMPORT_INVALID_FORMAT", 400);
        }

        if (rawRows.Count <= 1)
        {
            throw new OpeningBalanceDomainException("ERR_IMPORT_EMPTY_FILE", 400);
        }

        var (headerMap, detectedColumns) = DetectSpreadsheetColumns(rawRows[0], columnOverrides);
        if (!dryRun && (!headerMap.ContainsKey("quantity") || (!headerMap.ContainsKey("name") && !headerMap.ContainsKey("sku") && !headerMap.ContainsKey("barcode"))))
        {
            throw new OpeningBalanceDomainException("ERR_IMPORT_INVALID_FORMAT", 400);
        }

        var existingProducts = await _context.Products
            .AsNoTracking()
            .Where(p => p.TenantId == tenantId)
            .Include(p => p.WarehouseStocks.Where(ws => ws.WarehouseId == warehouseId))
            .ToListAsync(ct);

        var productsBySku = new Dictionary<string, Product>(StringComparer.OrdinalIgnoreCase);
        var productsByBarcode = new Dictionary<string, Product>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in existingProducts)
        {
            if (!string.IsNullOrWhiteSpace(p.Sku) && !productsBySku.ContainsKey(p.Sku.Trim()))
            {
                productsBySku[p.Sku.Trim()] = p;
            }
            if (!string.IsNullOrWhiteSpace(p.Barcode) && !productsByBarcode.ContainsKey(p.Barcode.Trim()))
            {
                productsByBarcode[p.Barcode.Trim()] = p;
            }
        }

        var shelves = await _context.WarehouseShelves
            .AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.WarehouseId == warehouseId && s.IsActive)
            .ToListAsync(ct);

        var seenProductIds = new HashSet<Guid>();
        var seenSkus = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenBarcodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var previewRows = new List<OpeningBalancePreviewRowDto>();
        var commitLines = new List<OpeningBalanceLineRequest>();

        for (int rowIndex = 1; rowIndex < rawRows.Count; rowIndex++)
        {
            var row = rawRows[rowIndex];
            if (row.All(string.IsNullOrWhiteSpace)) continue;

            var errors = new List<string>();
            var skuRaw = SpreadsheetXmlHelper.NormalizeWesternDigits(SpreadsheetXmlHelper.GetCell(row, headerMap, "sku")).Trim();
            var barcodeRaw = NullIfEmpty(SpreadsheetXmlHelper.NormalizeWesternDigits(SpreadsheetXmlHelper.GetCell(row, headerMap, "barcode")));
            var nameRaw = SpreadsheetXmlHelper.GetCell(row, headerMap, "name").Trim();
            var unitRaw = NullIfEmpty(SpreadsheetXmlHelper.GetCell(row, headerMap, "unit")) ?? "قطعة";
            var categoryRaw = NullIfEmpty(SpreadsheetXmlHelper.GetCell(row, headerMap, "category")) ?? "عام";
            var qtyRaw = SpreadsheetXmlHelper.GetCell(row, headerMap, "quantity");
            var costRaw = SpreadsheetXmlHelper.GetCell(row, headerMap, "costprice");
            var saleRaw = SpreadsheetXmlHelper.GetCell(row, headerMap, "sellingprice");
            var shelfCodeRaw = NullIfEmpty(SpreadsheetXmlHelper.NormalizeWesternDigits(SpreadsheetXmlHelper.GetCell(row, headerMap, "shelfcode")));
            var minStockRaw = SpreadsheetXmlHelper.GetCell(row, headerMap, "minstocklevel");

            Product? matchedProduct = null;
            if (!string.IsNullOrWhiteSpace(skuRaw) && productsBySku.TryGetValue(skuRaw, out var bySku))
            {
                matchedProduct = bySku;
            }
            else if (!string.IsNullOrWhiteSpace(barcodeRaw) && productsByBarcode.TryGetValue(barcodeRaw, out var byBarcode))
            {
                matchedProduct = byBarcode;
            }

            if (!string.IsNullOrWhiteSpace(skuRaw) && !seenSkus.Add(skuRaw))
            {
                errors.Add("ERR_OPENING_BALANCE_DUPLICATE_SKU");
            }
            if (!string.IsNullOrWhiteSpace(barcodeRaw) && !seenBarcodes.Add(barcodeRaw))
            {
                errors.Add("ERR_OPENING_BALANCE_DUPLICATE_BARCODE");
            }
            if (matchedProduct != null && !seenProductIds.Add(matchedProduct.Id))
            {
                errors.Add("ERR_OPENING_BALANCE_DUPLICATE_SKU");
            }

            bool isNewProduct = matchedProduct == null;
            if (isNewProduct && string.IsNullOrWhiteSpace(nameRaw))
            {
                errors.Add("ERR_OPENING_BALANCE_NAME_REQUIRED");
            }

            if (!SpreadsheetXmlHelper.TryParsePositiveInt(qtyRaw, out var qty))
            {
                errors.Add("ERR_INVALID_OPENING_QUANTITY");
            }

            if (!SpreadsheetXmlHelper.TryParseDecimal(costRaw, matchedProduct?.CostPrice ?? 0m, out var unitCost) || unitCost < 0m)
            {
                errors.Add("ERR_INVALID_COST_PRICE");
                unitCost = 0m;
            }

            var defaultSale = matchedProduct?.SellingPrice ?? unitCost;
            if (!SpreadsheetXmlHelper.TryParseDecimal(saleRaw, defaultSale, out var sellingPrice) || sellingPrice < 0m)
            {
                errors.Add("ERR_INVALID_SELLING_PRICE");
                sellingPrice = 0m;
            }

            int? minStockLevel = null;
            if (!string.IsNullOrWhiteSpace(minStockRaw))
            {
                if (int.TryParse(SpreadsheetXmlHelper.NormalizeWesternDigits(minStockRaw).Trim(), out var parsedMin) && parsedMin >= 0)
                {
                    minStockLevel = parsedMin;
                }
                else
                {
                    errors.Add("ERR_INVALID_MIN_STOCK");
                }
            }

            Guid? resolvedShelfId = null;
            string? resolvedShelfCode = null;
            if (!string.IsNullOrWhiteSpace(shelfCodeRaw))
            {
                var matchedShelf = shelves.FirstOrDefault(s =>
                    string.Equals(s.Code, shelfCodeRaw, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(s.Name, shelfCodeRaw, StringComparison.OrdinalIgnoreCase));

                if (matchedShelf == null)
                {
                    errors.Add("ERR_SHELF_NOT_FOUND");
                }
                else
                {
                    resolvedShelfId = matchedShelf.Id;
                    resolvedShelfCode = matchedShelf.Code ?? matchedShelf.Name;
                }
            }

            var existingQty = matchedProduct?.WarehouseStocks.FirstOrDefault()?.Quantity ?? 0;
            var prevCost = matchedProduct?.CostPrice ?? 0m;
            var resultingWeighted = CalculateWeightedAverageCost(existingQty, prevCost, qty, unitCost);
            var roundedCost = Math.Round(unitCost, 4, MidpointRounding.AwayFromZero);
            var roundedSale = Math.Round(sellingPrice, 4, MidpointRounding.AwayFromZero);
            var lineTotal = qty > 0
                ? Math.Round(qty * roundedCost, 4, MidpointRounding.AwayFromZero)
                : 0m;

            var displaySku = !string.IsNullOrWhiteSpace(skuRaw)
                ? skuRaw
                : matchedProduct?.Sku ?? "(AUTO)";
            var displayName = !string.IsNullOrWhiteSpace(nameRaw)
                ? nameRaw
                : matchedProduct?.Name ?? string.Empty;

            bool isValid = errors.Count == 0;
            previewRows.Add(new OpeningBalancePreviewRowDto(
                RowNumber: rowIndex + 1,
                ExistingProductId: matchedProduct?.Id,
                Sku: displaySku,
                Barcode: barcodeRaw ?? matchedProduct?.Barcode,
                Name: displayName,
                UnitOfMeasure: unitRaw,
                CategoryName: categoryRaw,
                IsNewProduct: isNewProduct,
                ExistingQuantity: existingQty,
                PreviousUnitCost: prevCost,
                Quantity: qty,
                UnitCost: roundedCost,
                ResultingWeightedCost: resultingWeighted,
                SellingPrice: roundedSale,
                LineTotal: lineTotal,
                ShelfId: resolvedShelfId,
                ShelfCode: resolvedShelfCode ?? shelfCodeRaw,
                IsValid: isValid,
                Errors: errors));

            if (isValid)
            {
                commitLines.Add(new OpeningBalanceLineRequest
                {
                    ProductId = matchedProduct?.Id,
                    Sku = matchedProduct != null ? matchedProduct.Sku : NullIfEmpty(skuRaw),
                    Barcode = barcodeRaw,
                    Name = displayName,
                    UnitOfMeasure = unitRaw,
                    CategoryName = NullIfEmpty(categoryRaw),
                    Quantity = qty,
                    CostPrice = roundedCost,
                    SellingPrice = roundedSale,
                    ShelfId = resolvedShelfId,
                    ShelfCode = resolvedShelfCode,
                    MinStockLevel = minStockLevel
                });
            }
        }

        if (previewRows.Count == 0)
        {
            throw new OpeningBalanceDomainException("ERR_IMPORT_EMPTY_FILE", 400);
        }

        int invalidCount = previewRows.Count(r => !r.IsValid);
        int validCount = previewRows.Count(r => r.IsValid);
        int totalUnits = previewRows.Where(r => r.IsValid).Sum(r => r.Quantity);
        decimal totalValuation = Math.Round(previewRows.Where(r => r.IsValid).Sum(r => r.LineTotal), 4, MidpointRounding.AwayFromZero);

        if (dryRun)
        {
            return new OpeningBalanceImportResultDto(
                DryRun: true,
                WarehouseId: warehouse.Id,
                WarehouseName: warehouse.Name,
                TotalRows: previewRows.Count,
                ValidRows: validCount,
                InvalidRows: invalidCount,
                TotalUnitsCount: totalUnits,
                TotalValuation: totalValuation,
                DetectedColumns: detectedColumns,
                Rows: previewRows,
                Batch: null);
        }

        if (invalidCount > 0)
        {
            throw new OpeningBalanceDomainException("ERR_OPENING_BALANCE_VALIDATION_FAILED", 400, new
            {
                invalidRows = invalidCount,
                rows = previewRows.Where(r => !r.IsValid).ToList()
            });
        }

        var committedBatch = await ExecuteCommitAsync(
            tenantId,
            actorUserId,
            actorName,
            warehouse.Id,
            effectiveDate,
            notes,
            OpeningBalanceSourceModes.ExcelImport,
            commitLines,
            ct);

        return new OpeningBalanceImportResultDto(
            DryRun: false,
            WarehouseId: warehouse.Id,
            WarehouseName: warehouse.Name,
            TotalRows: previewRows.Count,
            ValidRows: validCount,
            InvalidRows: 0,
            TotalUnitsCount: committedBatch.TotalUnitsCount,
            TotalValuation: committedBatch.TotalValuation,
            DetectedColumns: detectedColumns,
            Rows: previewRows,
            Batch: committedBatch);
    }

    private async Task<Models.Warehouse> ValidateWarehouseScopeAsync(Guid tenantId, Guid warehouseId, CancellationToken ct)
    {
        var warehouse = await _context.Warehouses
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.TenantId == tenantId && w.Id == warehouseId && w.IsActive, ct);

        if (warehouse == null)
        {
            throw new OpeningBalanceDomainException("ERR_WAREHOUSE_NOT_FOUND", 404);
        }

        var branchCtx = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: false);
        if (branchCtx.Success && !branchCtx.AllBranchesAllowed && branchCtx.EffectiveBranchId.HasValue)
        {
            var accessible = await _branchContext.ResolveAccessibleWarehousesAsync(tenantId, branchCtx.EffectiveBranchId.Value, ct);
            if (!accessible.AccessibleWarehouseIds.Contains(warehouseId))
            {
                throw new OpeningBalanceDomainException("ERR_WAREHOUSE_NOT_LINKED_TO_BRANCH", 403);
            }
        }

        return warehouse;
    }

    private async Task<OpeningBalanceBatchDto> ExecuteCommitAsync(
        Guid tenantId,
        Guid? actorUserId,
        string actorName,
        Guid warehouseId,
        DateTime? effectiveDateInput,
        string? notes,
        string sourceMode,
        IReadOnlyList<OpeningBalanceLineRequest> lines,
        CancellationToken ct)
    {
        var warehouse = await ValidateWarehouseScopeAsync(tenantId, warehouseId, ct);
        var nowUtc = DateTime.UtcNow;
        var effectiveUtc = effectiveDateInput.HasValue
            ? DateTime.SpecifyKind(effectiveDateInput.Value.ToUniversalTime(), DateTimeKind.Utc)
            : nowUtc;

        await using var tx = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            var referenceNumber = await _sequenceGenerator.NextCodeAsync(tenantId, SequenceEntityType.OpeningBalance, ct);

            var tenantShelves = await _context.WarehouseShelves
                .Where(s => s.TenantId == tenantId && s.WarehouseId == warehouseId && s.IsActive)
                .ToListAsync(ct);

            var existingCategories = await _context.Categories
                .Where(c => c.TenantId == tenantId)
                .ToListAsync(ct);

            var allTenantProducts = await _context.Products
                .Where(p => p.TenantId == tenantId)
                .ToListAsync(ct);

            var productsById = allTenantProducts.ToDictionary(p => p.Id);
            var productsBySku = allTenantProducts
                .Where(p => !string.IsNullOrWhiteSpace(p.Sku))
                .GroupBy(p => p.Sku.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var productsByBarcode = allTenantProducts
                .Where(p => !string.IsNullOrWhiteSpace(p.Barcode))
                .GroupBy(p => p.Barcode!.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var resolvedLines = new List<(
                OpeningBalanceLineRequest Request,
                Product Product,
                bool IsNewProduct,
                WarehouseShelf? Shelf
            )>();

            var seenProductIds = new HashSet<Guid>();
            var seenNewSkus = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenNewBarcodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            int pendingAutoSkuCount = 0;
            foreach (var rawLine in lines)
            {
                if (rawLine.Quantity <= 0)
                {
                    throw new OpeningBalanceDomainException("ERR_INVALID_OPENING_QUANTITY", 400);
                }

                if (rawLine.CostPrice < 0m)
                {
                    throw new OpeningBalanceDomainException("ERR_INVALID_COST_PRICE", 400);
                }

                if (rawLine.SellingPrice < 0m)
                {
                    throw new OpeningBalanceDomainException("ERR_INVALID_SELLING_PRICE", 400);
                }

                Product? existing = null;
                if (rawLine.ProductId.HasValue && rawLine.ProductId.Value != Guid.Empty)
                {
                    if (!productsById.TryGetValue(rawLine.ProductId.Value, out existing))
                    {
                        throw new OpeningBalanceDomainException("ERR_PRODUCT_NOT_FOUND", 404);
                    }
                }
                else
                {
                    var normalizedSku = NullIfEmpty(SpreadsheetXmlHelper.NormalizeWesternDigits(rawLine.Sku));
                    var normalizedBarcode = NullIfEmpty(SpreadsheetXmlHelper.NormalizeWesternDigits(rawLine.Barcode));

                    if (!string.IsNullOrWhiteSpace(normalizedSku) && productsBySku.TryGetValue(normalizedSku, out var bySku))
                    {
                        existing = bySku;
                    }
                    else if (!string.IsNullOrWhiteSpace(normalizedBarcode) && productsByBarcode.TryGetValue(normalizedBarcode, out var byBarcode))
                    {
                        existing = byBarcode;
                    }
                }

                if (existing != null && !seenProductIds.Add(existing.Id))
                {
                    throw new OpeningBalanceDomainException("ERR_OPENING_BALANCE_DUPLICATE_SKU", 400);
                }

                if (existing == null)
                {
                    if (string.IsNullOrWhiteSpace(rawLine.Name))
                    {
                        throw new OpeningBalanceDomainException("ERR_OPENING_BALANCE_NAME_REQUIRED", 400);
                    }

                    var skuCandidate = NullIfEmpty(SpreadsheetXmlHelper.NormalizeWesternDigits(rawLine.Sku));
                    if (skuCandidate != null && !seenNewSkus.Add(skuCandidate))
                    {
                        throw new OpeningBalanceDomainException("ERR_OPENING_BALANCE_DUPLICATE_SKU", 400);
                    }
                    if (skuCandidate == null)
                    {
                        pendingAutoSkuCount++;
                    }

                    var barcodeCandidate = NullIfEmpty(SpreadsheetXmlHelper.NormalizeWesternDigits(rawLine.Barcode));
                    if (barcodeCandidate != null && !seenNewBarcodes.Add(barcodeCandidate))
                    {
                        throw new OpeningBalanceDomainException("ERR_OPENING_BALANCE_DUPLICATE_BARCODE", 400);
                    }
                }
            }

            var autoSkus = pendingAutoSkuCount > 0
                ? new Queue<string>(await _sequenceGenerator.NextCodesAsync(tenantId, SequenceEntityType.Product, pendingAutoSkuCount, ct))
                : new Queue<string>();

            foreach (var rawLine in lines)
            {
                WarehouseShelf? resolvedShelf = null;
                if (rawLine.ShelfId.HasValue && rawLine.ShelfId.Value != Guid.Empty)
                {
                    resolvedShelf = tenantShelves.FirstOrDefault(s => s.Id == rawLine.ShelfId.Value)
                        ?? throw new OpeningBalanceDomainException("ERR_SHELF_NOT_FOUND", 400);
                }
                else if (!string.IsNullOrWhiteSpace(rawLine.ShelfCode))
                {
                    var codeKey = SpreadsheetXmlHelper.NormalizeWesternDigits(rawLine.ShelfCode).Trim();
                    resolvedShelf = tenantShelves.FirstOrDefault(s =>
                        string.Equals(s.Code, codeKey, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(s.Name, codeKey, StringComparison.OrdinalIgnoreCase))
                        ?? throw new OpeningBalanceDomainException("ERR_SHELF_NOT_FOUND", 400);
                }

                Product product;
                bool isNewProduct;
                var skuClean = NullIfEmpty(SpreadsheetXmlHelper.NormalizeWesternDigits(rawLine.Sku));
                var barcodeClean = NullIfEmpty(SpreadsheetXmlHelper.NormalizeWesternDigits(rawLine.Barcode));

                if (rawLine.ProductId.HasValue && rawLine.ProductId.Value != Guid.Empty)
                {
                    product = productsById[rawLine.ProductId.Value];
                    isNewProduct = false;
                }
                else if (skuClean != null && productsBySku.TryGetValue(skuClean, out var bySku))
                {
                    product = bySku;
                    isNewProduct = false;
                }
                else if (barcodeClean != null && productsByBarcode.TryGetValue(barcodeClean, out var byBarcode))
                {
                    product = byBarcode;
                    isNewProduct = false;
                }
                else
                {
                    isNewProduct = true;
                    var catName = string.IsNullOrWhiteSpace(rawLine.CategoryName) ? "عام" : rawLine.CategoryName.Trim();
                    var existingCat = existingCategories.FirstOrDefault(c =>
                        string.Equals(c.Name, catName, StringComparison.OrdinalIgnoreCase));
                    if (existingCat == null)
                    {
                        existingCat = new Category
                        {
                            Id = Guid.NewGuid(),
                            TenantId = tenantId,
                            Name = catName
                        };
                        _context.Categories.Add(existingCat);
                        existingCategories.Add(existingCat);
                    }
                    Guid? categoryId = existingCat.Id;

                    var unitCost = Math.Round(rawLine.CostPrice, 4, MidpointRounding.AwayFromZero);
                    var sellPrice = rawLine.SellingPrice > 0m
                        ? Math.Round(rawLine.SellingPrice, 4, MidpointRounding.AwayFromZero)
                        : unitCost;

                    product = new Product
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        Sku = skuClean ?? autoSkus.Dequeue(),
                        Barcode = barcodeClean,
                        Name = rawLine.Name!.Trim(),
                        CategoryId = categoryId,
                        CostPrice = unitCost,
                        SellingPrice = sellPrice,
                        MinSellingPrice = 0m,
                        UnitOfMeasure = NullIfEmpty(rawLine.UnitOfMeasure) ?? "قطعة",
                        MinStockLevel = Math.Max(0, rawLine.MinStockLevel ?? 10),
                        MaxStockLevel = 500,
                        IsActive = true,
                        CreatedAt = nowUtc,
                        UpdatedAt = nowUtc
                    };

                    _context.Products.Add(product);
                    productsById[product.Id] = product;
                    productsBySku[product.Sku] = product;
                    if (!string.IsNullOrWhiteSpace(product.Barcode))
                    {
                        productsByBarcode[product.Barcode] = product;
                    }
                }

                resolvedLines.Add((rawLine, product, isNewProduct, resolvedShelf));
            }

            var existingProductIds = resolvedLines
                .Where(x => !x.IsNewProduct)
                .Select(x => x.Product.Id)
                .Distinct()
                .ToArray();

            if (existingProductIds.Length > 0 && _context.Database.IsNpgsql())
            {
                var conn = _context.Database.GetDbConnection();
                if (conn.State != ConnectionState.Open)
                {
                    await conn.OpenAsync(ct);
                }

                await using var lockProductsCmd = conn.CreateCommand();
                lockProductsCmd.CommandText = @"
                    SELECT id
                    FROM products
                    WHERE tenant_id = @tenantId AND id = ANY(@productIds)
                    FOR UPDATE";
                lockProductsCmd.Parameters.Add(new NpgsqlParameter("@tenantId", tenantId));
                lockProductsCmd.Parameters.Add(new NpgsqlParameter("@productIds", existingProductIds));
                await using (await lockProductsCmd.ExecuteReaderAsync(ct)) { }

                await using var lockStockCmd = conn.CreateCommand();
                lockStockCmd.CommandText = @"
                    SELECT product_id
                    FROM warehouse_stock
                    WHERE tenant_id = @tenantId
                      AND warehouse_id = @warehouseId
                      AND product_id = ANY(@productIds)
                    FOR UPDATE";
                lockStockCmd.Parameters.Add(new NpgsqlParameter("@tenantId", tenantId));
                lockStockCmd.Parameters.Add(new NpgsqlParameter("@warehouseId", warehouseId));
                lockStockCmd.Parameters.Add(new NpgsqlParameter("@productIds", existingProductIds));
                await using (await lockStockCmd.ExecuteReaderAsync(ct)) { }
            }

            var stockRows = await _context.WarehouseStocks
                .Where(ws => ws.TenantId == tenantId && ws.WarehouseId == warehouseId && existingProductIds.Contains(ws.ProductId))
                .ToDictionaryAsync(ws => ws.ProductId, ct);

            var batch = new OpeningBalanceBatch
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                BranchId = warehouse.OwnerBranchId,
                WarehouseId = warehouse.Id,
                Warehouse = warehouse,
                ReferenceNumber = referenceNumber,
                EffectiveDate = effectiveUtc,
                Notes = NullIfEmpty(notes),
                Status = OpeningBalanceBatchStatuses.Posted,
                SourceMode = sourceMode,
                EquityAccountCode = "OPENING_BALANCE_EQUITY",
                CreatedByUserId = actorUserId,
                CreatedByName = string.IsNullOrWhiteSpace(actorName) ? "System" : actorName,
                CreatedAtUtc = nowUtc,
                UpdatedAtUtc = nowUtc
            };

            var stockMovement = new StockMovement
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                BranchId = warehouse.OwnerBranchId,
                MovementNumber = $"MOV-OB-{effectiveUtc:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                MovementType = "OpeningBalance",
                FromWarehouseId = null,
                ToWarehouseId = warehouse.Id,
                ReferenceNumber = referenceNumber,
                ReferenceType = "OPENING_BALANCE",
                Notes = NullIfEmpty(notes) ?? $"رصيد افتتاحي / بضاعة أول المدة ({referenceNumber})",
                CreatedBy = batch.CreatedByName,
                MovementDate = effectiveUtc
            };

            int totalUnits = 0;
            decimal totalValuation = 0m;

            foreach (var entry in resolvedLines)
            {
                var lineReq = entry.Request;
                var product = entry.Product;
                var shelf = entry.Shelf;

                stockRows.TryGetValue(product.Id, out var existingStock);
                int previousQty = existingStock?.Quantity ?? 0;
                decimal previousUnitCost = entry.IsNewProduct ? 0m : product.CostPrice;
                decimal unitCost = Math.Round(lineReq.CostPrice, 4, MidpointRounding.AwayFromZero);
                decimal resultingWeightedCost = entry.IsNewProduct
                    ? unitCost
                    : CalculateWeightedAverageCost(previousQty, previousUnitCost, lineReq.Quantity, unitCost);

                decimal sellingPrice = lineReq.SellingPrice > 0m
                    ? Math.Round(lineReq.SellingPrice, 4, MidpointRounding.AwayFromZero)
                    : product.SellingPrice;

                if (!entry.IsNewProduct)
                {
                    product.CostPrice = resultingWeightedCost;
                    if (lineReq.SellingPrice > 0m)
                    {
                        product.SellingPrice = sellingPrice;
                    }
                    product.UpdatedAt = nowUtc;
                }

                if (existingStock == null)
                {
                    existingStock = new WarehouseStock
                    {
                        TenantId = tenantId,
                        WarehouseId = warehouse.Id,
                        ProductId = product.Id,
                        Quantity = lineReq.Quantity,
                        ReservedQuantity = 0,
                        ShelfId = shelf?.Id,
                        ShelfLocation = shelf != null ? (shelf.Code ?? shelf.Name) : null,
                        LastCountedAt = effectiveUtc
                    };
                    _context.WarehouseStocks.Add(existingStock);
                    stockRows[product.Id] = existingStock;
                }
                else
                {
                    existingStock.Quantity += lineReq.Quantity;
                    existingStock.LastCountedAt = effectiveUtc;
                    if (shelf != null)
                    {
                        existingStock.ShelfId = shelf.Id;
                        existingStock.ShelfLocation = shelf.Code ?? shelf.Name;
                    }
                }

                var lineTotal = Math.Round(lineReq.Quantity * unitCost, 4, MidpointRounding.AwayFromZero);
                totalUnits += lineReq.Quantity;
                totalValuation = Math.Round(totalValuation + lineTotal, 4, MidpointRounding.AwayFromZero);

                var batchItem = new OpeningBalanceBatchItem
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    BatchId = batch.Id,
                    ProductId = product.Id,
                    Product = product,
                    WarehouseId = warehouse.Id,
                    ShelfId = shelf?.Id,
                    ShelfCode = shelf != null ? (shelf.Code ?? shelf.Name) : null,
                    IsNewProduct = entry.IsNewProduct,
                    Quantity = lineReq.Quantity,
                    PreviousQuantity = previousQty,
                    PreviousUnitCost = previousUnitCost,
                    UnitCost = unitCost,
                    ResultingWeightedCost = resultingWeightedCost,
                    SellingPrice = sellingPrice,
                    LineTotal = lineTotal,
                    BatchNumber = NullIfEmpty(lineReq.BatchNumber),
                    ProductionDate = lineReq.ProductionDate,
                    ExpiryDate = lineReq.ExpiryDate,
                    CreatedAtUtc = nowUtc
                };

                if (product.HasExpiryDate)
                {
                    var splits = lineReq.BatchSplits;
                    if ((splits == null || splits.Count == 0) && lineReq.ExpiryDate.HasValue)
                    {
                        splits = new List<BatchSplitInputDto>
                        {
                            new BatchSplitInputDto
                            {
                                BatchNumber = lineReq.BatchNumber,
                                ProductionDate = lineReq.ProductionDate,
                                ExpiryDate = lineReq.ExpiryDate,
                                Quantity = lineReq.Quantity,
                                AllowExpiredQuarantineOverride = lineReq.AllowExpiredQuarantineOverride
                            }
                        };
                    }

                    try
                    {
                        var receivedBatches = await _batchService.ReceiveBatchesInTransactionAsync(
                            tenantId,
                            warehouse.OwnerBranchId ?? warehouse.BranchId,
                            warehouse.Id,
                            product,
                            lineReq.Quantity,
                            unitCost,
                            splits,
                            "OPENING_BALANCE",
                            batch.Id,
                            null,
                            batch.CreatedByName,
                            true,
                            ct);

                        if (receivedBatches.Count > 0)
                        {
                            var primary = receivedBatches[0].Batch;
                            batchItem.InventoryBatchId = primary.Id;
                            batchItem.BatchNumber = primary.BatchNumber;
                            batchItem.ProductionDate = primary.ProductionDate;
                            batchItem.ExpiryDate = primary.ExpiryDate;
                        }

                        foreach (var (invBatch, batchQty) in receivedBatches)
                        {
                            stockMovement.Items.Add(new StockMovementItem
                            {
                                Id = Guid.NewGuid(),
                                TenantId = tenantId,
                                MovementId = stockMovement.Id,
                                ProductId = product.Id,
                                BatchId = invBatch.Id,
                                Quantity = (int)Math.Round(batchQty, MidpointRounding.AwayFromZero),
                                UnitCost = unitCost
                            });
                        }
                    }
                    catch (BatchOperationException ex)
                    {
                        throw new OpeningBalanceDomainException(ex.ErrorCode, ex.StatusCode, ex.Metadata);
                    }
                }
                else
                {
                    stockMovement.Items.Add(new StockMovementItem
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        MovementId = stockMovement.Id,
                        ProductId = product.Id,
                        Quantity = lineReq.Quantity,
                        UnitCost = unitCost
                    });
                }

                batch.Items.Add(batchItem);

                _context.FifoCostBatches.Add(new FifoCostBatch
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    ProductId = product.Id,
                    WarehouseId = warehouse.Id,
                    PurchaseBillId = null,
                    BatchReference = referenceNumber,
                    BatchDate = effectiveUtc,
                    InitialQuantity = lineReq.Quantity,
                    RemainingQuantity = lineReq.Quantity,
                    UnitCost = unitCost,
                    IsExhausted = false,
                    CreatedAt = nowUtc
                });

                _context.InventoryTransactions.Add(new InventoryTransaction
                {
                    TransactionId = Guid.NewGuid(),
                    TenantId = tenantId,
                    ProductId = product.Id,
                    WarehouseId = warehouse.Id,
                    QuantityChange = lineReq.Quantity,
                    TransactionType = "OPENING_BALANCE",
                    Reason = $"رصيد افتتاحي ({referenceNumber})",
                    ReferenceUserId = batch.CreatedByName,
                    Notes = shelf != null ? (shelf.Code ?? shelf.Name) : null,
                    CreatedAt = effectiveUtc
                });
            }

            batch.TotalItemsCount = batch.Items.Count;
            batch.TotalUnitsCount = totalUnits;
            batch.TotalValuation = totalValuation;

            var equityEntry = new OpeningBalanceEquityEntry
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                BranchId = warehouse.OwnerBranchId,
                WarehouseId = warehouse.Id,
                BatchId = batch.Id,
                ReferenceNumber = referenceNumber,
                AccountCode = "OPENING_BALANCE_EQUITY",
                AccountName = "Opening Balance Equity",
                DebitAmount = 0m,
                CreditAmount = totalValuation,
                EntryDate = effectiveUtc,
                Notes = batch.Notes ?? $"رصيد افتتاحي لبضاعة أول المدة ({warehouse.Name})",
                CreatedByUserId = actorUserId,
                CreatedAtUtc = nowUtc
            };
            batch.EquityEntries.Add(equityEntry);

            _context.OpeningBalanceBatches.Add(batch);
            _context.StockMovements.Add(stockMovement);

            _auditLogService.QueueLog(
                action: "OPENING_BALANCE_POSTED",
                entityName: "opening_balance_batches",
                entityId: referenceNumber,
                oldValues: null,
                newValues: new
                {
                    referenceNumber,
                    warehouseId = warehouse.Id,
                    warehouseName = warehouse.Name,
                    sourceMode,
                    totalItemsCount = batch.TotalItemsCount,
                    totalUnitsCount = batch.TotalUnitsCount,
                    totalValuation = batch.TotalValuation,
                    equityAccountCode = batch.EquityAccountCode,
                    effectiveDate = effectiveUtc
                },
                tenantIdOverride: tenantId,
                usernameOverride: batch.CreatedByName);

            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            if (_realtimePublisher != null)
            {
                await _realtimePublisher.PublishTenantEventAsync(tenantId, RealtimeEventTypes.InventoryUpdated, referenceNumber, ct);
            }

            return MapBatchDto(batch);
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
    }

    private static OpeningBalanceBatchDto MapBatchDto(OpeningBalanceBatch batch)
    {
        return new OpeningBalanceBatchDto(
            Id: batch.Id,
            ReferenceNumber: batch.ReferenceNumber,
            WarehouseId: batch.WarehouseId,
            WarehouseName: batch.Warehouse?.Name ?? string.Empty,
            EffectiveDate: batch.EffectiveDate,
            Status: batch.Status,
            SourceMode: batch.SourceMode,
            TotalItemsCount: batch.TotalItemsCount,
            TotalUnitsCount: batch.TotalUnitsCount,
            TotalValuation: Math.Round(batch.TotalValuation, 4, MidpointRounding.AwayFromZero),
            EquityAccountCode: batch.EquityAccountCode,
            Notes: batch.Notes,
            CreatedByUserId: batch.CreatedByUserId,
            CreatedByName: batch.CreatedByName,
            CreatedAtUtc: batch.CreatedAtUtc,
            Items: batch.Items.Select(i => new OpeningBalanceBatchItemDto(
                Id: i.Id,
                ProductId: i.ProductId,
                Sku: i.Product?.Sku ?? string.Empty,
                Barcode: i.Product?.Barcode,
                ProductName: i.Product?.Name ?? string.Empty,
                UnitOfMeasure: i.Product?.UnitOfMeasure ?? "قطعة (Piece)",
                IsNewProduct: i.IsNewProduct,
                Quantity: i.Quantity,
                PreviousQuantity: i.PreviousQuantity,
                PreviousUnitCost: Math.Round(i.PreviousUnitCost, 4, MidpointRounding.AwayFromZero),
                UnitCost: Math.Round(i.UnitCost, 4, MidpointRounding.AwayFromZero),
                ResultingWeightedCost: Math.Round(i.ResultingWeightedCost, 4, MidpointRounding.AwayFromZero),
                SellingPrice: Math.Round(i.SellingPrice, 4, MidpointRounding.AwayFromZero),
                LineTotal: Math.Round(i.LineTotal, 4, MidpointRounding.AwayFromZero),
                ShelfId: i.ShelfId,
                ShelfCode: i.ShelfCode,
                InventoryBatchId: i.InventoryBatchId,
                BatchNumber: i.BatchNumber,
                ProductionDate: i.ProductionDate,
                ExpiryDate: i.ExpiryDate)).ToList());
    }

    private static string? NullIfEmpty(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrWhiteSpace(trimmed) ? null : trimmed;
    }
}
