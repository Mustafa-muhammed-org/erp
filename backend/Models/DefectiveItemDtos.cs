namespace ERP.Warehouse.Api.Models;

public record DefectiveItemDto(
    Guid Id,
    Guid ProductId,
    string Sku,
    string ProductName,
    Guid? WarehouseId,
    string? WarehouseName,
    Guid? RmaReturnId,
    string? RmaNumber,
    string? SerialNumber,
    string SourceType,
    int Quantity,
    string Reason,
    string Status,
    string? Notes,
    string CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt
);

public record CreateDefectiveItemRequest(
    Guid ProductId,
    Guid? WarehouseId,
    string SourceType,
    int Quantity,
    string? SerialNumber,
    string Reason,
    string? Notes
);

public record UpdateDefectiveItemStatusRequest(
    string Status,
    Guid? WarehouseId,
    string? Notes
);
