using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;

namespace ERP.Warehouse.Api.Services;

public interface IWarehouseFloorPlanService
{
    Task<ApiResponse<WarehouseFloorPlanDto>> GetFloorPlanAsync(string warehouseIdOrCode, CancellationToken ct = default);
    Task<ApiResponse<WarehouseFloorPlanDto>> SaveFloorPlanAsync(string warehouseIdOrCode, SaveFloorPlanRequest? request, CancellationToken ct = default);
    Task<ApiResponse<ElementLevelsDetailDto>> GetElementLevelsAsync(Guid elementId, CancellationToken ct = default);
    Task<ApiResponse<MoveFloorBinStockResultDto>> MoveStockAsync(MoveFloorBinStockRequest? request, CancellationToken ct = default);
}

public class WarehouseFloorPlanService : IWarehouseFloorPlanService
{
    private const string Domain = "INVENTORY";
    private const int DefaultGridCols = 24;
    private const int DefaultGridRows = 16;
    private const int MinGridCells = 6;
    private const int MaxGridCells = 120;
    private const decimal DefaultCellSizeMeters = 0.50m;
    private const decimal DefaultLengthMeters = 12.00m;
    private const decimal DefaultWidthMeters = 8.00m;

    private static readonly HashSet<string> ValidElementTypes = new(StringComparer.Ordinal)
    {
        "RACK", "SHOWCASE", "WORKBENCH", "DOOR", "WALL", "AISLE_LABEL"
    };

    private static readonly HashSet<string> StorageElementTypes = new(StringComparer.Ordinal)
    {
        "RACK", "SHOWCASE"
    };

    private readonly AppDbContext _context;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IAuditLogService _auditLogService;
    private readonly ILogger<WarehouseFloorPlanService> _logger;
    private readonly IBranchContextService? _branchContext;

    public WarehouseFloorPlanService(
        AppDbContext context,
        IHttpContextAccessor httpContextAccessor,
        IAuditLogService auditLogService,
        ILogger<WarehouseFloorPlanService> logger,
        IBranchContextService? branchContext = null)
    {
        _context = context;
        _httpContextAccessor = httpContextAccessor;
        _auditLogService = auditLogService;
        _logger = logger;
        _branchContext = branchContext;
    }

