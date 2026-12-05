namespace ERP.Warehouse.Api.Models;

public sealed class BatchSplitInputDto
{
    public string? BatchNumber { get; set; }
    public string? Barcode { get; set; }
    public DateOnly? ProductionDate { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    public decimal Quantity { get; set; }
    public bool AllowExpiredQuarantineOverride { get; set; } = false;
    public string? Notes { get; set; }
}

public sealed record InventoryBatchDto(
    Guid Id,
    Guid WarehouseId,
    string WarehouseName,
    Guid? BranchId,
    Guid ProductId,
    string ProductSku,
    string ProductName,
    string? ProductBarcode,
    decimal ProductSellingPrice,
    string BatchNumber,
    string? Barcode,
    DateOnly? ProductionDate,
    DateOnly ExpiryDate,
    int DaysRemaining,
    decimal InitialQuantity,
    decimal RemainingQuantity,
    decimal ReservedQuantity,
    decimal AvailableQuantity,
    decimal UnitCost,
    decimal CostValueAtRisk,
    string Status,
    string AlertLevel,
    decimal? ClearanceDiscountPercent,
    string? ClearanceBundleTag,
    string? SourceType,
    Guid? SourceId,
    Guid? SupplierId,
    string? SupplierName,
    string? Notes,
    DateTime CreatedAt,
    DateTime UpdatedAt);

public sealed record ExpiryRadarSummaryDto(
    int ExpiringWarningCount,
    int CriticalCount,
    int ExpiredCount,
    int QuarantinedCount,
    decimal WarningValueAtRisk,
    decimal CriticalValueAtRisk,
    decimal ExpiredLossValue,
    decimal TotalValueAtRisk,
    DateTime GeneratedAtUtc);

public sealed record BatchScanResultDto(
    int ScannedBatches,
    int NewlyNearExpiryCount,
    int NewlyCriticalCount,
    int NewlyExpiredCount,
    ExpiryRadarSummaryDto Summary);

public sealed class DisposeExpiredBatchRequest
{
    public string? Reason { get; set; }
    public string? Notes { get; set; }
}

public sealed class ReturnBatchToSupplierRequest
{
    public Guid? SupplierId { get; set; }
    public decimal? Quantity { get; set; }
    public string RefundMethod { get; set; } = "SUPPLIER_CREDIT";
    public Guid? CashBoxId { get; set; }
    public string? Reason { get; set; }
    public string? Notes { get; set; }
}

public sealed class CreateExpiryClearancePromoRequest
{
    public decimal ClearanceDiscountPercent { get; set; }
    public string? ClearanceBundleTag { get; set; }
    public string? Notes { get; set; }
}

public sealed class QuarantineBatchRequest
{
    public bool Quarantined { get; set; } = true;
    public string? Reason { get; set; }
}
