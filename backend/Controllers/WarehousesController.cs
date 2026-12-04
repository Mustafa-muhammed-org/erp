using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;

namespace ERP.Warehouse.Api.Controllers;

public class UpsertWarehouseRequest
{
    public string? Code { get; set; }
    public string? Name { get; set; }
    public string? Location { get; set; }
    public string? Manager { get; set; }
    public string? Phone { get; set; }
    public string? StorageType { get; set; }
    public string? Type { get; set; }
    public decimal? Capacity { get; set; }
    public Guid? BranchId { get; set; }
    public List<Guid>? LinkedBranchIds { get; set; }
}

public sealed record CreateWarehouseRequestDto(
    string Name,
    string? Code = null,
    string? Location = null,
    string? ManagerName = null,
    string? ContactPhone = null,
    string? StorageType = null,
    string? Type = null,
    decimal? TotalCapacity = null,
    Guid? BranchId = null,
    List<Guid>? LinkedBranchIds = null);

public sealed record SetWarehouseBranchesRequestDto(List<Guid> BranchIds);

[Authorize]
[ApiController]
[Route("api/v1/[controller]")]
[Route("api/[controller]")]
public class WarehousesController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly ITenantPlanService _planService;
    private readonly IAuditLogService _auditLogService;
    private readonly ITenantSequenceGenerator _sequenceGenerator;
    private readonly IBranchContextService _branchContext;
    private readonly IRealtimeEventPublisher? _realtimePublisher;

    public WarehousesController(
        AppDbContext context,
        ITenantPlanService planService,
        IAuditLogService auditLogService,
        ITenantSequenceGenerator sequenceGenerator,
        IBranchContextService branchContext,
        IRealtimeEventPublisher? realtimePublisher = null)
    {
        _context = context;
        _planService = planService;
        _auditLogService = auditLogService;
        _sequenceGenerator = sequenceGenerator;
        _branchContext = branchContext;
        _realtimePublisher = realtimePublisher;
    }

    /// <summary>
    /// GET /api/v1/warehouses
    /// Returns warehouses scoped to the authenticated tenant and active branch context.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<IEnumerable<object>>> GetWarehouses(
        [FromQuery] Guid? branchId = null,
        [FromQuery] bool allBranches = false,
        [FromQuery] bool includeRealWarehouses = false)
    {
        var branchAccess = await _branchContext.ResolveBranchContextAsync(
            allBranches ? null : branchId,
            requireSingleBranch: false,
            allowAllBranchesMode: true);
        if (!branchAccess.Success)
        {
            return StatusCode(branchAccess.HttpStatusCode, new
            {
                success = false,
                errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                domain = branchAccess.Domain ?? "BRANCH"
            });
        }

        if (allBranches && !branchAccess.AllBranchesAllowed)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                errorCode = "ERR_BRANCH_ACCESS_DENIED",
                domain = "BRANCH"
            });
        }

        var resolvedTenantId = branchAccess.TenantId;
        var query = _context.Warehouses
            .AsNoTracking()
            .Where(w => w.TenantId == resolvedTenantId && w.IsActive);

        var explicitRestriction = await _branchContext.GetExplicitUserWarehouseRestrictionAsync(resolvedTenantId);
        if (explicitRestriction != null)
        {
            query = query.Where(w => explicitRestriction.Contains(w.Id));
        }
        else if (!allBranches)
        {
            if (branchAccess.EffectiveBranchId.HasValue)
            {
                var isStorekeeper = User.IsInRole(nameof(UserRole.Storekeeper));
                var includeUnlinked = includeRealWarehouses || !isStorekeeper;
                var scope = await _branchContext.ResolveAccessibleWarehousesAsync(
                    resolvedTenantId,
                    branchAccess.EffectiveBranchId.Value,
                    applyUserWarehouseRestriction: true,
                    includeUnlinkedRealWarehouses: includeUnlinked);
                var accessibleIds = scope.AccessibleWarehouseIds;
                if (includeRealWarehouses)
                {
                    query = query.Where(w =>
                        accessibleIds.Contains(w.Id) ||
                        (!w.IsStoreInternal && w.LocationType != WarehouseLocationType.StoreInternal));
                }
                else
                {
                    query = query.Where(w => accessibleIds.Contains(w.Id));
                }
            }
            else if (!branchAccess.AllBranchesAllowed)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new
                {
                    success = false,
                    errorCode = "ERR_BRANCH_ACCESS_DENIED",
                    domain = "BRANCH"
                });
            }
        }

        var warehouseEntities = await query
            .OrderByDescending(w => w.IsStoreInternal || w.LocationType == WarehouseLocationType.StoreInternal)
            .ThenBy(w => w.Code)
            .ToListAsync();

        var warehouseIds = warehouseEntities.Select(w => w.Id).ToList();
        var stockRows = warehouseIds.Count > 0
            ? await _context.WarehouseStocks
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(ws => warehouseIds.Contains(ws.WarehouseId) && (ws.TenantId == resolvedTenantId || ws.TenantId == null))
                .Select(ws => new { ws.WarehouseId, ws.Quantity, ws.ShelfLocation })
                .ToListAsync()
            : new();

        var stockStats = stockRows
            .GroupBy(ws => ws.WarehouseId)
            .ToDictionary(
                g => g.Key,
                g => new
                {
                    Occupied = g.Sum(ws => ws.Quantity),
                    ItemsCount = g.Count(ws => ws.Quantity > 0),
                    RacksCount = g
                        .Where(ws => !string.IsNullOrWhiteSpace(ws.ShelfLocation))
                        .Select(ws => ws.ShelfLocation!.Trim().ToUpperInvariant())
                        .Distinct()
                        .Count()
                });

        var branchNames = await _context.Branches
            .AsNoTracking()
            .Where(b => b.TenantId == resolvedTenantId)
            .ToDictionaryAsync(b => b.Id, b => b.Name);

        var linkRows = warehouseIds.Count > 0
            ? await _context.BranchWarehouseLinks
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(l => l.TenantId == resolvedTenantId && warehouseIds.Contains(l.WarehouseId))
                .Select(l => new { l.WarehouseId, l.BranchId })
                .ToListAsync()
            : new();
        var linkedBranchesByWh = linkRows
            .GroupBy(x => x.WarehouseId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.BranchId).Distinct().ToList());

        var tenantStaff = await _context.Users
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(u => u.TenantId == resolvedTenantId && u.IsActive && (u.Role == UserRole.Storekeeper || u.Role == UserRole.BranchManager))
            .Select(u => new { u.Id, u.FullName, u.Role, u.BranchId, u.DefaultWarehouseId })
            .ToListAsync();

        var staffById = tenantStaff.ToDictionary(u => u.Id);
        var userWarehouseLinks = warehouseIds.Count > 0
            ? await _context.UserWarehouses
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(uw => uw.TenantId == resolvedTenantId && warehouseIds.Contains(uw.WarehouseId))
                .Select(uw => new { uw.WarehouseId, uw.UserId })
                .ToListAsync()
            : new();
        var userBranchLinks = await _context.UserBranches
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(ub => ub.TenantId == resolvedTenantId)
            .Select(ub => new { ub.BranchId, ub.UserId })
            .ToListAsync();

        string? ResolveAssignedManagerName(ERP.Warehouse.Api.Models.Warehouse w)
        {
            if (!string.IsNullOrWhiteSpace(w.ManagerName)) return w.ManagerName;

            var whStaff = userWarehouseLinks
                .Where(uw => uw.WarehouseId == w.Id && staffById.ContainsKey(uw.UserId))
                .Select(uw => staffById[uw.UserId])
                .OrderByDescending(u => u.Role == UserRole.Storekeeper)
                .ThenBy(u => u.FullName)
                .ToList();
            if (whStaff.Count > 0)
            {
                return string.Join("، ", whStaff.Select(u => u.FullName).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct());
            }

            var directMatch = tenantStaff
                .Where(u =>
                    string.Equals(u.BranchId, w.Id.ToString(), StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(u.DefaultWarehouseId, w.Id.ToString(), StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(u.DefaultWarehouseId, w.Code, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(u => u.Role == UserRole.Storekeeper)
                .FirstOrDefault();
            if (directMatch != null && !string.IsNullOrWhiteSpace(directMatch.FullName))
            {
                return directMatch.FullName;
            }

            var ownerBranch = w.OwnerBranchId ?? w.BranchId;
            if (ownerBranch.HasValue)
            {
                var brStaff = userBranchLinks
                    .Where(ub => ub.BranchId == ownerBranch.Value && staffById.ContainsKey(ub.UserId))
                    .Select(ub => staffById[ub.UserId])
                    .OrderByDescending(u => u.Role == UserRole.Storekeeper)
                    .FirstOrDefault();
                if (brStaff != null && !string.IsNullOrWhiteSpace(brStaff.FullName))
                {
                    return brStaff.FullName;
                }
            }

            return null;
        }

        var warehouses = warehouseEntities.Select(w =>
        {
            stockStats.TryGetValue(w.Id, out var stats);
            linkedBranchesByWh.TryGetValue(w.Id, out var linkedBranchIds);
            var isInternal = w.IsStoreInternal || w.LocationType == WarehouseLocationType.StoreInternal;
            return new
            {
                id = w.Id.ToString(),
                branchId = w.OwnerBranchId ?? w.BranchId,
                branchName = (w.OwnerBranchId ?? w.BranchId).HasValue
                    ? branchNames.GetValueOrDefault((w.OwnerBranchId ?? w.BranchId)!.Value, string.Empty)
                    : string.Empty,
                isStoreInternal = isInternal,
                locationType = isInternal ? nameof(WarehouseLocationType.StoreInternal) : nameof(WarehouseLocationType.RealWarehouse),
                ownerBranchId = w.OwnerBranchId,
                ownerBranchName = w.OwnerBranchId.HasValue ? branchNames.GetValueOrDefault(w.OwnerBranchId.Value, string.Empty) : string.Empty,
                linkedBranchIds = linkedBranchIds ?? new List<Guid>(),
                type = w.Type,
                code = w.Code,
                name = w.Name,
                nameAr = w.Name,
                nameEn = w.Name,
                location = w.Location,
                manager = ResolveAssignedManagerName(w),
                phone = w.ContactPhone,
                storageType = WarehouseStorageTypes.Normalize(w.StorageType),
                totalCapacity = w.TotalCapacity,
                occupied = stats?.Occupied ?? 0,
                itemsCount = stats?.ItemsCount ?? 0,
                racksCount = stats?.RacksCount ?? 0,
                isActive = w.IsActive
            };
        }).ToList();

        return Ok(warehouses);
    }

    /// <summary>
    /// GET /api/v1/warehouses/{id}
    /// Returns single warehouse details scoped to tenant.
    /// </summary>
    [HttpGet("{id}")]
    public async Task<ActionResult<object>> GetWarehouseById(string id)
    {
        var tenantIdClaim = User.FindFirst("tenant_id")?.Value;
        Guid? tenantGuid = null;
        if (!string.IsNullOrEmpty(tenantIdClaim) && Guid.TryParse(tenantIdClaim, out var parsedGuid))
        {
            tenantGuid = parsedGuid;
        }

        var query = _context.Warehouses.AsQueryable();
        if (tenantGuid.HasValue)
        {
            query = query.Where(w => w.TenantId == tenantGuid.Value);
        }

        ERP.Warehouse.Api.Models.Warehouse? warehouse = null;
        if (Guid.TryParse(id, out var whGuid))
        {
            warehouse = await query.FirstOrDefaultAsync(w => w.Id == whGuid);
        }
        else
        {
            warehouse = await query.FirstOrDefaultAsync(w => w.Code == id);
        }

        if (warehouse == null)
        {
            return NotFound(new { message = "المستودع غير موجود أو لا ينتمي للمنشأة الحالية" });
        }

        var access = await _branchContext.ResolveBranchContextAsync(null, requireSingleBranch: false, allowAllBranchesMode: true);
        if (!access.Success)
        {
            return StatusCode(access.HttpStatusCode, new
            {
                success = false,
                errorCode = access.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                domain = access.Domain ?? "BRANCH"
            });
        }

        if (!access.AllBranchesAllowed)
        {
            var scope = await _branchContext.ResolveAccessibleWarehousesAsync(access.TenantId, access.EffectiveBranchId);
            if (!scope.AccessibleWarehouseIds.Contains(warehouse.Id))
            {
                return StatusCode(StatusCodes.Status403Forbidden, new
                {
                    success = false,
                    errorCode = "ERR_WAREHOUSE_ACCESS_DENIED",
                    domain = "INVENTORY"
                });
            }
        }

        var isInternalById = warehouse.IsStoreInternal || warehouse.LocationType == WarehouseLocationType.StoreInternal;
        return Ok(new
        {
            id = warehouse.Id.ToString(),
            branchId = warehouse.OwnerBranchId ?? warehouse.BranchId,
            isStoreInternal = isInternalById,
            locationType = isInternalById ? nameof(WarehouseLocationType.StoreInternal) : nameof(WarehouseLocationType.RealWarehouse),
            ownerBranchId = warehouse.OwnerBranchId,
            code = warehouse.Code,
            name = warehouse.Name,
            nameAr = warehouse.Name,
            nameEn = warehouse.Name,
            location = warehouse.Location,
            manager = warehouse.ManagerName,
            phone = warehouse.ContactPhone,
            storageType = WarehouseStorageTypes.Normalize(warehouse.StorageType),
            totalCapacity = warehouse.TotalCapacity,
            isActive = warehouse.IsActive
        });
    }

    /// <summary>
    /// GET /api/warehouses/{id}/inventory
    /// Returns strictly isolated WarehouseStock items and real shelf assignments for a specific warehouseId and tenant.
    /// Never falls back to global tenant stock or another warehouse.
    /// </summary>
    [HttpGet("{id}/inventory")]
    [HasPermission(Permissions.Inventory.ItemsView)]
    public async Task<ActionResult<IEnumerable<object>>> GetWarehouseInventory(string id, [FromQuery] bool includeZero = false)
    {
        var access = await _branchContext.ResolveBranchContextAsync(null, requireSingleBranch: false, allowAllBranchesMode: true);
        if (!access.Success)
        {
            return StatusCode(access.HttpStatusCode, new
            {
                success = false,
                errorCode = access.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                domain = access.Domain ?? "BRANCH"
            });
        }

        var tenantId = access.TenantId;
        var whQuery = _context.Warehouses
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(w => w.TenantId == tenantId && w.IsActive);

        ERP.Warehouse.Api.Models.Warehouse? warehouse = Guid.TryParse(id, out var whGuid)
            ? await whQuery.FirstOrDefaultAsync(w => w.Id == whGuid)
            : await whQuery.FirstOrDefaultAsync(w => w.Code == id);

        if (warehouse == null)
        {
            return NotFound(new
            {
                success = false,
                errorCode = "ERR_WAREHOUSE_NOT_FOUND",
                domain = "INVENTORY"
            });
        }

        var isRestrictedStorekeeper = !access.AllBranchesAllowed && User.IsInRole(nameof(UserRole.Storekeeper));
        var scope = await _branchContext.ResolveAccessibleWarehousesAsync(
            tenantId,
            access.EffectiveBranchId,
            applyUserWarehouseRestriction: true,
            includeUnlinkedRealWarehouses: !isRestrictedStorekeeper);

        if (!scope.AccessibleWarehouseIds.Contains(warehouse.Id))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                errorCode = "ERR_WAREHOUSE_ACCESS_DENIED",
                domain = "INVENTORY"
            });
        }

        var canViewCost = ProductsController.HasCostPricePermission(User);
        var canViewPrices = ProductsController.HasPriceViewPermission(User);

        var stockQuery = _context.WarehouseStocks
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(ws => ws.Product)
                .ThenInclude(p => p!.Category)
            .Include(ws => ws.Shelf)
            .Where(ws => ws.WarehouseId == warehouse.Id
                      && (ws.TenantId == tenantId || ws.TenantId == null)
                      && ws.Product != null
                      && ws.Product.TenantId == tenantId
                      && ws.Product.IsActive
                      && !ws.Product.IsBundle);

        if (!includeZero)
        {
            stockQuery = stockQuery.Where(ws => ws.Quantity > 0);
        }

        var rows = await stockQuery
            .OrderBy(ws => ws.Product!.Name)
            .ToListAsync();

        var result = rows.Select(ws =>
        {
            var prod = ws.Product!;
            var resolvedShelf = ws.Shelf != null
                ? (!string.IsNullOrWhiteSpace(ws.Shelf.Code) ? ws.Shelf.Code : ws.Shelf.Name)
                : (!string.IsNullOrWhiteSpace(ws.ShelfLocation) ? ws.ShelfLocation : null);

            return new
            {
                id = prod.Id,
                productId = prod.Id,
                warehouseId = warehouse.Id,
                warehouseCode = warehouse.Code,
                warehouseName = warehouse.Name,
                sku = prod.Sku,
                barcode = prod.Barcode,
                name = prod.Name,
                categoryName = prod.Category != null ? prod.Category.Name : "عام",
                unitOfMeasure = prod.UnitOfMeasure,
                minStockLevel = prod.MinStockLevel,
                quantity = ws.Quantity,
                reservedQuantity = ws.ReservedQuantity,
                availableQuantity = Math.Max(0, ws.Quantity - ws.ReservedQuantity),
                shelfId = ws.ShelfId,
                shelfLocation = resolvedShelf,
                costPrice = canViewCost ? (decimal?)prod.CostPrice : null,
                sellingPrice = canViewPrices ? (decimal?)prod.SellingPrice : null,
                updatedAt = ws.LastCountedAt
            };
        }).ToList();

        return Ok(result);
    }

    /// <summary>
    /// POST /api/v1/warehouses
    /// Creates a new warehouse strictly assigned to the caller's tenant.
    /// </summary>
    [HttpPost]
    [HasPermission(Permissions.Warehouses.Manage)]
    public async Task<ActionResult<object>> CreateWarehouse([FromBody] CreateWarehouseRequestDto input)
    {
        if (input == null || string.IsNullOrWhiteSpace(input.Name))
        {
            return BadRequest(new { success = false, errorCode = "ERR_WAREHOUSE_NAME_REQUIRED" });
        }

        var branchAccess = await _branchContext.ResolveBranchContextAsync(
            input.BranchId,
            requireSingleBranch: false,
            allowAllBranchesMode: true);
        if (!branchAccess.Success)
        {
            return StatusCode(branchAccess.HttpStatusCode, new
            {
                success = false,
                errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                domain = branchAccess.Domain ?? "BRANCH"
            });
        }

        var tenantGuid = branchAccess.TenantId;
        var isBranch = string.Equals(input.Type, "BRANCH", StringComparison.OrdinalIgnoreCase);
        var quotaCheck = isBranch
            ? await _planService.CheckBranchQuotaAsync(tenantGuid)
            : await _planService.CheckWarehouseQuotaAsync(tenantGuid);

        if (!quotaCheck.IsAllowed)
        {
            return StatusCode(403, new
            {
                success = false,
                errorCode = quotaCheck.ErrorCode,
                details = new
                {
                    currentCount = quotaCheck.CurrentCount,
                    maxAllowed = quotaCheck.MaxAllowed,
                    requiredPlan = quotaCheck.RequiredPlan
                }
            });
        }

        var linkedBranchIds = (input.LinkedBranchIds ?? new List<Guid>())
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToList();
        if (linkedBranchIds.Count == 0 && (input.BranchId ?? branchAccess.EffectiveBranchId) is { } singleBid && singleBid != Guid.Empty)
        {
            linkedBranchIds.Add(singleBid);
        }

        if (!branchAccess.AllBranchesAllowed && linkedBranchIds.Any(id => !branchAccess.AllowedBranchIds.Contains(id)))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                errorCode = "ERR_BRANCH_ACCESS_DENIED",
                domain = "BRANCH"
            });
        }

        if (linkedBranchIds.Count > 0)
        {
            var validBranchCount = await _context.Branches
                .IgnoreQueryFilters()
                .AsNoTracking()
                .CountAsync(b => b.TenantId == tenantGuid && b.IsActive && linkedBranchIds.Contains(b.Id));
            if (validBranchCount != linkedBranchIds.Count)
            {
                return NotFound(new { success = false, errorCode = "ERR_BRANCH_NOT_FOUND", domain = "BRANCH" });
            }
        }

        await using var tx = await _context.Database.BeginTransactionAsync();

        var resolvedCode = string.IsNullOrWhiteSpace(input.Code) || input.Code.Trim().StartsWith("WH-LOC-", StringComparison.OrdinalIgnoreCase)
            ? await _sequenceGenerator.NextCodeAsync(
                tenantGuid,
                isBranch ? SequenceEntityType.Branch : SequenceEntityType.Warehouse)
            : input.Code.Trim().ToUpperInvariant();

        var duplicateCode = await _context.Warehouses
            .IgnoreQueryFilters()
            .AnyAsync(w => w.TenantId == tenantGuid && w.Code == resolvedCode);
        if (duplicateCode)
        {
            await tx.RollbackAsync();
            return Conflict(new { success = false, errorCode = "ERR_WAREHOUSE_CODE_ALREADY_EXISTS" });
        }

        var nowUtc = DateTime.UtcNow;
        var entity = new ERP.Warehouse.Api.Models.Warehouse
        {
            Id = Guid.NewGuid(),
            TenantId = tenantGuid,
            BranchId = linkedBranchIds.FirstOrDefault() != Guid.Empty ? linkedBranchIds.First() : branchAccess.EffectiveBranchId,
            IsStoreInternal = false,
            LocationType = WarehouseLocationType.RealWarehouse,
            OwnerBranchId = null,
            Code = resolvedCode,
            Name = input.Name.Trim(),
            Location = string.IsNullOrWhiteSpace(input.Location) ? null : input.Location.Trim(),
            ManagerName = string.IsNullOrWhiteSpace(input.ManagerName) ? null : input.ManagerName.Trim(),
            ContactPhone = string.IsNullOrWhiteSpace(input.ContactPhone) ? null : input.ContactPhone.Trim(),
            StorageType = WarehouseStorageTypes.Normalize(input.StorageType),
            Type = "WAREHOUSE",
            TotalCapacity = input.TotalCapacity.HasValue && input.TotalCapacity.Value > 0 ? input.TotalCapacity.Value : 10000m,
            IsActive = true,
            CreatedAt = nowUtc,
            UpdatedAt = nowUtc
        };

        _context.Warehouses.Add(entity);
        await _context.SaveChangesAsync();

        foreach (var bid in linkedBranchIds)
        {
            _context.BranchWarehouseLinks.Add(new BranchWarehouseLink
            {
                Id = Guid.NewGuid(),
                TenantId = tenantGuid,
                BranchId = bid,
                WarehouseId = entity.Id,
                CreatedAtUtc = nowUtc
            });
        }

        _auditLogService.QueueLog(
            action: "WAREHOUSE_CREATE",
            entityName: "warehouses",
            entityId: entity.Id.ToString(),
            oldValues: null,
            newValues: new
            {
                code = entity.Code,
                name = entity.Name,
                location = entity.Location,
                storageType = entity.StorageType,
                warehouseType = entity.Type,
                isStoreInternal = entity.IsStoreInternal,
                locationType = nameof(WarehouseLocationType.RealWarehouse),
                linkedBranchIds,
                isActive = entity.IsActive
            },
            tenantIdOverride: tenantGuid);

        await _context.SaveChangesAsync();
        await tx.CommitAsync();

        if (_realtimePublisher != null)
        {
            await _realtimePublisher.PublishTenantEventAsync(tenantGuid, RealtimeEventTypes.InventoryUpdated, entity.Id.ToString());
        }

        return CreatedAtAction(nameof(GetWarehouseById), new { id = entity.Id.ToString() }, new
        {
            id = entity.Id.ToString(),
            code = entity.Code,
            name = entity.Name,
            location = entity.Location,
            storageType = entity.StorageType,
            type = entity.Type,
            isStoreInternal = entity.IsStoreInternal,
            locationType = nameof(WarehouseLocationType.RealWarehouse),
            linkedBranchIds,
            isActive = entity.IsActive
        });
    }

    [HttpPut("{id:guid}/branches")]
    [HasPermission(Permissions.Warehouses.Manage)]
    public async Task<IActionResult> SetWarehouseBranches(
        Guid id,
        [FromBody] SetWarehouseBranchesRequestDto request,
        CancellationToken ct = default)
    {
        var branchAccess = await _branchContext.ResolveBranchContextAsync(null, requireSingleBranch: false, ct, allowAllBranchesMode: true);
        if (!branchAccess.Success)
        {
            return StatusCode(branchAccess.HttpStatusCode, new
            {
                success = false,
                errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                domain = branchAccess.Domain ?? "BRANCH"
            });
        }

        if (!branchAccess.AllBranchesAllowed)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                errorCode = "ERR_BRANCH_ACCESS_DENIED",
                domain = "BRANCH"
            });
        }

        var warehouse = await _context.Warehouses
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(w => w.Id == id && w.TenantId == branchAccess.TenantId, ct);
        if (warehouse == null)
        {
            return NotFound(new { success = false, errorCode = "ERR_WAREHOUSE_NOT_FOUND", domain = "INVENTORY" });
        }

        if (warehouse.IsStoreInternal || warehouse.LocationType == WarehouseLocationType.StoreInternal)
        {
            return BadRequest(new { success = false, errorCode = "ERR_CANNOT_LINK_INTERNAL_WAREHOUSE", domain = "BRANCH" });
        }

        var branchIds = (request?.BranchIds ?? new List<Guid>()).Where(b => b != Guid.Empty).Distinct().ToList();
        if (branchIds.Count > 0)
        {
            var validCount = await _context.Branches
                .IgnoreQueryFilters()
                .AsNoTracking()
                .CountAsync(b => b.TenantId == branchAccess.TenantId && b.IsActive && branchIds.Contains(b.Id), ct);
            if (validCount != branchIds.Count)
            {
                return NotFound(new { success = false, errorCode = "ERR_BRANCH_NOT_FOUND", domain = "BRANCH" });
            }
        }

        await using var tx = await _context.Database.BeginTransactionAsync(ct);
        var existingLinks = await _context.BranchWarehouseLinks
            .IgnoreQueryFilters()
            .Where(l => l.TenantId == branchAccess.TenantId && l.WarehouseId == warehouse.Id)
            .ToListAsync(ct);

        _context.BranchWarehouseLinks.RemoveRange(existingLinks);
        var nowUtc = DateTime.UtcNow;
        foreach (var bid in branchIds)
        {
            _context.BranchWarehouseLinks.Add(new BranchWarehouseLink
            {
                Id = Guid.NewGuid(),
                TenantId = branchAccess.TenantId,
                BranchId = bid,
                WarehouseId = warehouse.Id,
                CreatedAtUtc = nowUtc
            });
        }

        warehouse.BranchId = branchIds.FirstOrDefault() != Guid.Empty ? branchIds.First() : null;
        warehouse.UpdatedAt = nowUtc;

        _auditLogService.QueueLog(
            action: "WAREHOUSE_BRANCH_LINKS_UPDATED",
            entityName: "warehouses",
            entityId: warehouse.Id.ToString(),
            newValues: new { warehouse.Code, warehouse.Name, linkedBranchIds = branchIds },
            tenantIdOverride: branchAccess.TenantId);

        await _context.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        if (_realtimePublisher != null)
        {
            await _realtimePublisher.PublishTenantEventAsync(branchAccess.TenantId, RealtimeEventTypes.InventoryUpdated, warehouse.Id.ToString(), ct);
        }

        return Ok(new
        {
            success = true,
            warehouseId = warehouse.Id,
            linkedBranchIds = branchIds
        });
    }

    /// <summary>
    /// DELETE /api/v1/warehouses/{id}
    /// Strictly validates that the warehouse does not contain active stock, inventory items, or pending movements.
    /// In accordance with ERP audit standards and accidental data loss prevention, prevents deleting active repositories.
    /// </summary>
    [HttpDelete("{id}")]
    [HasPermission(Permissions.Warehouses.Manage)]
    public async Task<IActionResult> DeleteWarehouse(string id)
    {
        var tenantIdClaim = User.FindFirst("tenant_id")?.Value;
        Guid? tenantGuid = null;
        if (!string.IsNullOrEmpty(tenantIdClaim) && Guid.TryParse(tenantIdClaim, out var parsedGuid))
        {
            tenantGuid = parsedGuid;
        }

        var query = _context.Warehouses.AsQueryable();
        if (tenantGuid.HasValue)
        {
            query = query.Where(w => w.TenantId == tenantGuid.Value);
        }

        ERP.Warehouse.Api.Models.Warehouse? warehouse = null;
        if (Guid.TryParse(id, out var whGuid))
        {
            warehouse = await query.FirstOrDefaultAsync(w => w.Id == whGuid);
        }
        else
        {
            warehouse = await query.FirstOrDefaultAsync(w => w.Code == id);
        }

        if (warehouse == null)
        {
            return NotFound(new
            {
                success = false,
                errorCode = "ERR_WAREHOUSE_NOT_FOUND",
                message = "المستودع المطلوب حذفه غير موجود أو لا ينتمي للمنشأة الحالية."
            });
        }

        if (warehouse.IsStoreInternal || warehouse.LocationType == WarehouseLocationType.StoreInternal)
        {
            return Conflict(new
            {
                success = false,
                errorCode = "ERR_INTERNAL_WAREHOUSE_LOCKED",
                domain = "INVENTORY"
            });
        }

        var delAccess = await _branchContext.ResolveBranchContextAsync(null, requireSingleBranch: false, allowAllBranchesMode: true);
        if (!delAccess.Success)
        {
            return StatusCode(delAccess.HttpStatusCode, new
            {
                success = false,
                errorCode = delAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                domain = delAccess.Domain ?? "BRANCH"
            });
        }
        if (!delAccess.AllBranchesAllowed)
        {
            var delScope = await _branchContext.ResolveAccessibleWarehousesAsync(delAccess.TenantId, delAccess.EffectiveBranchId);
            if (!delScope.AccessibleWarehouseIds.Contains(warehouse.Id))
            {
                return StatusCode(StatusCodes.Status403Forbidden, new
                {
                    success = false,
                    errorCode = "ERR_WAREHOUSE_ACCESS_DENIED",
                    domain = "INVENTORY"
                });
            }
        }

        // 1. Prevent deleting the last active warehouse
        var activeWarehousesCount = await query.CountAsync(w => w.IsActive);
        if (activeWarehousesCount <= 1)
        {
            return BadRequest(new
            {
                success = false,
                errorCode = "ERR_LAST_WAREHOUSE",
                message = "لا يمكن حذف المستودع الوحيد النشط للمنشأة. يجب الإبقاء على مستودع نشط واحد على الأقل."
            });
        }

        // 2. Prevent deleting warehouse with physical stock in WarehouseStock
        var hasStock = await _context.WarehouseStocks
            .AnyAsync(ws => ws.WarehouseId == warehouse.Id && ws.Quantity > 0);

        if (hasStock)
        {
            var totalStockQty = await _context.WarehouseStocks
                .Where(ws => ws.WarehouseId == warehouse.Id && ws.Quantity > 0)
                .SumAsync(ws => ws.Quantity);

            var itemsCount = await _context.WarehouseStocks
                .CountAsync(ws => ws.WarehouseId == warehouse.Id && ws.Quantity > 0);

            return BadRequest(new
            {
                success = false,
                errorCode = "ERR_CANNOT_DELETE_WAREHOUSE_WITH_STOCK",
                message = $"لا يمكن حذف المستودع \"{warehouse.Name}\" نهائياً لوجود ({itemsCount}) صنف برصيد إجمالي ({totalStockQty:N0} قطعة). يرجى نقل أو تصفية المخزون أولاً.",
                @params = new
                {
                    warehouseId = warehouse.Id,
                    itemsCount = itemsCount,
                    totalStock = totalStockQty
                }
            });
        }

        // 3. Prevent deleting warehouse with pending dispatch orders
        var hasPendingDispatches = await _context.WarehouseDispatchOrders
            .AnyAsync(o => o.WarehouseId == warehouse.Id && o.Status == "PENDING");

        if (hasPendingDispatches)
        {
            return BadRequest(new
            {
                success = false,
                errorCode = "ERR_WAREHOUSE_HAS_PENDING_DISPATCH",
                message = $"لا يمكن حذف المستودع \"{warehouse.Name}\" لوجود أوامر صرف معلقة قيد المعالجة."
            });
        }

        // 4. Safe Soft-Delete: deactivate warehouse rather than destroying relational historical data
        warehouse.IsActive = false;
        warehouse.UpdatedAt = DateTime.UtcNow;
        _auditLogService.QueueLog(
            action: "WAREHOUSE_DELETE",
            entityName: "warehouses",
            entityId: warehouse.Id.ToString(),
            oldValues: new { code = warehouse.Code, name = warehouse.Name, isActive = true },
            newValues: new { code = warehouse.Code, name = warehouse.Name, isActive = false },
            tenantIdOverride: warehouse.TenantId ?? tenantGuid);
        await _context.SaveChangesAsync();

        return Ok(new
        {
            success = true,
            message = $"تم تعطيل وحذف المستودع \"{warehouse.Name}\" بنجاح مع الحفاظ على سلامة القيود التاريخية."
        });
    }

    /// <summary>
    /// PUT /api/v1/warehouses/{idOrCode}
    /// Saves a warehouse edited in the dashboard. Warehouses are created client-side first
    /// (local ids such as "WH-01"), so a warehouse the server has not seen yet is created
    /// under the caller's tenant (subject to the plan quota) instead of failing.
    /// </summary>
    [HttpPut("{idOrCode}")]
    [HasPermission(Permissions.Warehouses.Manage)]
    public async Task<ActionResult<object>> UpsertWarehouse(string idOrCode, [FromBody] UpsertWarehouseRequest? request)
    {
        if (request == null || string.IsNullOrWhiteSpace(request.Name))
        {
            return BadRequest(new { success = false, errorCode = "ERR_WAREHOUSE_NAME_REQUIRED" });
        }

        var tenantId = await ResolveCallerTenantIdAsync();
        if (!tenantId.HasValue)
        {
            return BadRequest(new { success = false, errorCode = "ERR_TENANT_REQUIRED" });
        }

        var tenantWarehouses = _context.Warehouses.IgnoreQueryFilters().Where(w => w.TenantId == tenantId.Value);
        var warehouse = Guid.TryParse(idOrCode, out var whGuid)
            ? await tenantWarehouses.FirstOrDefaultAsync(w => w.Id == whGuid)
            : await tenantWarehouses.FirstOrDefaultAsync(w => w.Code == idOrCode);

        var newCode = string.IsNullOrWhiteSpace(request.Code) ? null : request.Code.Trim().ToUpperInvariant();
        var isNew = warehouse == null;

        if (isNew)
        {
            newCode ??= Guid.TryParse(idOrCode, out _) ? null : idOrCode.Trim().ToUpperInvariant();
            if (newCode == null)
            {
                return NotFound(new { success = false, errorCode = "ERR_WAREHOUSE_NOT_FOUND" });
            }

            var quotaCheck = await _planService.CheckWarehouseQuotaAsync(tenantId.Value);
            if (!quotaCheck.IsAllowed)
            {
                return StatusCode(403, new
                {
                    success = false,
                    errorCode = quotaCheck.ErrorCode,
                    details = new
                    {
                        currentCount = quotaCheck.CurrentCount,
                        maxAllowed = quotaCheck.MaxAllowed,
                        requiredPlan = quotaCheck.RequiredPlan
                    }
                });
            }

            var branchAccess = await _branchContext.ResolveBranchContextAsync(request.BranchId, requireSingleBranch: true);
            if (!branchAccess.Success || !branchAccess.EffectiveBranchId.HasValue)
            {
                return StatusCode(branchAccess.HttpStatusCode, new
                {
                    success = false,
                    errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_REQUIRED",
                    domain = branchAccess.Domain ?? "BRANCH"
                });
            }

            warehouse = new ERP.Warehouse.Api.Models.Warehouse
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId.Value,
                BranchId = branchAccess.EffectiveBranchId.Value,
                IsStoreInternal = false,
                LocationType = WarehouseLocationType.RealWarehouse,
                OwnerBranchId = null,
                Type = "WAREHOUSE",
                CreatedAt = DateTime.UtcNow
            };
            _context.Warehouses.Add(warehouse);
            _context.BranchWarehouseLinks.Add(new BranchWarehouseLink
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId.Value,
                BranchId = branchAccess.EffectiveBranchId.Value,
                WarehouseId = warehouse.Id,
                CreatedAtUtc = DateTime.UtcNow
            });
        }
        else
        {
            var editAccess = await _branchContext.ResolveBranchContextAsync(request.BranchId, requireSingleBranch: false, allowAllBranchesMode: true);
            if (!editAccess.Success)
            {
                return StatusCode(editAccess.HttpStatusCode, new
                {
                    success = false,
                    errorCode = editAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                    domain = editAccess.Domain ?? "BRANCH"
                });
            }
            if (!editAccess.AllBranchesAllowed)
            {
                var editScope = await _branchContext.ResolveAccessibleWarehousesAsync(editAccess.TenantId, editAccess.EffectiveBranchId);
                if (!editScope.AccessibleWarehouseIds.Contains(warehouse!.Id))
                {
                    return StatusCode(StatusCodes.Status403Forbidden, new
                    {
                        success = false,
                        errorCode = "ERR_WAREHOUSE_ACCESS_DENIED",
                        domain = "INVENTORY"
                    });
                }
            }
            if (request.BranchId.HasValue && editAccess.EffectiveBranchId.HasValue)
            {
                warehouse!.BranchId = editAccess.EffectiveBranchId.Value;
            }
        }

        var targetCode = newCode ?? warehouse!.Code;
        var codeTaken = await tenantWarehouses.AnyAsync(w => w.Id != warehouse!.Id && w.Code == targetCode);
        if (codeTaken)
        {
            return Conflict(new { success = false, errorCode = "ERR_WAREHOUSE_CODE_ALREADY_EXISTS" });
        }

        var oldSnapshot = isNew ? null : new
        {
            code = warehouse!.Code,
            name = warehouse.Name,
            location = warehouse.Location,
            managerName = warehouse.ManagerName,
            contactPhone = warehouse.ContactPhone,
            storageType = warehouse.StorageType,
            warehouseType = warehouse.Type,
            totalCapacity = warehouse.TotalCapacity
        };

        warehouse!.Code = targetCode;
        warehouse.Name = request.Name.Trim();
        warehouse.Location = string.IsNullOrWhiteSpace(request.Location) ? null : request.Location.Trim();
        warehouse.ManagerName = string.IsNullOrWhiteSpace(request.Manager) ? null : request.Manager.Trim();
        warehouse.ContactPhone = string.IsNullOrWhiteSpace(request.Phone) ? null : request.Phone.Trim();
        warehouse.StorageType = WarehouseStorageTypes.Normalize(request.StorageType);
        if (!string.IsNullOrWhiteSpace(request.Type))
        {
            warehouse.Type = request.Type.Trim().ToUpperInvariant();
        }
        if (request.Capacity.HasValue && request.Capacity.Value > 0)
        {
            warehouse.TotalCapacity = request.Capacity.Value;
        }
        warehouse.IsActive = true;
        warehouse.UpdatedAt = DateTime.UtcNow;

        _auditLogService.QueueLog(
            action: isNew ? "WAREHOUSE_CREATE" : "WAREHOUSE_UPDATE",
            entityName: "warehouses",
            entityId: warehouse.Id.ToString(),
            oldValues: oldSnapshot,
            newValues: new
            {
                code = warehouse.Code,
                name = warehouse.Name,
                location = warehouse.Location,
                managerName = warehouse.ManagerName,
                contactPhone = warehouse.ContactPhone,
                storageType = warehouse.StorageType,
                warehouseType = warehouse.Type,
                totalCapacity = warehouse.TotalCapacity
            },
            tenantIdOverride: tenantId.Value);

        await _context.SaveChangesAsync();

        return Ok(new
        {
            success = true,
            created = isNew,
            id = warehouse.Id.ToString(),
            code = warehouse.Code,
            name = warehouse.Name,
            location = warehouse.Location,
            manager = warehouse.ManagerName,
            phone = warehouse.ContactPhone,
            storageType = warehouse.StorageType,
            totalCapacity = warehouse.TotalCapacity,
            isStoreInternal = warehouse.IsStoreInternal || warehouse.LocationType == WarehouseLocationType.StoreInternal,
            locationType = (warehouse.IsStoreInternal || warehouse.LocationType == WarehouseLocationType.StoreInternal)
                ? nameof(WarehouseLocationType.StoreInternal)
                : nameof(WarehouseLocationType.RealWarehouse),
            isActive = warehouse.IsActive
        });
    }

    /// <summary>
    /// Resolves the caller's tenant from the JWT claims or the dashboard's X-Tenant-Id /
    /// X-Tenant-Slug headers (each may carry a GUID or a slug).
    /// </summary>
    private async Task<Guid?> ResolveCallerTenantIdAsync()
    {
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
                if (await _context.Tenants.AsNoTracking().AnyAsync(t => t.Id == parsed)) return parsed;
                continue;
            }
            var slug = value.ToLower();
            var tenant = await _context.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Slug.ToLower() == slug);
            if (tenant != null) return tenant.Id;
        }

        return null;
    }
}
