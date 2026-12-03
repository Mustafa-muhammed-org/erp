using System;
using System.Collections.Generic;

namespace ERP.Warehouse.Api.Models;

public record FloorPlanLayoutSettingsDto(
    int GridCols,
    int GridRows,
    decimal CellSizeMeters,
    decimal LengthMeters,
    decimal WidthMeters,
    DateTime UpdatedAt);

public record FloorPlanBinItemDto(
    Guid ProductId,
    string Sku,
    string Name,
    string Barcode,
    int Quantity,
    int LevelNumber,
    int WarehouseStockQuantity,
    int MinStockLevel);

public record UnplacedWarehouseShelfDto(
    Guid ShelfId,
    string? Code,
    string Name,
    string? Zone,
    int? MaxCapacity,
    int ItemCount,
    int TotalPieces);

public record FloorPlanElementDto(
    Guid Id,
    string ElementType,
    string? Code,
    string Label,
    string? ZoneName,
    int PosX,
    int PosY,
    int WidthCells,
    int HeightCells,
    int Rotation,
    int LevelsCount,
    int TotalItems,
    int TotalPieces,
    decimal OccupancyPercent,
    bool HasLowStock,
    List<FloorPlanBinItemDto> Items,
    int? MaxCapacity = null);

public record FloorPlanUnassignedProductDto(
    Guid ProductId,
    string Sku,
    string Name,
    string Barcode,
    int TotalStockQuantity,
    int AllocatedQuantity,
    int UnassignedQuantity);

public record WarehouseFloorPlanDto(
    Guid WarehouseId,
    string WarehouseCode,
    string WarehouseName,
    FloorPlanLayoutSettingsDto Layout,
    List<FloorPlanElementDto> Elements,
    int UnassignedItemsCount,
    List<FloorPlanUnassignedProductDto> UnassignedItems,
    List<UnplacedWarehouseShelfDto>? UnplacedShelves = null);

public record ElementLevelBreakdownDto(
    int LevelNumber,
    int TotalItems,
    int TotalPieces,
    List<FloorPlanBinItemDto> Items);

public record ElementLevelsDetailDto(
    Guid ElementId,
    Guid WarehouseId,
    string ElementType,
    string? Code,
    string Label,
    string? ZoneName,
    int LevelsCount,
    List<ElementLevelBreakdownDto> Levels,
    int? MaxCapacity = null);

public record SaveFloorElementInput(
    Guid? Id,
    string ElementType,
    string? Code,
    string Label,
    string? ZoneName,
    int PosX,
    int PosY,
    int WidthCells,
    int HeightCells,
    int Rotation,
    int LevelsCount);

public record SaveFloorPlanRequest(
    int GridCols,
    int GridRows,
    decimal CellSizeMeters,
    decimal? LengthMeters,
    decimal? WidthMeters,
    List<SaveFloorElementInput> Elements);

public record MoveFloorBinStockRequest(
    Guid WarehouseId,
    Guid ProductId,
    int Quantity,
    Guid? SourceElementId,
    int? SourceLevelNumber,
    Guid? TargetElementId,
    int? TargetLevelNumber);

public record MoveFloorBinStockResultDto(
    Guid WarehouseId,
    Guid ProductId,
    int MovedQuantity,
    Guid? SourceElementId,
    int? SourceLevelNumber,
    Guid? TargetElementId,
    int? TargetLevelNumber);
