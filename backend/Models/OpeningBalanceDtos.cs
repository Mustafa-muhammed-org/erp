using System.ComponentModel.DataAnnotations;

namespace ERP.Warehouse.Api.Models;

public class OpeningBalanceLineRequest
{
    public Guid? ProductId { get; set; }

    [MaxLength(100)]
    public string? Sku { get; set; }

    [MaxLength(100)]
    public string? Barcode { get; set; }

    [MaxLength(255)]
    public string? Name { get; set; }

    [MaxLength(100)]
    public string? UnitOfMeasure { get; set; }

    [MaxLength(120)]
    public string? CategoryName { get; set; }

    public int Quantity { get; set; }
    public decimal CostPrice { get; set; }
    public decimal SellingPrice { get; set; }

    public Guid? ShelfId { get; set; }

    [MaxLength(80)]
    public string? ShelfCode { get; set; }

    public int? MinStockLevel { get; set; }

    public bool? HasExpiryDate { get; set; }

    [MaxLength(100)]
    public string? BatchNumber { get; set; }

    public DateOnly? ProductionDate { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    public bool AllowExpiredQuarantineOverride { get; set; } = false;
    public List<BatchSplitInputDto>? BatchSplits { get; set; }
}

public class CreateOpeningBalanceBatchRequest
{
    public Guid WarehouseId { get; set; }
    public DateTime? EffectiveDate { get; set; }

    [MaxLength(1000)]
    public string? Notes { get; set; }

    [MaxLength(30)]
    public string? SourceMode { get; set; }

    public List<OpeningBalanceLineRequest> Items { get; set; } = new();
}

public record OpeningBalanceDetectedColumnDto(
    int ColumnIndex,
    string HeaderName,
    string? MappedField,
    bool AutoMatched
);

public record OpeningBalancePreviewRowDto(
    int RowNumber,
    Guid? ExistingProductId,
    string Sku,
    string? Barcode,
    string Name,
    string UnitOfMeasure,
    string CategoryName,
    bool IsNewProduct,
    int ExistingQuantity,
    decimal PreviousUnitCost,
    int Quantity,
    decimal UnitCost,
    decimal ResultingWeightedCost,
    decimal SellingPrice,
    decimal LineTotal,
    Guid? ShelfId,
    string? ShelfCode,
    bool IsValid,
    IReadOnlyList<string> Errors
);

public record OpeningBalanceImportResultDto(
    bool DryRun,
    Guid WarehouseId,
    string WarehouseName,
    int TotalRows,
    int ValidRows,
    int InvalidRows,
    int TotalUnitsCount,
    decimal TotalValuation,
    IReadOnlyList<OpeningBalanceDetectedColumnDto> DetectedColumns,
    IReadOnlyList<OpeningBalancePreviewRowDto> Rows,
    OpeningBalanceBatchDto? Batch
);

public record OpeningBalanceBatchItemDto(
    Guid Id,
    Guid ProductId,
    string Sku,
    string? Barcode,
    string ProductName,
    string UnitOfMeasure,
    bool IsNewProduct,
    int Quantity,
    int PreviousQuantity,
    decimal PreviousUnitCost,
    decimal UnitCost,
    decimal ResultingWeightedCost,
    decimal SellingPrice,
    decimal LineTotal,
    Guid? ShelfId,
    string? ShelfCode,
    Guid? InventoryBatchId = null,
    string? BatchNumber = null,
    DateOnly? ProductionDate = null,
    DateOnly? ExpiryDate = null
);

public record OpeningBalanceBatchDto(
    Guid Id,
    string ReferenceNumber,
    Guid WarehouseId,
    string WarehouseName,
    DateTime EffectiveDate,
    string Status,
    string SourceMode,
    int TotalItemsCount,
    int TotalUnitsCount,
    decimal TotalValuation,
    string EquityAccountCode,
    string? Notes,
    Guid? CreatedByUserId,
    string CreatedByName,
    DateTime CreatedAtUtc,
    IReadOnlyList<OpeningBalanceBatchItemDto> Items
);

public record OpeningBalanceSummaryDto(
    int TotalBatches,
    int TotalUnits,
    decimal TotalEquityValuation,
    IReadOnlyList<OpeningBalanceBatchDto> Batches
);
