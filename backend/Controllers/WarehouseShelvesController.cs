using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;

namespace ERP.Warehouse.Api.Controllers;

public class UpsertWarehouseShelfRequest
{
    public string Name { get; set; } = string.Empty;
    public string? Code { get; set; }
    public string? Notes { get; set; }
    public string? Zone { get; set; }
    public string? Status { get; set; }
    public int? MaxCapacity { get; set; }
}

public class AssignShelfItemsRequest
{
    public List<Guid> ProductIds { get; set; } = new();
}

public record ApiErrorResponse(bool Success, string ErrorCode, object? Details = null);

[Authorize]
[RequiresPlanFeature(PlanFeatureKeys.ShelvesOrganizer)]
[ApiController]
[Route("api/warehouses/{warehouseIdOrCode}/shelves")]
[Route("api/v1/warehouses/{warehouseIdOrCode}/shelves")]
public class WarehouseShelvesController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly ILogger<WarehouseShelvesController> _logger;
    private readonly IBranchContextService? _branchContext;
    private static volatile bool _schemaEnsured = false;

    public WarehouseShelvesController(
        AppDbContext context,
        ILogger<WarehouseShelvesController> logger,
        IBranchContextService? branchContext = null)
    {
        _context = context;
        _logger = logger;
        _branchContext = branchContext;
    }

    private async Task EnsureShelvesSchemaAsync()
    {
        if (_schemaEnsured) return;
        try
        {
            // Step 1: Create table (no FK to avoid ordering issues)
            await _context.Database.ExecuteSqlRawAsync(@"
                CREATE TABLE IF NOT EXISTS warehouse_shelves (
                    id UUID PRIMARY KEY,
                    tenant_id UUID NULL,
                    warehouse_id UUID NOT NULL,
                    name VARCHAR(150) NOT NULL,
                    code VARCHAR(50) NULL,
                    notes TEXT NULL,
                    max_capacity INT NULL,
                    is_active BOOLEAN NOT NULL DEFAULT TRUE,
                    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                    updated_at TIMESTAMPTZ NULL
                );");
            // Mark as ensured immediately after table creation succeeds
            _schemaEnsured = true;
            try
            {
                await _context.Database.ExecuteSqlRawAsync(@"
                    ALTER TABLE IF EXISTS warehouse_shelves
                        ADD COLUMN IF NOT EXISTS tenant_id UUID NULL,
                        ADD COLUMN IF NOT EXISTS warehouse_id UUID NULL,
                        ADD COLUMN IF NOT EXISTS name VARCHAR(150) NULL,
                        ADD COLUMN IF NOT EXISTS code VARCHAR(50) NULL,
                        ADD COLUMN IF NOT EXISTS notes TEXT NULL,
                        ADD COLUMN IF NOT EXISTS zone VARCHAR(100) NULL,
                        ADD COLUMN IF NOT EXISTS status VARCHAR(30) NULL DEFAULT 'Available',
                        ADD COLUMN IF NOT EXISTS max_capacity INT NULL,
                        ADD COLUMN IF NOT EXISTS is_active BOOLEAN NOT NULL DEFAULT TRUE,
                        ADD COLUMN IF NOT EXISTS created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                        ADD COLUMN IF NOT EXISTS updated_at TIMESTAMPTZ NULL,
                        ADD COLUMN IF NOT EXISTS created_by VARCHAR(150) NULL;");
            }
            catch { }
            try
            {
                await _context.Database.ExecuteSqlRawAsync(@"
                    DO $$
                    DECLARE
                        col_name TEXT;
                    BEGIN
                        FOREACH col_name IN ARRAY ARRAY['code', 'notes', 'max_capacity', 'zone', 'aisle', 'rack', 'level', 'bin_code', 'shelf_type', 'status', 'updated_at', 'created_by']
                        LOOP
                            IF EXISTS (
                                SELECT 1 FROM information_schema.columns
                                WHERE table_name = 'warehouse_shelves'
                                  AND column_name = col_name
                                  AND is_nullable = 'NO'
                            ) THEN
                                EXECUTE format('ALTER TABLE warehouse_shelves ALTER COLUMN %I DROP NOT NULL', col_name);
                            END IF;
                        END LOOP;
                    END $$;");
            }
            catch { }
            try
            {
                await _context.Database.ExecuteSqlRawAsync(
                    "CREATE INDEX IF NOT EXISTS ix_warehouse_shelves_tenant_wh ON warehouse_shelves (tenant_id, warehouse_id);");
                await _context.Database.ExecuteSqlRawAsync("DROP INDEX IF EXISTS ux_warehouse_shelves_tenant_wh_code;");
                await _context.Database.ExecuteSqlRawAsync(@"
                    CREATE UNIQUE INDEX IF NOT EXISTS ux_warehouse_shelves_tenant_wh_code_partial
                        ON warehouse_shelves (tenant_id, warehouse_id, LOWER(code))
                        WHERE code IS NOT NULL AND code <> '' AND is_active = TRUE;");
            }
            catch { }
            try
            {
                await _context.Database.ExecuteSqlRawAsync(
                    "ALTER TABLE IF EXISTS warehouse_stock ADD COLUMN IF NOT EXISTS shelf_id UUID NULL;");
            }
            catch { }
            _schemaEnsured = true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "EnsureShelvesSchemaAsync failed");
        }
    }

    private async Task<Guid?> ResolveTenantIdAsync()
    {
        if (_context.CurrentTenantId.HasValue && _context.CurrentTenantId.Value != Guid.Empty)
        {
            return _context.CurrentTenantId.Value;
        }

        var candidates = new[]
        {
            User.FindFirst("tenant_id")?.Value,
            User.FindFirst("TenantId")?.Value,
            User.FindFirst("tenant_slug")?.Value
        };

        foreach (var raw in candidates)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var value = raw.Trim();
            if (Guid.TryParse(value, out var parsed))
            {
                if (await _context.Tenants.AsNoTracking().AnyAsync(t => t.Id == parsed))
                {
                    return parsed;
                }
                continue;
            }

            var slug = value.ToLowerInvariant();
            var matched = await _context.Tenants
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Slug.ToLower() == slug);
            if (matched != null)
            {
                return matched.Id;
            }
        }

        return null;
    }

    private async Task<ERP.Warehouse.Api.Models.Warehouse?> ResolveWarehouseAsync(string warehouseId, Guid? tenantId)
    {
        var query = _context.Warehouses
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(w => w.IsActive);

        if (tenantId.HasValue)
        {
            query = query.Where(w => w.TenantId == tenantId.Value);
        }
        else if (!_context.IsPlatformSuperAdmin)
        {
            return null;
        }

        if (Guid.TryParse(warehouseId, out var whGuid))
        {
            return await query.FirstOrDefaultAsync(w => w.Id == whGuid);
        }

        var normalizedCode = warehouseId.Trim().ToUpperInvariant();
        return await query.FirstOrDefaultAsync(w => w.Code.ToUpper() == normalizedCode);
    }

    private async Task<bool> CanAccessWarehouseAsync(ERP.Warehouse.Api.Models.Warehouse warehouse, Guid? tenantId)
    {
        if (_branchContext == null) return true;
        var resolvedTenantId = tenantId ?? warehouse.TenantId ?? Guid.Empty;
        if (resolvedTenantId == Guid.Empty) return true;

        var explicitRestriction = await _branchContext.GetExplicitUserWarehouseRestrictionAsync(resolvedTenantId);
        if (explicitRestriction != null)
        {
            return explicitRestriction.Contains(warehouse.Id);
        }

        var access = await _branchContext.ResolveBranchContextAsync(null, requireSingleBranch: false, allowAllBranchesMode: true);
        if (!access.Success) return false;
        if (access.AllBranchesAllowed) return true;

        var isRestrictedStorekeeper = User.IsInRole(nameof(UserRole.Storekeeper));
        var scope = await _branchContext.ResolveAccessibleWarehousesAsync(
            resolvedTenantId,
            access.EffectiveBranchId,
            applyUserWarehouseRestriction: true,
            includeUnlinkedRealWarehouses: !isRestrictedStorekeeper);
        return scope.AccessibleWarehouseIds.Contains(warehouse.Id);
    }

    private static string? NormalizeShelfStatus(string? rawStatus)
    {
        if (string.IsNullOrWhiteSpace(rawStatus)) return "Available";
        var trimmed = rawStatus.Trim();
        if (string.Equals(trimmed, "Available", StringComparison.OrdinalIgnoreCase)) return "Available";
        if (string.Equals(trimmed, "Full", StringComparison.OrdinalIgnoreCase)) return "Full";
        return null;
    }

    private static bool StockMatchesShelf(WarehouseStock ws, WarehouseShelf shelf)
    {
        if (ws.ShelfId == shelf.Id) return true;
        if (ws.ShelfId.HasValue || string.IsNullOrWhiteSpace(ws.ShelfLocation)) return false;
        var loc = ws.ShelfLocation.Trim();
        return (!string.IsNullOrWhiteSpace(shelf.Code) && string.Equals(loc, shelf.Code.Trim(), StringComparison.OrdinalIgnoreCase))
            || string.Equals(loc, shelf.Name.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    [HttpGet]
    public async Task<ActionResult> GetShelves(string warehouseIdOrCode)
    {
        await EnsureShelvesSchemaAsync();
        var tenantId = await ResolveTenantIdAsync();
        var warehouse = await ResolveWarehouseAsync(warehouseIdOrCode, tenantId);

        if (warehouse == null)
        {
            return NotFound(new { errorCode = "ERR_WAREHOUSE_NOT_FOUND" });
        }

        if (!await CanAccessWarehouseAsync(warehouse, tenantId))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { success = false, errorCode = "ERR_WAREHOUSE_ACCESS_DENIED", domain = "INVENTORY" });
        }

        var effectiveTenantId = tenantId ?? warehouse.TenantId;
        var shelves = await _context.WarehouseShelves
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(s => s.WarehouseId == warehouse.Id && s.IsActive && (!effectiveTenantId.HasValue || s.TenantId == effectiveTenantId.Value))
            .OrderBy(s => s.Name)
            .ThenBy(s => s.Id)
            .ToListAsync();

        var stocks = await _context.WarehouseStocks
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(ws => ws.Product)
            .Where(ws => ws.WarehouseId == warehouse.Id && (!effectiveTenantId.HasValue || ws.TenantId == effectiveTenantId.Value))
            .ToListAsync();

        var canViewPrices = ProductsController.HasPriceViewPermission(User);
        var result = shelves.Select(shelf =>
        {
            var matchedStocks = stocks.Where(ws => StockMatchesShelf(ws, shelf)).ToList();

            var items = matchedStocks
                .Where(ws => ws.Product != null)
                .Select(ws => new
                {
                    productId = ws.ProductId,
                    sku = ws.Product!.Sku,
                    name = ws.Product!.Name,
                    barcode = ws.Product!.Barcode ?? string.Empty,
                    quantity = ws.Quantity,
                    sellingPrice = canViewPrices ? ws.Product!.SellingPrice : (decimal?)null,
                    shelfId = shelf.Id
                })
                .OrderBy(i => i.name)
                .ToList();

            return new
            {
                id = shelf.Id,
                warehouseId = shelf.WarehouseId,
                name = shelf.Name,
                code = shelf.Code,
                notes = shelf.Notes,
                zone = shelf.Zone,
                status = NormalizeShelfStatus(shelf.Status) ?? "Available",
                maxCapacity = shelf.MaxCapacity,
                isActive = shelf.IsActive,
                itemCount = items.Count,
                totalQuantity = items.Sum(i => Math.Max(0, i.quantity)),
                topItems = items.Take(3).Select(i => i.name).ToList(),
                items
            };
        }).ToList();

        return Ok(result);
    }

    [HttpPost]
    [HasPermission(Permissions.Inventory.WarehousesManage)]
    public async Task<ActionResult> CreateShelf(string warehouseIdOrCode, [FromBody] UpsertWarehouseShelfRequest? request)
    {
        if (request == null || string.IsNullOrWhiteSpace(request.Name))
        {
            return BadRequest(new ApiErrorResponse(false, "ERR_SHELF_NAME_REQUIRED"));
        }

        try
        {
            await EnsureShelvesSchemaAsync();
            var tenantId = await ResolveTenantIdAsync();
            var warehouse = await ResolveWarehouseAsync(warehouseIdOrCode, tenantId);

            if (warehouse == null)
            {
                return NotFound(new ApiErrorResponse(false, "ERR_WAREHOUSE_NOT_FOUND"));
            }

            if (!await CanAccessWarehouseAsync(warehouse, tenantId))
            {
                return StatusCode(StatusCodes.Status403Forbidden, new ApiErrorResponse(false, "ERR_WAREHOUSE_ACCESS_DENIED"));
            }

            var normalizedCode = string.IsNullOrWhiteSpace(request.Code) ? null : request.Code.Trim();
            var normalizedNotes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
            var normalizedZone = string.IsNullOrWhiteSpace(request.Zone) ? null : request.Zone.Trim();
            var normalizedStatus = NormalizeShelfStatus(request.Status);
            if (normalizedStatus == null)
            {
                return BadRequest(new ApiErrorResponse(false, "ERR_INVALID_SHELF_STATUS"));
            }

            var effectiveTenantId = tenantId ?? warehouse.TenantId;
            if (normalizedCode != null)
            {
                var codeLower = normalizedCode.ToLowerInvariant();
                var duplicateExists = await _context.WarehouseShelves
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .AnyAsync(s =>
                        s.WarehouseId == warehouse.Id &&
                        s.IsActive &&
                        (!effectiveTenantId.HasValue || s.TenantId == effectiveTenantId.Value) &&
                        s.Code != null &&
                        s.Code.ToLower() == codeLower);

                if (duplicateExists)
                {
                    return Conflict(new ApiErrorResponse(false, "ERR_SHELF_CODE_ALREADY_EXISTS"));
                }
            }

            var nowUtc = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Utc);
            await using var tx = await _context.Database.BeginTransactionAsync();

            var shelf = new WarehouseShelf
            {
                Id = Guid.NewGuid(),
                TenantId = effectiveTenantId,
                WarehouseId = warehouse.Id,
                Name = request.Name.Trim(),
                Code = normalizedCode,
                Notes = normalizedNotes,
                Zone = normalizedZone,
                Status = normalizedStatus,
                MaxCapacity = request.MaxCapacity,
                IsActive = true,
                CreatedAt = nowUtc,
                UpdatedAt = nowUtc
            };

            _context.WarehouseShelves.Add(shelf);

            var floorLayout = await _context.WarehouseFloorLayouts
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(l =>
                    l.WarehouseId == warehouse.Id &&
                    (!effectiveTenantId.HasValue || l.TenantId == effectiveTenantId.Value));

            if (floorLayout == null)
            {
                floorLayout = new WarehouseFloorLayout
                {
                    Id = Guid.NewGuid(),
                    TenantId = effectiveTenantId,
                    WarehouseId = warehouse.Id,
                    GridCols = 24,
                    GridRows = 16,
                    CellSizeMeters = 0.50m,
                    LengthMeters = 12.00m,
                    WidthMeters = 8.00m,
                    UpdatedAt = nowUtc
                };
                _context.WarehouseFloorLayouts.Add(floorLayout);
            }

            var existingElements = await _context.WarehouseFloorElements
                .IgnoreQueryFilters()
                .Where(e =>
                    e.WarehouseId == warehouse.Id &&
                    e.IsActive &&
                    (!effectiveTenantId.HasValue || e.TenantId == effectiveTenantId.Value))
                .ToListAsync();

            var matchedEl = existingElements.FirstOrDefault(el => WarehouseFloorPlanService.ElementMatchesShelf(el, shelf));
            if (matchedEl == null)
            {
                var freePos = WarehouseFloorPlanService.FindFreeGridPosition(3, 2, floorLayout.GridCols, floorLayout.GridRows, existingElements);
                if (freePos.HasValue)
                {
                    var elCode = (normalizedCode ?? shelf.Name).Trim().ToUpperInvariant();
                    if (elCode.Length > 50) elCode = elCode[..50];
                    _context.WarehouseFloorElements.Add(new WarehouseFloorElement
                    {
                        Id = Guid.NewGuid(),
                        TenantId = effectiveTenantId,
                        WarehouseId = warehouse.Id,
                        ElementType = "RACK",
                        Code = elCode,
                        Label = shelf.Name,
                        ZoneName = shelf.Zone,
                        PosX = freePos.Value.PosX,
                        PosY = freePos.Value.PosY,
                        WidthCells = Math.Min(3, floorLayout.GridCols - freePos.Value.PosX),
                        HeightCells = Math.Min(2, floorLayout.GridRows - freePos.Value.PosY),
                        Rotation = 0,
                        LevelsCount = 4,
                        IsActive = true,
                        CreatedAt = nowUtc,
                        UpdatedAt = nowUtc
                    });
                }
            }

            await _context.SaveChangesAsync();
            await tx.CommitAsync();

            return Ok(new
            {
                id = shelf.Id,
                warehouseId = shelf.WarehouseId,
                name = shelf.Name,
                code = shelf.Code,
                notes = shelf.Notes,
                zone = shelf.Zone,
                status = shelf.Status,
                maxCapacity = shelf.MaxCapacity,
                isActive = shelf.IsActive,
                itemCount = 0,
                totalQuantity = 0,
                topItems = Array.Empty<string>(),
                items = Array.Empty<object>()
            });
        }
        catch (DbUpdateException dbEx)
        {
            var baseEx = dbEx.GetBaseException();
            var pgEx = baseEx as PostgresException ?? dbEx.InnerException as PostgresException;
            _logger.LogError(dbEx,
                "CreateShelf DbUpdateException for warehouse {WarehouseIdOrCode} (SqlState={SqlState}, Column={ColumnName}, Constraint={ConstraintName})",
                warehouseIdOrCode, pgEx?.SqlState, pgEx?.ColumnName, pgEx?.ConstraintName);

            if (pgEx?.SqlState == "23505")
            {
                return Conflict(new ApiErrorResponse(false, "ERR_SHELF_CODE_ALREADY_EXISTS", new
                {
                    ExceptionType = baseEx.GetType().Name,
                    SqlState = pgEx.SqlState,
                    ColumnName = pgEx.ColumnName,
                    ConstraintName = pgEx.ConstraintName
                }));
            }

            return StatusCode(500, new ApiErrorResponse(false, "ERR_SHELF_SAVE_FAILED", new
            {
                ExceptionType = baseEx.GetType().Name,
                SqlState = pgEx?.SqlState,
                ColumnName = pgEx?.ColumnName,
                ConstraintName = pgEx?.ConstraintName
            }));
        }
        catch (Exception ex)
        {
            var baseEx = ex.GetBaseException();
            var pgEx = baseEx as PostgresException ?? ex.InnerException as PostgresException;
            _logger.LogError(ex, "CreateShelf failed for warehouse {WarehouseIdOrCode}", warehouseIdOrCode);
            return StatusCode(500, new ApiErrorResponse(false, "ERR_SHELF_SAVE_FAILED", new
            {
                ExceptionType = baseEx.GetType().Name,
                SqlState = pgEx?.SqlState,
                ColumnName = pgEx?.ColumnName,
                ConstraintName = pgEx?.ConstraintName
            }));
        }
    }

    [HttpPut("{shelfId:guid}")]
    [HasPermission(Permissions.Inventory.WarehousesManage)]
    public async Task<ActionResult> UpdateShelf(string warehouseIdOrCode, Guid shelfId, [FromBody] UpsertWarehouseShelfRequest? request)
    {
        if (request == null || string.IsNullOrWhiteSpace(request.Name))
        {
            return BadRequest(new ApiErrorResponse(false, "ERR_SHELF_NAME_REQUIRED"));
        }

        try
        {
            await EnsureShelvesSchemaAsync();
            var tenantId = await ResolveTenantIdAsync();
            var warehouse = await ResolveWarehouseAsync(warehouseIdOrCode, tenantId);
            if (warehouse == null)
            {
                return NotFound(new ApiErrorResponse(false, "ERR_WAREHOUSE_NOT_FOUND"));
            }

            if (!await CanAccessWarehouseAsync(warehouse, tenantId))
            {
                return StatusCode(StatusCodes.Status403Forbidden, new ApiErrorResponse(false, "ERR_WAREHOUSE_ACCESS_DENIED"));
            }

            var effectiveTenantId = tenantId ?? warehouse.TenantId;
            var shelf = await _context.WarehouseShelves
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(s =>
                    s.Id == shelfId &&
                    s.WarehouseId == warehouse.Id &&
                    s.IsActive &&
                    (!effectiveTenantId.HasValue || s.TenantId == effectiveTenantId.Value));

            if (shelf == null)
            {
                return NotFound(new ApiErrorResponse(false, "ERR_SHELF_NOT_FOUND"));
            }

            var normalizedCode = string.IsNullOrWhiteSpace(request.Code) ? null : request.Code.Trim();
            var normalizedNotes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
            var normalizedZone = string.IsNullOrWhiteSpace(request.Zone) ? null : request.Zone.Trim();
            var normalizedStatus = NormalizeShelfStatus(request.Status);
            if (normalizedStatus == null)
            {
                return BadRequest(new ApiErrorResponse(false, "ERR_INVALID_SHELF_STATUS"));
            }

            if (normalizedCode != null)
            {
                var codeLower = normalizedCode.ToLowerInvariant();
                var duplicateExists = await _context.WarehouseShelves
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .AnyAsync(s =>
                        s.Id != shelf.Id &&
                        s.WarehouseId == warehouse.Id &&
                        s.IsActive &&
                        (!effectiveTenantId.HasValue || s.TenantId == effectiveTenantId.Value) &&
                        s.Code != null &&
                        s.Code.ToLower() == codeLower);

                if (duplicateExists)
                {
                    return Conflict(new ApiErrorResponse(false, "ERR_SHELF_CODE_ALREADY_EXISTS"));
                }
            }

            var nowUtc = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Utc);
            await using var tx = await _context.Database.BeginTransactionAsync();

            var activeElements = await _context.WarehouseFloorElements
                .IgnoreQueryFilters()
                .Where(e =>
                    e.WarehouseId == warehouse.Id &&
                    e.IsActive &&
                    (!effectiveTenantId.HasValue || e.TenantId == effectiveTenantId.Value))
                .ToListAsync();
            var matchedEl = activeElements.FirstOrDefault(e => WarehouseFloorPlanService.ElementMatchesShelf(e, shelf));

            shelf.Name = request.Name.Trim();
            shelf.Code = normalizedCode;
            shelf.Notes = normalizedNotes;
            shelf.Zone = normalizedZone;
            shelf.Status = normalizedStatus;
            shelf.MaxCapacity = request.MaxCapacity;
            shelf.UpdatedAt = nowUtc;

            if (matchedEl != null)
            {
                var nextElCode = (normalizedCode ?? shelf.Name).Trim().ToUpperInvariant();
                if (nextElCode.Length > 50) nextElCode = nextElCode[..50];
                matchedEl.Code = nextElCode;
                matchedEl.Label = shelf.Name;
                matchedEl.ZoneName = shelf.Zone;
                matchedEl.UpdatedAt = nowUtc;
            }

            await _context.SaveChangesAsync();
            await tx.CommitAsync();

            return Ok(new
            {
                id = shelf.Id,
                warehouseId = shelf.WarehouseId,
                name = shelf.Name,
                code = shelf.Code,
                notes = shelf.Notes,
                zone = shelf.Zone,
                status = shelf.Status,
                maxCapacity = shelf.MaxCapacity,
                isActive = shelf.IsActive
            });
        }
        catch (DbUpdateException dbEx)
        {
            var baseEx = dbEx.GetBaseException();
            var pgEx = baseEx as PostgresException ?? dbEx.InnerException as PostgresException;
            _logger.LogError(dbEx,
                "UpdateShelf DbUpdateException for warehouse {WarehouseIdOrCode} (SqlState={SqlState}, Column={ColumnName}, Constraint={ConstraintName})",
                warehouseIdOrCode, pgEx?.SqlState, pgEx?.ColumnName, pgEx?.ConstraintName);

            if (pgEx?.SqlState == "23505")
            {
                return Conflict(new ApiErrorResponse(false, "ERR_SHELF_CODE_ALREADY_EXISTS", new
                {
                    ExceptionType = baseEx.GetType().Name,
                    SqlState = pgEx.SqlState,
                    ColumnName = pgEx.ColumnName,
                    ConstraintName = pgEx.ConstraintName
                }));
            }

            return StatusCode(500, new ApiErrorResponse(false, "ERR_SHELF_SAVE_FAILED", new
            {
                ExceptionType = baseEx.GetType().Name,
                SqlState = pgEx?.SqlState,
                ColumnName = pgEx?.ColumnName,
                ConstraintName = pgEx?.ConstraintName
            }));
        }
        catch (Exception ex)
        {
            var baseEx = ex.GetBaseException();
            var pgEx = baseEx as PostgresException ?? ex.InnerException as PostgresException;
            _logger.LogError(ex, "UpdateShelf failed for warehouse {WarehouseIdOrCode}", warehouseIdOrCode);
            return StatusCode(500, new ApiErrorResponse(false, "ERR_SHELF_SAVE_FAILED", new
            {
                ExceptionType = baseEx.GetType().Name,
                SqlState = pgEx?.SqlState,
                ColumnName = pgEx?.ColumnName,
                ConstraintName = pgEx?.ConstraintName
            }));
        }
    }

    [HttpPost("{shelfId:guid}/assign-items")]
    [HasPermission(Permissions.Inventory.WarehousesManage)]
    public async Task<ActionResult> AssignItemsToShelf(string warehouseIdOrCode, Guid shelfId, [FromBody] AssignShelfItemsRequest? request)
    {
        var distinctProductIds = (request?.ProductIds ?? new List<Guid>())
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToList();

        if (distinctProductIds.Count == 0)
        {
            return BadRequest(new { success = false, errorCode = "ERR_INVALID_PAYLOAD" });
        }

        await EnsureShelvesSchemaAsync();
        var tenantId = await ResolveTenantIdAsync();
        var warehouse = await ResolveWarehouseAsync(warehouseIdOrCode, tenantId);
        if (warehouse == null)
        {
            return NotFound(new { success = false, errorCode = "ERR_WAREHOUSE_NOT_FOUND" });
        }

        if (!await CanAccessWarehouseAsync(warehouse, tenantId))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new ApiErrorResponse(false, "ERR_WAREHOUSE_ACCESS_DENIED"));
        }

        var effectiveTenantId = tenantId ?? warehouse.TenantId;
        var shelf = await _context.WarehouseShelves
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(s =>
                s.Id == shelfId &&
                s.WarehouseId == warehouse.Id &&
                s.IsActive &&
                (!effectiveTenantId.HasValue || s.TenantId == effectiveTenantId.Value));

        if (shelf == null)
        {
            return NotFound(new { errorCode = "ERR_SHELF_NOT_FOUND" });
        }

        var shelfLabel = string.IsNullOrWhiteSpace(shelf.Code) ? shelf.Name : shelf.Code;

        await using var tx = await _context.Database.BeginTransactionAsync();
        try
        {
            var existingStocks = await _context.WarehouseStocks
                .IgnoreQueryFilters()
                .Where(ws =>
                    ws.WarehouseId == warehouse.Id &&
                    distinctProductIds.Contains(ws.ProductId) &&
                    (!effectiveTenantId.HasValue || ws.TenantId == effectiveTenantId.Value))
                .ToListAsync();

            var existingProductIds = existingStocks.Select(ws => ws.ProductId).ToHashSet();
            foreach (var stock in existingStocks)
            {
                stock.ShelfId = shelf.Id;
                stock.ShelfLocation = shelfLabel;
                stock.LastCountedAt = DateTime.UtcNow;
            }

            var missingIds = distinctProductIds.Where(id => !existingProductIds.Contains(id)).ToList();
            if (missingIds.Count > 0)
            {
                var validProducts = await _context.Products
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(p => missingIds.Contains(p.Id) && (!effectiveTenantId.HasValue || p.TenantId == effectiveTenantId.Value))
                    .Select(p => p.Id)
                    .ToListAsync();

                foreach (var productId in validProducts)
                {
                    _context.WarehouseStocks.Add(new WarehouseStock
                    {
                        TenantId = effectiveTenantId ?? shelf.TenantId,
                        WarehouseId = warehouse.Id,
                        ProductId = productId,
                        Quantity = 0,
                        ReservedQuantity = 0,
                        ShelfId = shelf.Id,
                        ShelfLocation = shelfLabel,
                        LastCountedAt = DateTime.UtcNow
                    });
                }
            }

            await _context.SaveChangesAsync();
            await tx.CommitAsync();

            return Ok(new
            {
                success = true,
                shelfId = shelf.Id,
                shelfName = shelf.Name,
                assignedCount = distinctProductIds.Count
            });
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync();
            _logger.LogError(ex, "AssignItemsToShelf failed for warehouse {WarehouseIdOrCode} and shelf {ShelfId}", warehouseIdOrCode, shelfId);
            return StatusCode(500, new { errorCode = "ERR_SHELF_ASSIGN_FAILED" });
        }
    }

    [HttpPost("{shelfId:guid}/unassign-items")]
    [HasPermission(Permissions.Inventory.WarehousesManage)]
    public async Task<ActionResult> UnassignItemsFromShelf(string warehouseIdOrCode, Guid shelfId, [FromBody] AssignShelfItemsRequest? request)
    {
        var distinctProductIds = (request?.ProductIds ?? new List<Guid>())
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToList();

        if (distinctProductIds.Count == 0)
        {
            return BadRequest(new ApiErrorResponse(false, "ERR_INVALID_PAYLOAD"));
        }

        await EnsureShelvesSchemaAsync();
        var tenantId = await ResolveTenantIdAsync();
        var warehouse = await ResolveWarehouseAsync(warehouseIdOrCode, tenantId);
        if (warehouse == null)
        {
            return NotFound(new ApiErrorResponse(false, "ERR_WAREHOUSE_NOT_FOUND"));
        }

        if (!await CanAccessWarehouseAsync(warehouse, tenantId))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new ApiErrorResponse(false, "ERR_WAREHOUSE_ACCESS_DENIED"));
        }

        var effectiveTenantId = tenantId ?? warehouse.TenantId;
        var shelf = await _context.WarehouseShelves
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(s =>
                s.Id == shelfId &&
                s.WarehouseId == warehouse.Id &&
                s.IsActive &&
                (!effectiveTenantId.HasValue || s.TenantId == effectiveTenantId.Value));

        if (shelf == null)
        {
            return NotFound(new ApiErrorResponse(false, "ERR_SHELF_NOT_FOUND"));
        }

        await using var tx = await _context.Database.BeginTransactionAsync();
        try
        {
            var candidateStocks = await _context.WarehouseStocks
                .IgnoreQueryFilters()
                .Where(ws =>
                    ws.WarehouseId == warehouse.Id &&
                    distinctProductIds.Contains(ws.ProductId) &&
                    (!effectiveTenantId.HasValue || ws.TenantId == effectiveTenantId.Value))
                .ToListAsync();

            var matchedStocks = candidateStocks.Where(ws => StockMatchesShelf(ws, shelf)).ToList();

            var nowUtc = DateTime.UtcNow;
            foreach (var stock in matchedStocks)
            {
                stock.ShelfId = null;
                stock.ShelfLocation = null;
                stock.LastCountedAt = nowUtc;
            }

            await _context.SaveChangesAsync();
            await tx.CommitAsync();

            return Ok(new
            {
                success = true,
                shelfId = shelf.Id,
                unassignedCount = matchedStocks.Count
            });
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync();
            _logger.LogError(ex, "UnassignItemsFromShelf failed for warehouse {WarehouseIdOrCode} and shelf {ShelfId}", warehouseIdOrCode, shelfId);
            return StatusCode(500, new ApiErrorResponse(false, "ERR_SHELF_UNASSIGN_FAILED"));
        }
    }

    [HttpDelete("{shelfId:guid}")]
    [HasPermission(Permissions.Inventory.WarehousesManage)]
    public async Task<ActionResult> DeleteShelf(string warehouseIdOrCode, Guid shelfId)
    {
        await EnsureShelvesSchemaAsync();
        var tenantId = await ResolveTenantIdAsync();
        var warehouse = await ResolveWarehouseAsync(warehouseIdOrCode, tenantId);
        if (warehouse == null)
        {
            return NotFound(new ApiErrorResponse(false, "ERR_WAREHOUSE_NOT_FOUND"));
        }

        if (!await CanAccessWarehouseAsync(warehouse, tenantId))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new ApiErrorResponse(false, "ERR_WAREHOUSE_ACCESS_DENIED"));
        }

        var effectiveTenantId = tenantId ?? warehouse.TenantId;
        var shelf = await _context.WarehouseShelves
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(s =>
                s.Id == shelfId &&
                s.WarehouseId == warehouse.Id &&
                s.IsActive &&
                (!effectiveTenantId.HasValue || s.TenantId == effectiveTenantId.Value));

        if (shelf == null)
        {
            return NotFound(new ApiErrorResponse(false, "ERR_SHELF_NOT_FOUND"));
        }

        var warehouseStocks = await _context.WarehouseStocks
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(ws => ws.Product)
            .Where(ws => ws.WarehouseId == warehouse.Id && (!effectiveTenantId.HasValue || ws.TenantId == effectiveTenantId.Value))
            .ToListAsync();

        var hasAssignedItems = warehouseStocks.Any(ws => ws.Product != null && StockMatchesShelf(ws, shelf));

        if (hasAssignedItems)
        {
            return Conflict(new ApiErrorResponse(false, "ERR_SHELF_NOT_EMPTY"));
        }

        var activeElements = await _context.WarehouseFloorElements
            .IgnoreQueryFilters()
            .Where(e =>
                e.WarehouseId == warehouse.Id &&
                e.IsActive &&
                (!effectiveTenantId.HasValue || e.TenantId == effectiveTenantId.Value))
            .ToListAsync();
        var matchedEl = activeElements.FirstOrDefault(e => WarehouseFloorPlanService.ElementMatchesShelf(e, shelf));
        if (matchedEl != null)
        {
            var hasBinStock = await _context.WarehouseFloorBinAllocations
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(b =>
                    b.WarehouseId == warehouse.Id &&
                    b.ElementId == matchedEl.Id &&
                    b.Quantity > 0 &&
                    (!effectiveTenantId.HasValue || b.TenantId == effectiveTenantId.Value));
            if (hasBinStock)
            {
                return Conflict(new ApiErrorResponse(false, "ERR_SHELF_NOT_EMPTY"));
            }
        }

        var nowUtc = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Utc);
        await using var tx = await _context.Database.BeginTransactionAsync();
        shelf.IsActive = false;
        shelf.UpdatedAt = nowUtc;
        if (matchedEl != null)
        {
            matchedEl.IsActive = false;
            matchedEl.UpdatedAt = nowUtc;
        }
        await _context.SaveChangesAsync();
        await tx.CommitAsync();

        return Ok(new { success = true, shelfId = shelf.Id });
    }
}
