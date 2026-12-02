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
}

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

    public WarehousesController(
        AppDbContext context,
        ITenantPlanService planService,
        IAuditLogService auditLogService,
        ITenantSequenceGenerator sequenceGenerator,
        IBranchContextService branchContext)
    {
        _context = context;
        _planService = planService;
        _auditLogService = auditLogService;
        _sequenceGenerator = sequenceGenerator;
        _branchContext = branchContext;
    }

    /// <summary>
    /// GET /api/v1/warehouses
    /// Returns warehouses scoped to the authenticated tenant and active branch context.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<IEnumerable<object>>> GetWarehouses(
        [FromQuery] Guid? branchId = null,
        [FromQuery] bool allBranches = false)
    {
        var branchAccess = await _branchContext.ResolveBranchContextAsync(allBranches ? null : branchId, requireSingleBranch: false);
        if (!allBranches && !branchAccess.Success)
        {
            return StatusCode(branchAccess.HttpStatusCode, new
            {
                success = false,
                errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                domain = branchAccess.Domain ?? "BRANCH"
            });
        }

        // 1. Extract tenant_id from user claims
        var tenantIdClaim = User.FindFirst("tenant_id")?.Value 
                         ?? User.FindFirst("TenantId")?.Value;

        Guid? tenantGuid = branchAccess.TenantId != Guid.Empty ? branchAccess.TenantId : null;
        if (!tenantGuid.HasValue && !string.IsNullOrEmpty(tenantIdClaim) && Guid.TryParse(tenantIdClaim, out var parsedGuid))
        {
            tenantGuid = parsedGuid;
        }

        // 2. Query warehouses scoped by TenantId
        var query = _context.Warehouses.AsQueryable();
        Guid? resolvedTenantId = tenantGuid;

        if (tenantGuid.HasValue)
        {
            query = query.Where(w => w.TenantId == tenantGuid.Value);
        }
        else if (!string.IsNullOrEmpty(tenantIdClaim))
        {
            // If tenant slug was passed
            var matchedTenant = await _context.Tenants
                .FirstOrDefaultAsync(t => t.Slug == tenantIdClaim.ToLower());
            if (matchedTenant != null)
            {
                resolvedTenantId = matchedTenant.Id;
                query = query.Where(w => w.TenantId == matchedTenant.Id);
            }
        }

        if (!allBranches)
        {
            if (branchAccess.EffectiveBranchId.HasValue)
            {
                var filterBranchId = branchAccess.EffectiveBranchId.Value;
                var sharedWarehouseId = await _context.Branches
                    .AsNoTracking()
                    .Where(b => b.Id == filterBranchId)
                    .Select(b => b.DefaultWarehouseId)
                    .FirstOrDefaultAsync();

                query = sharedWarehouseId.HasValue
                    ? query.Where(w => w.BranchId == filterBranchId || w.Id == sharedWarehouseId.Value)
                    : query.Where(w => w.BranchId == filterBranchId);
            }
            else if (!branchAccess.AllBranchesAllowed)
            {
                var allowedIds = branchAccess.AllowedBranchIds;
                var allowedDefaultWhIds = await _context.Branches
                    .AsNoTracking()
                    .Where(b => allowedIds.Contains(b.Id) && b.DefaultWarehouseId.HasValue)
                    .Select(b => b.DefaultWarehouseId!.Value)
                    .ToListAsync();

                query = query.Where(w => (w.BranchId.HasValue && allowedIds.Contains(w.BranchId.Value)) || allowedDefaultWhIds.Contains(w.Id));
            }
        }

        var warehouseEntities = await query
            .Where(w => w.IsActive)
            .OrderBy(w => w.Code)
            .ToListAsync();

        // A tenant with no warehouse row gets its default main warehouse persisted, so that
        // dependent features (shelves, stock, invoices) can resolve it by id/code.
        if (warehouseEntities.Count == 0 && resolvedTenantId.HasValue)
        {
            var defaultWarehouse = await EnsureDefaultWarehouseAsync(resolvedTenantId.Value);
            if (defaultWarehouse != null)
            {
                warehouseEntities.Add(defaultWarehouse);
            }
        }

        var warehouseIds = warehouseEntities.Select(w => w.Id).ToList();
        var stockRows = await _context.WarehouseStocks
            .AsNoTracking()
            .Where(ws => warehouseIds.Contains(ws.WarehouseId))
            .Select(ws => new { ws.WarehouseId, ws.Quantity, ws.ShelfLocation })
            .ToListAsync();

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

        var branchNames = resolvedTenantId.HasValue
            ? await _context.Branches
                .AsNoTracking()
                .Where(b => b.TenantId == resolvedTenantId.Value)
                .ToDictionaryAsync(b => b.Id, b => b.Name)
            : new Dictionary<Guid, string>();

        var warehouses = warehouseEntities.Select(w =>
        {
            stockStats.TryGetValue(w.Id, out var stats);
            return new
            {
                id = w.Id.ToString(),
                branchId = w.BranchId,
                branchName = w.BranchId.HasValue ? branchNames.GetValueOrDefault(w.BranchId.Value, string.Empty) : string.Empty,
                code = w.Code,
                name = w.Name,
                nameAr = w.Name,
                nameEn = w.Name,
                location = w.Location,
                manager = w.ManagerName,
                phone = w.ContactPhone,
                storageType = WarehouseStorageTypes.Normalize(w.StorageType),
                totalCapacity = w.TotalCapacity,
                occupied = stats?.Occupied ?? 0,
                itemsCount = stats?.ItemsCount ?? 0,
                racksCount = stats?.RacksCount ?? 0,
                isActive = w.IsActive
            };
        }).ToList();

        // If newly created tenant doesn't have an explicit DB warehouse row yet, return clean default main warehouse
        if (warehouses.Count == 0 && (tenantGuid.HasValue || !string.IsNullOrEmpty(tenantIdClaim)))
        {
            var defaultWh = new
            {
                id = "WH-01",
                code = "WH-01",
                name = "المستودع الرئيسي",
                nameAr = "المستودع الرئيسي",
                nameEn = "Main Warehouse",
                countryCode = "IQ",
                currency = "IQD",
                timezone = "Asia/Baghdad (UTC+3)",
                location = "بغداد",
                manager = string.Empty,
                phone = string.Empty,
                storageType = WarehouseStorageTypes.Standard,
                totalCapacity = 10000m,
                occupied = 0,
                itemsCount = 0,
                racksCount = 0,
                isActive = true
            };
            return Ok(new[] { defaultWh });
        }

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

        return Ok(new
        {
            id = warehouse.Id.ToString(),
            branchId = warehouse.BranchId,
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
    /// POST /api/v1/warehouses
    /// Creates a new warehouse strictly assigned to the caller's tenant.
    /// </summary>
    [HttpPost]
    [HasPermission(Permissions.Inventory.WarehousesManage)]
    public async Task<ActionResult<object>> CreateWarehouse([FromBody] ERP.Warehouse.Api.Models.Warehouse input)
    {
        if (input == null || string.IsNullOrWhiteSpace(input.Name))
        {
            return BadRequest(new { success = false, errorCode = "ERR_WAREHOUSE_NAME_REQUIRED" });
        }

        var tenantGuid = await ResolveCallerTenantIdAsync();
        if (!tenantGuid.HasValue || tenantGuid.Value == Guid.Empty)
        {
            return Unauthorized(new { success = false, errorCode = "ERR_TENANT_REQUIRED" });
        }

        var branchAccess = await _branchContext.ResolveBranchContextAsync(input.BranchId, requireSingleBranch: true);
        if (!branchAccess.Success || !branchAccess.EffectiveBranchId.HasValue)
        {
            return StatusCode(branchAccess.HttpStatusCode, new
            {
                success = false,
                errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_REQUIRED",
                domain = branchAccess.Domain ?? "BRANCH"
            });
        }
        var targetBranchId = branchAccess.EffectiveBranchId.Value;

        var isBranch = string.Equals(input.Type, "BRANCH", StringComparison.OrdinalIgnoreCase);
        var quotaCheck = isBranch
            ? await _planService.CheckBranchQuotaAsync(tenantGuid.Value)
            : await _planService.CheckWarehouseQuotaAsync(tenantGuid.Value);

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

        await using var tx = await _context.Database.BeginTransactionAsync();

        var resolvedCode = string.IsNullOrWhiteSpace(input.Code) || input.Code.Trim().StartsWith("WH-LOC-", StringComparison.OrdinalIgnoreCase)
            ? await _sequenceGenerator.NextCodeAsync(
                tenantGuid.Value,
                isBranch ? SequenceEntityType.Branch : SequenceEntityType.Warehouse)
            : input.Code.Trim().ToUpperInvariant();

        var duplicateCode = await _context.Warehouses
            .IgnoreQueryFilters()
            .AnyAsync(w => w.TenantId == tenantGuid.Value && w.Code == resolvedCode);
        if (duplicateCode)
        {
            await tx.RollbackAsync();
            return Conflict(new { success = false, errorCode = "ERR_WAREHOUSE_CODE_ALREADY_EXISTS" });
        }

        input.Id = Guid.NewGuid();
        input.TenantId = tenantGuid.Value;
        input.BranchId = targetBranchId;
        input.Code = resolvedCode;
        input.Name = input.Name.Trim();
        input.CreatedAt = DateTime.UtcNow;
        input.UpdatedAt = DateTime.UtcNow;
        input.StorageType = WarehouseStorageTypes.Normalize(input.StorageType);
        input.Type = isBranch ? "BRANCH" : (string.IsNullOrWhiteSpace(input.Type) ? "WAREHOUSE" : input.Type.Trim().ToUpperInvariant());
        input.IsActive = true;

        _context.Warehouses.Add(input);
        _auditLogService.QueueLog(
            action: "WAREHOUSE_CREATE",
            entityName: "warehouses",
            entityId: input.Id.ToString(),
            oldValues: null,
            newValues: new
            {
                code = input.Code,
                name = input.Name,
                location = input.Location,
                storageType = input.StorageType,
                warehouseType = input.Type,
                isActive = input.IsActive
            },
            tenantIdOverride: tenantGuid.Value);

        await _context.SaveChangesAsync();
        await tx.CommitAsync();

        return CreatedAtAction(nameof(GetWarehouseById), new { id = input.Id.ToString() }, new
        {
            id = input.Id.ToString(),
            code = input.Code,
            name = input.Name,
            location = input.Location,
            storageType = input.StorageType,
            type = input.Type,
            isActive = input.IsActive
        });
    }

    /// <summary>
    /// DELETE /api/v1/warehouses/{id}
    /// Strictly validates that the warehouse does not contain active stock, inventory items, or pending movements.
    /// In accordance with ERP audit standards and accidental data loss prevention, prevents deleting active repositories.
    /// </summary>
    [HttpDelete("{id}")]
    [HasPermission(Permissions.Inventory.WarehousesManage)]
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
    [HasPermission(Permissions.Inventory.WarehousesManage)]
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
                CreatedAt = DateTime.UtcNow
            };
            _context.Warehouses.Add(warehouse);
        }
        else if (request.BranchId.HasValue)
        {
            var branchAccess = await _branchContext.ResolveBranchContextAsync(request.BranchId.Value, requireSingleBranch: true);
            if (!branchAccess.Success || !branchAccess.EffectiveBranchId.HasValue)
            {
                return StatusCode(branchAccess.HttpStatusCode, new
                {
                    success = false,
                    errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                    domain = branchAccess.Domain ?? "BRANCH"
                });
            }
            warehouse!.BranchId = branchAccess.EffectiveBranchId.Value;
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

    private const string DefaultWarehouseCode = "WH-01";

    /// <summary>
    /// Persists (or reactivates) the tenant's default main warehouse. Returns null when the
    /// tenant row does not exist, since the warehouse would violate the tenant foreign key.
    /// </summary>
    private async Task<ERP.Warehouse.Api.Models.Warehouse?> EnsureDefaultWarehouseAsync(Guid tenantId)
    {
        if (!await _context.Tenants.AsNoTracking().AnyAsync(t => t.Id == tenantId))
        {
            return null;
        }

        var existing = await _context.Warehouses
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(w => w.TenantId == tenantId && w.Code == DefaultWarehouseCode);

        var nowUtc = DateTime.UtcNow;
        if (existing != null)
        {
            existing.IsActive = true;
            existing.UpdatedAt = nowUtc;
        }
        else
        {
            existing = new ERP.Warehouse.Api.Models.Warehouse
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                Code = DefaultWarehouseCode,
                Name = "المستودع الرئيسي",
                Location = "بغداد",
                Type = "WAREHOUSE",
                StorageType = WarehouseStorageTypes.Standard,
                TotalCapacity = 10000m,
                IsActive = true,
                CreatedAt = nowUtc,
                UpdatedAt = nowUtc
            };
            _context.Warehouses.Add(existing);
        }

        await _context.SaveChangesAsync();
        return existing;
    }
}