    internal static bool ElementMatchesShelf(WarehouseFloorElement el, WarehouseShelf shelf)
    {
        var elCode = el.Code?.Trim();
        var elLabel = el.Label?.Trim();
        var shCode = shelf.Code?.Trim();
        var shName = shelf.Name?.Trim();

        if (!string.IsNullOrWhiteSpace(elCode) && !string.IsNullOrWhiteSpace(shCode) &&
            string.Equals(elCode, shCode, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (!string.IsNullOrWhiteSpace(elCode) && !string.IsNullOrWhiteSpace(shName) &&
            string.Equals(elCode, shName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (!string.IsNullOrWhiteSpace(elLabel) && !string.IsNullOrWhiteSpace(shCode) &&
            string.Equals(elLabel, shCode, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (!string.IsNullOrWhiteSpace(elLabel) && !string.IsNullOrWhiteSpace(shName) &&
            string.Equals(elLabel, shName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        return false;
    }

    internal static bool StockMatchesShelfOrElement(WarehouseStock ws, WarehouseShelf? shelf, WarehouseFloorElement el)
    {
        if (shelf != null && ws.ShelfId == shelf.Id)
        {
            return true;
        }
        if (ws.ShelfId.HasValue && shelf != null && ws.ShelfId != shelf.Id)
        {
            return false;
        }
        if (string.IsNullOrWhiteSpace(ws.ShelfLocation))
        {
            return false;
        }

        var loc = ws.ShelfLocation.Trim();
        if (shelf != null)
        {
            if ((!string.IsNullOrWhiteSpace(shelf.Code) && string.Equals(loc, shelf.Code.Trim(), StringComparison.OrdinalIgnoreCase)) ||
                string.Equals(loc, shelf.Name.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return (!string.IsNullOrWhiteSpace(el.Code) && string.Equals(loc, el.Code.Trim(), StringComparison.OrdinalIgnoreCase)) ||
               (!string.IsNullOrWhiteSpace(el.Label) && string.Equals(loc, el.Label.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    internal static (int PosX, int PosY)? FindFreeGridPosition(
        int widthCells,
        int heightCells,
        int gridCols,
        int gridRows,
        IReadOnlyList<WarehouseFloorElement> existing)
    {
        var w = Math.Max(1, Math.Min(gridCols, widthCells));
        var h = Math.Max(1, Math.Min(gridRows, heightCells));
        for (var y = 0; y <= gridRows - h; y++)
        {
            for (var x = 0; x <= gridCols - w; x++)
            {
                var x2 = x + w;
                var y2 = y + h;
                var collides = existing.Any(o =>
                    x < o.PosX + o.WidthCells &&
                    x2 > o.PosX &&
                    y < o.PosY + o.HeightCells &&
                    y2 > o.PosY);
                if (!collides)
                {
                    return (x, y);
                }
            }
        }
        return null;
    }

    private async Task<bool> CanAccessWarehouseAsync(ERP.Warehouse.Api.Models.Warehouse warehouse, Guid tenantId, CancellationToken ct)
    {
        if (_branchContext == null) return true;
        var explicitRestriction = await _branchContext.GetExplicitUserWarehouseRestrictionAsync(tenantId, ct);
        if (explicitRestriction != null)
        {
            return explicitRestriction.Contains(warehouse.Id);
        }

        var access = await _branchContext.ResolveBranchContextAsync(null, requireSingleBranch: false, ct: ct, allowAllBranchesMode: true);
        if (!access.Success) return false;
        if (access.AllBranchesAllowed) return true;

        var isRestrictedStorekeeper = _httpContextAccessor.HttpContext?.User?.IsInRole(nameof(UserRole.Storekeeper)) == true;
        var scope = await _branchContext.ResolveAccessibleWarehousesAsync(
            tenantId,
            access.EffectiveBranchId,
            applyUserWarehouseRestriction: true,
            includeUnlinkedRealWarehouses: !isRestrictedStorekeeper,
            ct: ct);
        return scope.AccessibleWarehouseIds.Contains(warehouse.Id);
    }

    private (Guid? TenantId, bool IsPlatformAdmin) GetVerifiedCallerScope()
    {
        var user = _httpContextAccessor.HttpContext?.User;
        if (user?.Identity?.IsAuthenticated != true)
        {
            return (null, false);
        }

        var isPlatformAdmin =
            user.IsInRole("PlatformSuperAdmin") ||
            user.HasClaim(ClaimTypes.Role, "PlatformSuperAdmin") ||
            user.HasClaim("role", "PlatformSuperAdmin");

        var claimTenant = user.FindFirst("tenant_id")?.Value ?? user.FindFirst("TenantId")?.Value;
        Guid? tenantId = Guid.TryParse(claimTenant, out var parsed) && parsed != Guid.Empty ? parsed : null;

        return (tenantId, isPlatformAdmin);
    }

    private async Task<(ERP.Warehouse.Api.Models.Warehouse? Warehouse, string? ErrorCode)> ResolveWarehouseAsync(
        string warehouseIdOrCode,
        Guid? callerTenantId,
        bool isPlatformAdmin,
        CancellationToken ct)
    {
        if (!callerTenantId.HasValue && !isPlatformAdmin)
        {
            return (null, "ERR_TENANT_REQUIRED");
        }

        if (string.IsNullOrWhiteSpace(warehouseIdOrCode))
        {
            return (null, "ERR_WAREHOUSE_NOT_FOUND");
        }

        var query = _context.Warehouses
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(w => w.IsActive);

        if (callerTenantId.HasValue)
        {
            query = query.Where(w => w.TenantId == callerTenantId.Value);
        }

        ERP.Warehouse.Api.Models.Warehouse? warehouse;
        if (Guid.TryParse(warehouseIdOrCode, out var whGuid))
        {
            warehouse = await query.FirstOrDefaultAsync(w => w.Id == whGuid, ct);
        }
        else
        {
            var codeUpper = warehouseIdOrCode.Trim().ToUpperInvariant();
            warehouse = await query.FirstOrDefaultAsync(w => w.Code.ToUpper() == codeUpper, ct);
        }

        if (warehouse == null || !warehouse.TenantId.HasValue)
        {
            return (null, "ERR_WAREHOUSE_NOT_FOUND");
        }

        if (!isPlatformAdmin && !await CanAccessWarehouseAsync(warehouse, warehouse.TenantId.Value, ct))
        {
            return (null, "ERR_WAREHOUSE_ACCESS_DENIED");
        }

        return (warehouse, null);
    }

    public async Task<ApiResponse<WarehouseFloorPlanDto>> GetFloorPlanAsync(string warehouseIdOrCode, CancellationToken ct = default)
    {
        var (callerTenantId, isPlatformAdmin) = GetVerifiedCallerScope();
        var (warehouse, resolveErr) = await ResolveWarehouseAsync(warehouseIdOrCode, callerTenantId, isPlatformAdmin, ct);
        if (warehouse == null)
        {
            return ApiResponse<WarehouseFloorPlanDto>.Fail(resolveErr ?? "ERR_WAREHOUSE_NOT_FOUND", Domain);
        }

        var tenantId = warehouse.TenantId!.Value;
        var dto = await BuildFloorPlanDtoAsync(warehouse, tenantId, ct);
        return ApiResponse<WarehouseFloorPlanDto>.Ok(dto);
    }

    public async Task<ApiResponse<WarehouseFloorPlanDto>> SaveFloorPlanAsync(
        string warehouseIdOrCode,
        SaveFloorPlanRequest? request,
        CancellationToken ct = default)
    {
        if (request == null)
        {
            return ApiResponse<WarehouseFloorPlanDto>.Fail("ERR_INVALID_PAYLOAD", Domain);
        }

        var cellSizeMeters = Math.Round(request.CellSizeMeters, 2, MidpointRounding.AwayFromZero);
        if (cellSizeMeters < 0.05m || cellSizeMeters > 10m)
        {
            return ApiResponse<WarehouseFloorPlanDto>.Fail("ERR_INVALID_GRID_BOUNDS", Domain);
        }

        var effectiveLengthMeters = request.LengthMeters.HasValue
            ? Math.Round(request.LengthMeters.Value, 2, MidpointRounding.AwayFromZero)
            : Math.Round(request.GridCols * cellSizeMeters, 2, MidpointRounding.AwayFromZero);
        var effectiveWidthMeters = request.WidthMeters.HasValue
            ? Math.Round(request.WidthMeters.Value, 2, MidpointRounding.AwayFromZero)
            : Math.Round(request.GridRows * cellSizeMeters, 2, MidpointRounding.AwayFromZero);

        if (effectiveLengthMeters <= 0m || effectiveWidthMeters <= 0m)
        {
            return ApiResponse<WarehouseFloorPlanDto>.Fail("ERR_INVALID_GRID_BOUNDS", Domain);
        }

        var rawCols = request.LengthMeters.HasValue
            ? Math.Round(effectiveLengthMeters / cellSizeMeters, 0, MidpointRounding.AwayFromZero)
            : request.GridCols;
        var rawRows = request.WidthMeters.HasValue
            ? Math.Round(effectiveWidthMeters / cellSizeMeters, 0, MidpointRounding.AwayFromZero)
            : request.GridRows;

        if (rawCols < MinGridCells || rawCols > MaxGridCells ||
            rawRows < MinGridCells || rawRows > MaxGridCells)
        {
            return ApiResponse<WarehouseFloorPlanDto>.Fail("ERR_INVALID_GRID_BOUNDS", Domain);
        }

        var effectiveGridCols = (int)rawCols;
        var effectiveGridRows = (int)rawRows;

        var (callerTenantId, isPlatformAdmin) = GetVerifiedCallerScope();
        var (warehouse, resolveErr) = await ResolveWarehouseAsync(warehouseIdOrCode, callerTenantId, isPlatformAdmin, ct);
        if (warehouse == null)
        {
            return ApiResponse<WarehouseFloorPlanDto>.Fail(resolveErr ?? "ERR_WAREHOUSE_NOT_FOUND", Domain);
        }

        var tenantId = warehouse.TenantId!.Value;
        var inputs = request.Elements ?? new List<SaveFloorElementInput>();

        var seenCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var normalizedBoxes = new List<(int Index, int X1, int Y1, int X2, int Y2, string? Code)>();

        for (var i = 0; i < inputs.Count; i++)
        {
            var el = inputs[i];
            var type = (el.ElementType ?? string.Empty).Trim().ToUpperInvariant();
            if (!ValidElementTypes.Contains(type))
            {
                return ApiResponse<WarehouseFloorPlanDto>.Fail(
                    "ERR_INVALID_ELEMENT_TYPE",
                    Domain,
                    new Dictionary<string, object> { ["index"] = i, ["elementType"] = el.ElementType ?? string.Empty });
            }

            if (string.IsNullOrWhiteSpace(el.Label))
            {
                return ApiResponse<WarehouseFloorPlanDto>.Fail(
                    "ERR_ELEMENT_LABEL_REQUIRED",
                    Domain,
                    new Dictionary<string, object> { ["index"] = i });
            }

            if (el.Rotation != 0 && el.Rotation != 90)
            {
                return ApiResponse<WarehouseFloorPlanDto>.Fail(
                    "ERR_INVALID_ELEMENT_ROTATION",
                    Domain,
                    new Dictionary<string, object> { ["index"] = i, ["rotation"] = el.Rotation });
            }

            if (el.LevelsCount < 1 || el.LevelsCount > 20)
            {
                return ApiResponse<WarehouseFloorPlanDto>.Fail(
                    "ERR_INVALID_LEVELS_COUNT",
                    Domain,
                    new Dictionary<string, object> { ["index"] = i, ["levelsCount"] = el.LevelsCount });
            }

            if (el.PosX < 0 || el.PosY < 0 || el.WidthCells < 1 || el.HeightCells < 1)
            {
                return ApiResponse<WarehouseFloorPlanDto>.Fail(
                    "ERR_INVALID_GRID_BOUNDS",
                    Domain,
                    new Dictionary<string, object> { ["index"] = i, ["code"] = el.Code ?? string.Empty });
            }

            if (el.PosX + el.WidthCells > effectiveGridCols ||
                el.PosY + el.HeightCells > effectiveGridRows)
            {
                return ApiResponse<WarehouseFloorPlanDto>.Fail(
                    "ERR_DIMENSIONS_BELOW_ELEMENTS",
                    Domain,
                    new Dictionary<string, object> { ["index"] = i, ["code"] = el.Code ?? string.Empty });
            }

            var cleanCode = string.IsNullOrWhiteSpace(el.Code) ? null : el.Code.Trim().ToUpperInvariant();
            if (cleanCode != null && !seenCodes.Add(cleanCode))
            {
                return ApiResponse<WarehouseFloorPlanDto>.Fail(
                    "ERR_ELEMENT_CODE_ALREADY_EXISTS",
                    Domain,
                    new Dictionary<string, object> { ["code"] = cleanCode });
            }

            var x1 = el.PosX;
            var y1 = el.PosY;
            var x2 = el.PosX + el.WidthCells;
            var y2 = el.PosY + el.HeightCells;

            foreach (var prev in normalizedBoxes)
            {
                if (x1 < prev.X2 && x2 > prev.X1 && y1 < prev.Y2 && y2 > prev.Y1)
                {
                    return ApiResponse<WarehouseFloorPlanDto>.Fail(
                        "ERR_LAYOUT_COLLISION",
                        Domain,
                        new Dictionary<string, object>
                        {
                            ["elementIndex"] = i,
                            ["code"] = cleanCode ?? string.Empty,
                            ["collidesWithIndex"] = prev.Index,
                            ["collidesWithCode"] = prev.Code ?? string.Empty
                        });
                }
            }

            normalizedBoxes.Add((i, x1, y1, x2, y2, cleanCode));
        }

        await using var tx = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            var nowUtc = DateTime.UtcNow;

            var layout = await _context.WarehouseFloorLayouts
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(l => l.TenantId == tenantId && l.WarehouseId == warehouse.Id, ct);

            if (layout == null)
            {
                layout = new WarehouseFloorLayout
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    WarehouseId = warehouse.Id,
                    GridCols = effectiveGridCols,
                    GridRows = effectiveGridRows,
                    CellSizeMeters = cellSizeMeters,
                    LengthMeters = effectiveLengthMeters,
                    WidthMeters = effectiveWidthMeters,
                    UpdatedAt = nowUtc
                };
                _context.WarehouseFloorLayouts.Add(layout);
            }
            else
            {
                layout.GridCols = effectiveGridCols;
                layout.GridRows = effectiveGridRows;
                layout.CellSizeMeters = cellSizeMeters;
                layout.LengthMeters = effectiveLengthMeters;
                layout.WidthMeters = effectiveWidthMeters;
                layout.UpdatedAt = nowUtc;
            }

            var existingElements = await _context.WarehouseFloorElements
                .IgnoreQueryFilters()
                .Where(e => e.TenantId == tenantId && e.WarehouseId == warehouse.Id && e.IsActive)
                .ToListAsync(ct);

            var existingById = existingElements.ToDictionary(e => e.Id);
            var incomingIds = inputs.Where(e => e.Id.HasValue && e.Id.Value != Guid.Empty).Select(e => e.Id!.Value).ToHashSet();

            var binCountsByElement = await _context.WarehouseFloorBinAllocations
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(b => b.TenantId == tenantId && b.WarehouseId == warehouse.Id && b.Quantity > 0)
                .GroupBy(b => b.ElementId)
                .Select(g => new { ElementId = g.Key, MaxLevel = g.Max(x => x.LevelNumber), TotalQty = g.Sum(x => x.Quantity) })
                .ToDictionaryAsync(x => x.ElementId, ct);

            var existingShelves = await _context.WarehouseShelves
                .IgnoreQueryFilters()
                .Where(s => s.TenantId == tenantId && s.WarehouseId == warehouse.Id && s.IsActive)
                .ToListAsync(ct);

            var warehouseStocksForShelves = await _context.WarehouseStocks
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(ws => ws.TenantId == tenantId && ws.WarehouseId == warehouse.Id && ws.Quantity > 0)
                .ToListAsync(ct);

            foreach (var existing in existingElements)
            {
                if (!incomingIds.Contains(existing.Id) &&
                    binCountsByElement.TryGetValue(existing.Id, out var activeBins) &&
                    activeBins.TotalQty > 0)
                {
                    await tx.RollbackAsync(ct);
                    return ApiResponse<WarehouseFloorPlanDto>.Fail(
                        "ERR_RACK_NOT_EMPTY",
                        Domain,
                        new Dictionary<string, object>
                        {
                            ["elementId"] = existing.Id,
                            ["code"] = existing.Code ?? string.Empty,
                            ["totalPieces"] = activeBins.TotalQty
                        });
                }

                if (!incomingIds.Contains(existing.Id) && StorageElementTypes.Contains(existing.ElementType))
                {
                    var linkedShelf = existingShelves.FirstOrDefault(s => ElementMatchesShelf(existing, s));
                    if (linkedShelf != null)
                    {
                        var hasAssignedStock = warehouseStocksForShelves.Any(ws => StockMatchesShelfOrElement(ws, linkedShelf, existing));
                        if (hasAssignedStock)
                        {
                            await tx.RollbackAsync(ct);
                            return ApiResponse<WarehouseFloorPlanDto>.Fail(
                                "ERR_SHELF_NOT_EMPTY",
                                Domain,
                                new Dictionary<string, object>
                                {
                                    ["elementId"] = existing.Id,
                                    ["shelfId"] = linkedShelf.Id,
                                    ["code"] = linkedShelf.Code ?? linkedShelf.Name
                                });
                        }
                        linkedShelf.IsActive = false;
                        linkedShelf.UpdatedAt = nowUtc;
                    }
                }
            }

            foreach (var existing in existingElements.Where(e => !incomingIds.Contains(e.Id)))
            {
                existing.IsActive = false;
                existing.UpdatedAt = nowUtc;
            }

            foreach (var input in inputs)
            {
                var type = input.ElementType.Trim().ToUpperInvariant();
                var cleanCode = string.IsNullOrWhiteSpace(input.Code) ? null : input.Code.Trim().ToUpperInvariant();
                var cleanLabel = input.Label.Trim();
                var cleanZone = string.IsNullOrWhiteSpace(input.ZoneName) ? null : input.ZoneName.Trim();
                var levelsCount = StorageElementTypes.Contains(type) ? input.LevelsCount : 1;

                if (input.Id.HasValue && existingById.TryGetValue(input.Id.Value, out var target))
                {
                    if (binCountsByElement.TryGetValue(target.Id, out var activeBins) && activeBins.MaxLevel > levelsCount)
                    {
                        await tx.RollbackAsync(ct);
                        return ApiResponse<WarehouseFloorPlanDto>.Fail(
                            "ERR_RACK_LEVEL_NOT_EMPTY",
                            Domain,
                            new Dictionary<string, object>
                            {
                                ["elementId"] = target.Id,
                                ["highestOccupiedLevel"] = activeBins.MaxLevel,
                                ["requestedLevels"] = levelsCount
                            });
                    }

                    var matchedShelf = StorageElementTypes.Contains(type)
                        ? existingShelves.FirstOrDefault(s => s.IsActive && ElementMatchesShelf(target, s))
                        : null;

                    target.ElementType = type;
                    target.Code = cleanCode;
                    target.Label = cleanLabel;
                    target.ZoneName = cleanZone;
                    target.PosX = input.PosX;
                    target.PosY = input.PosY;
                    target.WidthCells = input.WidthCells;
                    target.HeightCells = input.HeightCells;
                    target.Rotation = input.Rotation;
                    target.LevelsCount = levelsCount;
                    target.UpdatedAt = nowUtc;

                    if (StorageElementTypes.Contains(type))
                    {
                        matchedShelf ??= existingShelves.FirstOrDefault(s => s.IsActive && ElementMatchesShelf(target, s));
                        var targetShelfCode = cleanCode ?? (cleanLabel.Length <= 50 ? cleanLabel : cleanLabel[..50]);
                        if (matchedShelf != null)
                        {
                            matchedShelf.Name = cleanLabel;
                            matchedShelf.Code = targetShelfCode;
                            matchedShelf.Zone = cleanZone;
                            matchedShelf.UpdatedAt = nowUtc;
                        }
                        else
                        {
                            var createdShelf = new WarehouseShelf
                            {
                                Id = Guid.NewGuid(),
                                TenantId = tenantId,
                                WarehouseId = warehouse.Id,
                                Name = cleanLabel,
                                Code = targetShelfCode,
                                Zone = cleanZone,
                                Status = "Available",
                                IsActive = true,
                                CreatedAt = nowUtc,
                                UpdatedAt = nowUtc
                            };
                            _context.WarehouseShelves.Add(createdShelf);
                            existingShelves.Add(createdShelf);
                        }
                    }
                }
                else
                {
                    var newEl = new WarehouseFloorElement
                    {
                        Id = input.Id.HasValue && input.Id.Value != Guid.Empty ? input.Id.Value : Guid.NewGuid(),
                        TenantId = tenantId,
                        WarehouseId = warehouse.Id,
                        ElementType = type,
                        Code = cleanCode,
                        Label = cleanLabel,
                        ZoneName = cleanZone,
                        PosX = input.PosX,
                        PosY = input.PosY,
                        WidthCells = input.WidthCells,
                        HeightCells = input.HeightCells,
                        Rotation = input.Rotation,
                        LevelsCount = levelsCount,
                        IsActive = true,
                        CreatedAt = nowUtc,
                        UpdatedAt = nowUtc
                    };
                    _context.WarehouseFloorElements.Add(newEl);

                    if (StorageElementTypes.Contains(type))
                    {
                        var matchedShelf = existingShelves.FirstOrDefault(s => s.IsActive && ElementMatchesShelf(newEl, s));
                        var targetShelfCode = cleanCode ?? (cleanLabel.Length <= 50 ? cleanLabel : cleanLabel[..50]);
                        if (matchedShelf != null)
                        {
                            matchedShelf.Name = cleanLabel;
                            matchedShelf.Code = targetShelfCode;
                            matchedShelf.Zone = cleanZone;
                            matchedShelf.UpdatedAt = nowUtc;
                        }
                        else
                        {
                            var createdShelf = new WarehouseShelf
                            {
                                Id = Guid.NewGuid(),
                                TenantId = tenantId,
                                WarehouseId = warehouse.Id,
                                Name = cleanLabel,
                                Code = targetShelfCode,
                                Zone = cleanZone,
                                Status = "Available",
                                IsActive = true,
                                CreatedAt = nowUtc,
                                UpdatedAt = nowUtc
                            };
                            _context.WarehouseShelves.Add(createdShelf);
                            existingShelves.Add(createdShelf);
                        }
                    }
                }
            }

            _auditLogService.QueueLog(
                "FLOOR_PLAN_SAVE",
                "WarehouseFloorLayout",
                warehouse.Id.ToString(),
                null,
                new { layout.GridCols, layout.GridRows, elementCount = inputs.Count },
                tenantIdOverride: tenantId);

            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            var dto = await BuildFloorPlanDtoAsync(warehouse, tenantId, ct);
            return ApiResponse<WarehouseFloorPlanDto>.Ok(dto);
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync(ct);
            _logger.LogError(ex, "SaveFloorPlanAsync failed for warehouse {WarehouseId}", warehouse.Id);
            return ApiResponse<WarehouseFloorPlanDto>.Fail("ERR_FLOOR_PLAN_SAVE_FAILED", Domain);
        }
    }

    public async Task<ApiResponse<ElementLevelsDetailDto>> GetElementLevelsAsync(Guid elementId, CancellationToken ct = default)
    {
        var (callerTenantId, isPlatformAdmin) = GetVerifiedCallerScope();
        if (!callerTenantId.HasValue && !isPlatformAdmin)
        {
            return ApiResponse<ElementLevelsDetailDto>.Fail("ERR_TENANT_REQUIRED", Domain);
        }

        var elemQuery = _context.WarehouseFloorElements
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.Id == elementId && e.IsActive);

        if (callerTenantId.HasValue)
        {
            elemQuery = elemQuery.Where(e => e.TenantId == callerTenantId.Value);
        }

        var element = await elemQuery.FirstOrDefaultAsync(ct);
        if (element == null || !element.TenantId.HasValue)
        {
            return ApiResponse<ElementLevelsDetailDto>.Fail("ERR_ELEMENT_NOT_FOUND", Domain);
        }

        var tenantId = element.TenantId.Value;

        if (!isPlatformAdmin)
        {
            var wh = await _context.Warehouses
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(w => w.Id == element.WarehouseId && w.TenantId == tenantId && w.IsActive, ct);
            if (wh == null || !await CanAccessWarehouseAsync(wh, tenantId, ct))
            {
                return ApiResponse<ElementLevelsDetailDto>.Fail("ERR_WAREHOUSE_ACCESS_DENIED", Domain);
            }
        }

        var bins = await _context.WarehouseFloorBinAllocations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(b => b.Product)
            .Where(b => b.TenantId == tenantId && b.WarehouseId == element.WarehouseId && b.ElementId == element.Id && b.Quantity > 0)
            .ToListAsync(ct);

        var warehouseShelves = await _context.WarehouseShelves
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.WarehouseId == element.WarehouseId && s.IsActive)
            .ToListAsync(ct);

        var linkedShelf = StorageElementTypes.Contains(element.ElementType)
            ? warehouseShelves.FirstOrDefault(s => ElementMatchesShelf(element, s))
            : null;

        var warehouseStocks = await _context.WarehouseStocks
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(ws => ws.Product)
            .Where(ws => ws.TenantId == tenantId && ws.WarehouseId == element.WarehouseId)
            .ToListAsync(ct);

        var stockMap = warehouseStocks
            .GroupBy(ws => ws.ProductId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));

        var allBinsInWhByProduct = await _context.WarehouseFloorBinAllocations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(b => b.TenantId == tenantId && b.WarehouseId == element.WarehouseId && b.Quantity > 0)
            .GroupBy(b => b.ProductId)
            .Select(g => new { ProductId = g.Key, Qty = g.Sum(x => x.Quantity) })
            .ToDictionaryAsync(x => x.ProductId, x => x.Qty, ct);

        var syntheticLevel1Items = StorageElementTypes.Contains(element.ElementType)
            ? warehouseStocks
                .Where(ws =>
                    ws.Quantity > 0 &&
                    ws.Product != null &&
                    StockMatchesShelfOrElement(ws, linkedShelf, element) &&
                    (!allBinsInWhByProduct.TryGetValue(ws.ProductId, out var allocated) || allocated <= 0) &&
                    bins.All(b => b.ProductId != ws.ProductId))
                .Select(ws => new FloorPlanBinItemDto(
                    ws.ProductId,
                    ws.Product!.Sku,
                    ws.Product.Name,
                    ws.Product.Barcode ?? string.Empty,
                    ws.Quantity,
                    1,
                    ws.Quantity,
                    ws.Product.MinStockLevel))
                .ToList()
            : new List<FloorPlanBinItemDto>();

        var levels = Enumerable.Range(1, element.LevelsCount)
            .Select(levelNum =>
            {
                var levelItems = bins
                    .Where(b => b.LevelNumber == levelNum && b.Product != null)
                    .Select(b =>
                    {
                        stockMap.TryGetValue(b.ProductId, out var whQty);
                        return new FloorPlanBinItemDto(
                            b.ProductId,
                            b.Product!.Sku,
                            b.Product.Name,
                            b.Product.Barcode ?? string.Empty,
                            b.Quantity,
                            b.LevelNumber,
                            whQty,
                            b.Product.MinStockLevel);
                    })
                    .Concat(levelNum == 1 ? syntheticLevel1Items : Enumerable.Empty<FloorPlanBinItemDto>())
                    .OrderBy(i => i.Name)
                    .ToList();

                return new ElementLevelBreakdownDto(
                    levelNum,
                    levelItems.Count,
                    levelItems.Sum(i => i.Quantity),
                    levelItems);
            })
            .ToList();

        return ApiResponse<ElementLevelsDetailDto>.Ok(new ElementLevelsDetailDto(
            element.Id,
            element.WarehouseId,
            element.ElementType,
            element.Code,
            element.Label,
            element.ZoneName,
            element.LevelsCount,
            levels,
            linkedShelf?.MaxCapacity));
    }

    public async Task<ApiResponse<MoveFloorBinStockResultDto>> MoveStockAsync(MoveFloorBinStockRequest? request, CancellationToken ct = default)
    {
        if (request == null || request.WarehouseId == Guid.Empty || request.ProductId == Guid.Empty)
        {
            return ApiResponse<MoveFloorBinStockResultDto>.Fail("ERR_INVALID_PAYLOAD", Domain);
        }

        if (request.Quantity <= 0)
        {
            return ApiResponse<MoveFloorBinStockResultDto>.Fail("ERR_INVALID_QUANTITY", Domain);
        }

        if (!request.SourceElementId.HasValue && !request.TargetElementId.HasValue)
        {
            return ApiResponse<MoveFloorBinStockResultDto>.Fail("ERR_INVALID_PAYLOAD", Domain);
        }

        if (request.SourceElementId.HasValue &&
            request.TargetElementId.HasValue &&
            request.SourceElementId == request.TargetElementId &&
            request.SourceLevelNumber == request.TargetLevelNumber)
        {
            return ApiResponse<MoveFloorBinStockResultDto>.Fail("ERR_SAME_BIN_LOCATION", Domain);
        }

        var (callerTenantId, isPlatformAdmin) = GetVerifiedCallerScope();
        var (warehouse, resolveErr) = await ResolveWarehouseAsync(request.WarehouseId.ToString(), callerTenantId, isPlatformAdmin, ct);
        if (warehouse == null)
        {
            return ApiResponse<MoveFloorBinStockResultDto>.Fail(resolveErr ?? "ERR_WAREHOUSE_NOT_FOUND", Domain);
        }

        var tenantId = warehouse.TenantId!.Value;

        await using var tx = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            WarehouseFloorElement? sourceElem = null;
            if (request.SourceElementId.HasValue)
            {
                sourceElem = await _context.WarehouseFloorElements
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(e => e.Id == request.SourceElementId.Value && e.TenantId == tenantId && e.WarehouseId == warehouse.Id && e.IsActive, ct);
                if (sourceElem == null)
                {
                    await tx.RollbackAsync(ct);
                    return ApiResponse<MoveFloorBinStockResultDto>.Fail("ERR_ELEMENT_NOT_FOUND", Domain);
                }
                if (!StorageElementTypes.Contains(sourceElem.ElementType))
                {
                    await tx.RollbackAsync(ct);
                    return ApiResponse<MoveFloorBinStockResultDto>.Fail("ERR_ELEMENT_NOT_STORAGE", Domain);
                }
                var srcLevel = request.SourceLevelNumber ?? 0;
                if (srcLevel < 1 || srcLevel > sourceElem.LevelsCount)
                {
                    await tx.RollbackAsync(ct);
                    return ApiResponse<MoveFloorBinStockResultDto>.Fail("ERR_INVALID_LEVEL_NUMBER", Domain);
                }
            }

            WarehouseFloorElement? targetElem = null;
            if (request.TargetElementId.HasValue)
            {
                targetElem = await _context.WarehouseFloorElements
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(e => e.Id == request.TargetElementId.Value && e.TenantId == tenantId && e.WarehouseId == warehouse.Id && e.IsActive, ct);
                if (targetElem == null)
                {
                    await tx.RollbackAsync(ct);
                    return ApiResponse<MoveFloorBinStockResultDto>.Fail("ERR_ELEMENT_NOT_FOUND", Domain);
                }
                if (!StorageElementTypes.Contains(targetElem.ElementType))
                {
                    await tx.RollbackAsync(ct);
                    return ApiResponse<MoveFloorBinStockResultDto>.Fail("ERR_ELEMENT_NOT_STORAGE", Domain);
                }
                var tgtLevel = request.TargetLevelNumber ?? 0;
                if (tgtLevel < 1 || tgtLevel > targetElem.LevelsCount)
                {
                    await tx.RollbackAsync(ct);
                    return ApiResponse<MoveFloorBinStockResultDto>.Fail("ERR_INVALID_LEVEL_NUMBER", Domain);
                }
            }

            var stock = await _context.WarehouseStocks
                .FromSqlInterpolated($@"
                    SELECT * FROM warehouse_stock
                    WHERE tenant_id = {tenantId} AND warehouse_id = {warehouse.Id} AND product_id = {request.ProductId}
                    FOR UPDATE")
                .SingleOrDefaultAsync(ct);

            if (stock == null)
            {
                await tx.RollbackAsync(ct);
                return ApiResponse<MoveFloorBinStockResultDto>.Fail("ERR_PRODUCT_NOT_IN_WAREHOUSE", Domain);
            }

            var productBins = await _context.WarehouseFloorBinAllocations
                .FromSqlInterpolated($@"
                    SELECT * FROM warehouse_floor_bin_allocations
                    WHERE tenant_id = {tenantId} AND warehouse_id = {warehouse.Id} AND product_id = {request.ProductId}
                    ORDER BY id
                    FOR UPDATE")
                .ToListAsync(ct);

            var nowUtc = DateTime.UtcNow;

            if (sourceElem == null)
            {
                var currentlyAllocated = productBins.Sum(b => b.Quantity);
                var availableUnassigned = stock.Quantity - currentlyAllocated;
                if (availableUnassigned < request.Quantity)
                {
                    await tx.RollbackAsync(ct);
                    return ApiResponse<MoveFloorBinStockResultDto>.Fail(
                        "ERR_INSUFFICIENT_UNASSIGNED_STOCK",
                        Domain,
                        new Dictionary<string, object>
                        {
                            ["availableUnassigned"] = availableUnassigned,
                            ["requested"] = request.Quantity
                        });
                }
            }
            else
            {
                var srcLevel = request.SourceLevelNumber!.Value;
                var sourceBin = productBins.FirstOrDefault(b => b.ElementId == sourceElem.Id && b.LevelNumber == srcLevel);
                var availableInBin = sourceBin?.Quantity ?? 0;
                if (sourceBin == null || availableInBin < request.Quantity)
                {
                    await tx.RollbackAsync(ct);
                    return ApiResponse<MoveFloorBinStockResultDto>.Fail(
                        "ERR_INSUFFICIENT_BIN_STOCK",
                        Domain,
                        new Dictionary<string, object>
                        {
                            ["availableInBin"] = availableInBin,
                            ["requested"] = request.Quantity
                        });
                }

                var remaining = sourceBin.Quantity - request.Quantity;
                if (remaining == 0)
                {
                    _context.WarehouseFloorBinAllocations.Remove(sourceBin);
                }
                else
                {
                    sourceBin.Quantity = remaining;
                    sourceBin.UpdatedAt = nowUtc;
                }
            }

            if (targetElem != null)
            {
                var tgtLevel = request.TargetLevelNumber!.Value;
                var targetBin = productBins.FirstOrDefault(b => b.ElementId == targetElem.Id && b.LevelNumber == tgtLevel);
                if (targetBin == null)
                {
                    _context.WarehouseFloorBinAllocations.Add(new WarehouseFloorBinAllocation
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        WarehouseId = warehouse.Id,
                        ElementId = targetElem.Id,
                        LevelNumber = tgtLevel,
                        ProductId = request.ProductId,
                        Quantity = request.Quantity,
                        UpdatedAt = nowUtc
                    });
                }
                else
                {
                    targetBin.Quantity += request.Quantity;
                    targetBin.UpdatedAt = nowUtc;
                }
            }

            _auditLogService.QueueLog(
                "FLOOR_BIN_MOVE",
                "WarehouseFloorBinAllocation",
                request.ProductId.ToString(),
                new { request.SourceElementId, request.SourceLevelNumber },
                new { request.TargetElementId, request.TargetLevelNumber, request.Quantity, warehouseId = warehouse.Id },
                tenantIdOverride: tenantId);

            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return ApiResponse<MoveFloorBinStockResultDto>.Ok(new MoveFloorBinStockResultDto(
                warehouse.Id,
                request.ProductId,
                request.Quantity,
                request.SourceElementId,
                request.SourceLevelNumber,
                request.TargetElementId,
                request.TargetLevelNumber));
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync(ct);
            _logger.LogError(ex, "MoveStockAsync failed for warehouse {WarehouseId} product {ProductId}", request.WarehouseId, request.ProductId);
            return ApiResponse<MoveFloorBinStockResultDto>.Fail("ERR_FLOOR_BIN_MOVE_FAILED", Domain);
        }
    }

    private async Task<WarehouseFloorPlanDto> BuildFloorPlanDtoAsync(
        ERP.Warehouse.Api.Models.Warehouse warehouse,
        Guid tenantId,
        CancellationToken ct)
    {
        var layout = await _context.WarehouseFloorLayouts
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.TenantId == tenantId && l.WarehouseId == warehouse.Id, ct);

        var elements = await _context.WarehouseFloorElements
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.WarehouseId == warehouse.Id && e.IsActive)
            .OrderBy(e => e.PosY)
            .ThenBy(e => e.PosX)
            .ToListAsync(ct);

        var bins = await _context.WarehouseFloorBinAllocations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(b => b.Product)
            .Where(b => b.TenantId == tenantId && b.WarehouseId == warehouse.Id && b.Quantity > 0)
            .ToListAsync(ct);

        var stocks = await _context.WarehouseStocks
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(ws => ws.Product)
            .Where(ws => ws.TenantId == tenantId && ws.WarehouseId == warehouse.Id && ws.Quantity > 0)
            .ToListAsync(ct);

        var activeShelves = await _context.WarehouseShelves
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.WarehouseId == warehouse.Id && s.IsActive)
            .OrderBy(s => s.Code ?? s.Name)
            .ToListAsync(ct);

        var stockByProduct = stocks
            .GroupBy(ws => ws.ProductId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));
        var allocatedByProduct = bins
            .GroupBy(b => b.ProductId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));

        var storageElementsOnly = elements.Where(e => StorageElementTypes.Contains(e.ElementType)).ToList();
        var shelfAssignedProductTotals = new Dictionary<Guid, int>();

        var elementDtos = elements.Select(el =>
        {
            var linkedShelf = StorageElementTypes.Contains(el.ElementType)
                ? activeShelves.FirstOrDefault(s => ElementMatchesShelf(el, s))
                : null;
            var elBins = bins.Where(b => b.ElementId == el.Id && b.Product != null).ToList();
            var binProductIds = elBins.Select(b => b.ProductId).ToHashSet();

            var syntheticShelfItems = StorageElementTypes.Contains(el.ElementType)
                ? stocks
                    .Where(ws =>
                        ws.Product != null &&
                        StockMatchesShelfOrElement(ws, linkedShelf, el) &&
                        !allocatedByProduct.ContainsKey(ws.ProductId) &&
                        !binProductIds.Contains(ws.ProductId))
                    .Select(ws =>
                    {
                        shelfAssignedProductTotals[ws.ProductId] = Math.Max(
                            shelfAssignedProductTotals.GetValueOrDefault(ws.ProductId),
                            ws.Quantity);
                        return new FloorPlanBinItemDto(
                            ws.ProductId,
                            ws.Product!.Sku,
                            ws.Product.Name,
                            ws.Product.Barcode ?? string.Empty,
                            ws.Quantity,
                            1,
                            ws.Quantity,
                            ws.Product.MinStockLevel);
                    })
                    .ToList()
                : new List<FloorPlanBinItemDto>();

            var items = elBins
                .Select(b =>
                {
                    stockByProduct.TryGetValue(b.ProductId, out var whQty);
                    return new FloorPlanBinItemDto(
                        b.ProductId,
                        b.Product!.Sku,
                        b.Product.Name,
                        b.Product.Barcode ?? string.Empty,
                        b.Quantity,
                        b.LevelNumber,
                        whQty,
                        b.Product.MinStockLevel);
                })
                .Concat(syntheticShelfItems)
                .OrderBy(i => i.LevelNumber)
                .ThenBy(i => i.Name)
                .ToList();

            var distinctItems = items.Select(i => i.ProductId).Distinct().Count();
            var totalPieces = items.Sum(i => i.Quantity);
            var occupiedLevels = items.Select(i => i.LevelNumber).Distinct().Count();
            var occupancyPercent = el.LevelsCount > 0
                ? Math.Round(occupiedLevels * 100m / el.LevelsCount, 0, MidpointRounding.AwayFromZero)
                : 0m;
            var hasLowStock = items.Any(i => i.WarehouseStockQuantity <= i.MinStockLevel);

            return new FloorPlanElementDto(
                el.Id,
                el.ElementType,
                el.Code,
                el.Label,
                el.ZoneName,
                el.PosX,
                el.PosY,
                el.WidthCells,
                el.HeightCells,
                el.Rotation,
                el.LevelsCount,
                distinctItems,
                totalPieces,
                occupancyPercent,
                hasLowStock,
                items,
                linkedShelf?.MaxCapacity);
        }).ToList();

        var unplacedShelves = activeShelves
            .Where(s => !storageElementsOnly.Any(el => ElementMatchesShelf(el, s)))
            .Select(s =>
            {
                var dummyEl = new WarehouseFloorElement { Code = s.Code, Label = s.Name };
                var shelfStocks = stocks.Where(ws => ws.Product != null && StockMatchesShelfOrElement(ws, s, dummyEl)).ToList();
                return new UnplacedWarehouseShelfDto(
                    s.Id,
                    s.Code,
                    s.Name,
                    s.Zone,
                    s.MaxCapacity,
                    shelfStocks.Select(ws => ws.ProductId).Distinct().Count(),
                    shelfStocks.Sum(ws => ws.Quantity));
            })
            .ToList();

        var unassignedItems = stocks
            .Where(ws => ws.Product != null)
            .Select(ws =>
            {
                allocatedByProduct.TryGetValue(ws.ProductId, out var allocated);
                if (allocated == 0 && shelfAssignedProductTotals.TryGetValue(ws.ProductId, out var shelfQty))
                {
                    allocated = shelfQty;
                }
                var unassigned = ws.Quantity - allocated;
                return new FloorPlanUnassignedProductDto(
                    ws.ProductId,
                    ws.Product!.Sku,
                    ws.Product.Name,
                    ws.Product.Barcode ?? string.Empty,
                    ws.Quantity,
                    allocated,
                    unassigned);
            })
            .Where(x => x.UnassignedQuantity > 0)
            .OrderBy(x => x.Name)
            .ToList();

        var layoutSettings = layout == null
            ? new FloorPlanLayoutSettingsDto(
                DefaultGridCols,
                DefaultGridRows,
                DefaultCellSizeMeters,
                DefaultLengthMeters,
                DefaultWidthMeters,
                DateTime.UtcNow)
            : new FloorPlanLayoutSettingsDto(
                layout.GridCols,
                layout.GridRows,
                layout.CellSizeMeters,
                layout.LengthMeters ?? Math.Round(layout.GridCols * layout.CellSizeMeters, 2, MidpointRounding.AwayFromZero),
                layout.WidthMeters ?? Math.Round(layout.GridRows * layout.CellSizeMeters, 2, MidpointRounding.AwayFromZero),
                layout.UpdatedAt);

        return new WarehouseFloorPlanDto(
            warehouse.Id,
            warehouse.Code,
            warehouse.Name,
            layoutSettings,
            elementDtos,
            unassignedItems.Count,
            unassignedItems,
            unplacedShelves);
    }
}
