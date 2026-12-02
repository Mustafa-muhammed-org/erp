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
[Route("api/categories")]
[Route("api/v1/categories")]
public class CategoriesController : ControllerBase
{
    public const string DefaultGeneralCategoryCode = "DEFAULT-GENERAL";
    public const string DefaultGeneralCategoryName = "عام";

    private readonly AppDbContext _context;
    private readonly ITenantProvider _tenantProvider;
    private readonly IAuditLogService _auditLogService;
    private readonly IRealtimeEventPublisher? _realtimePublisher;

    public CategoriesController(
        AppDbContext context,
        ITenantProvider tenantProvider,
        IAuditLogService auditLogService,
        IRealtimeEventPublisher? realtimePublisher = null)
    {
        _context = context;
        _tenantProvider = tenantProvider;
        _auditLogService = auditLogService;
        _realtimePublisher = realtimePublisher;
    }

    internal static bool IsProtectedDefaultCategory(Category category)
    {
        if (category.IsDefault) return true;
        var trimmedName = (category.Name ?? string.Empty).Trim();
        var trimmedCode = (category.Code ?? string.Empty).Trim();
        return string.Equals(trimmedName, DefaultGeneralCategoryName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmedName, "General", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmedCode, DefaultGeneralCategoryCode, StringComparison.OrdinalIgnoreCase);
    }

    private async Task<Category> EnsureDefaultCategoryAsync(Guid tenantId, CancellationToken ct)
    {
        var existingDefault = await _context.Categories
            .IgnoreQueryFilters()
            .Where(c => c.TenantId == tenantId && c.IsDefault)
            .OrderBy(c => c.CreatedAt)
            .FirstOrDefaultAsync(ct);

        if (existingDefault != null)
        {
            return existingDefault;
        }

        var candidate = await _context.Categories
            .IgnoreQueryFilters()
            .Where(c => c.TenantId == tenantId)
            .ToListAsync(ct);

        var promoted = candidate
            .Where(c =>
                string.Equals(c.Name.Trim(), DefaultGeneralCategoryName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.Name.Trim(), "General", StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.Code.Trim(), DefaultGeneralCategoryCode, StringComparison.OrdinalIgnoreCase))
            .OrderBy(c => string.Equals(c.Name.Trim(), DefaultGeneralCategoryName, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(c => c.CreatedAt)
            .FirstOrDefault();

        if (promoted != null)
        {
            promoted.IsDefault = true;
            promoted.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync(ct);
            return promoted;
        }

        var code = DefaultGeneralCategoryCode;
        var codeTaken = candidate.Any(c => string.Equals(c.Code, code, StringComparison.OrdinalIgnoreCase));
        if (codeTaken)
        {
            code = $"DEF-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
        }

        var created = new Category
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = code,
            Name = DefaultGeneralCategoryName,
            Description = "التصنيف الافتراضي للنظام (محمي من الحذف)",
            IsDefault = true,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        _context.Categories.Add(created);
        await _context.SaveChangesAsync(ct);
        return created;
    }

    [HttpGet]
    public async Task<ActionResult<ApiResponse<List<CategorySummaryDto>>>> GetCategories(CancellationToken ct = default)
    {
        var tenantId = _tenantProvider.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return Unauthorized(ApiResponse<List<CategorySummaryDto>>.Fail("ERR_TENANT_REQUIRED", "AUTH"));
        }

        await EnsureDefaultCategoryAsync(tenantId.Value, ct);

        var countsByCategory = await _context.Products
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(p => p.TenantId == tenantId.Value && p.CategoryId.HasValue)
            .GroupBy(p => p.CategoryId!.Value)
            .Select(g => new { CategoryId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.CategoryId, x => x.Count, ct);

        var categories = await _context.Categories
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => c.TenantId == tenantId.Value)
            .OrderByDescending(c => c.IsDefault)
            .ThenBy(c => c.Name)
            .ToListAsync(ct);

        var items = categories.Select(c => new CategorySummaryDto(
            c.Id,
            c.Name,
            c.Code,
            c.Description,
            IsProtectedDefaultCategory(c),
            countsByCategory.TryGetValue(c.Id, out var count) ? count : 0
        )).ToList();

        return Ok(ApiResponse<List<CategorySummaryDto>>.Ok(items));
    }

    [HttpPost]
    [HasPermission(Permissions.Inventory.CategoriesManage)]
    public async Task<ActionResult<ApiResponse<CategorySummaryDto>>> CreateCategory(
        [FromBody] UpsertCategoryRequestDto? request,
        CancellationToken ct = default)
    {
        var tenantId = _tenantProvider.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return Unauthorized(ApiResponse<CategorySummaryDto>.Fail("ERR_TENANT_REQUIRED", "AUTH"));
        }

        var trimmedName = (request?.Name ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmedName))
        {
            return BadRequest(ApiResponse<CategorySummaryDto>.Fail("ERR_CATEGORY_NAME_REQUIRED", "INVENTORY"));
        }

        if (trimmedName.Length > 150)
        {
            return BadRequest(ApiResponse<CategorySummaryDto>.Fail("ERR_INVALID_CATEGORY_NAME", "INVENTORY"));
        }

        var duplicate = await _context.Categories
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(c => c.TenantId == tenantId.Value && c.Name.ToLower() == trimmedName.ToLower(), ct);

        if (duplicate)
        {
            return Conflict(ApiResponse<CategorySummaryDto>.Fail("ERR_CATEGORY_ALREADY_EXISTS", "INVENTORY"));
        }

        var entity = new Category
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId.Value,
            Name = trimmedName,
            Code = $"CAT-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
            Description = string.IsNullOrWhiteSpace(request?.Description) ? null : request!.Description.Trim(),
            IsDefault = false,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        _context.Categories.Add(entity);
        _auditLogService.QueueLog(
            action: "CATEGORY_CREATE",
            entityName: "categories",
            entityId: entity.Id.ToString(),
            newValues: new { entity.Name, entity.Code },
            tenantIdOverride: tenantId.Value);

        await _context.SaveChangesAsync(ct);

        if (_realtimePublisher != null)
        {
            await _realtimePublisher.PublishTenantEventAsync(tenantId.Value, RealtimeEventTypes.InventoryUpdated, entity.Id.ToString(), ct);
        }

        var dto = new CategorySummaryDto(entity.Id, entity.Name, entity.Code, entity.Description, false, 0);
        return StatusCode(StatusCodes.Status201Created, ApiResponse<CategorySummaryDto>.Ok(dto));
    }

    [HttpPut("{id:guid}")]
    [HasPermission(Permissions.Inventory.CategoriesManage)]
    public async Task<ActionResult<ApiResponse<CategorySummaryDto>>> UpdateCategory(
        [FromRoute] Guid id,
        [FromBody] UpsertCategoryRequestDto? request,
        CancellationToken ct = default)
    {
        var tenantId = _tenantProvider.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return Unauthorized(ApiResponse<CategorySummaryDto>.Fail("ERR_TENANT_REQUIRED", "AUTH"));
        }

        var entity = await _context.Categories
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.Id == id && c.TenantId == tenantId.Value, ct);

        if (entity == null)
        {
            return NotFound(ApiResponse<CategorySummaryDto>.Fail("ERR_CATEGORY_NOT_FOUND", "INVENTORY"));
        }

        var trimmedName = (request?.Name ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmedName))
        {
            return BadRequest(ApiResponse<CategorySummaryDto>.Fail("ERR_CATEGORY_NAME_REQUIRED", "INVENTORY"));
        }

        if (trimmedName.Length > 150)
        {
            return BadRequest(ApiResponse<CategorySummaryDto>.Fail("ERR_INVALID_CATEGORY_NAME", "INVENTORY"));
        }

        var duplicate = await _context.Categories
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(c => c.TenantId == tenantId.Value && c.Id != id && c.Name.ToLower() == trimmedName.ToLower(), ct);

        if (duplicate)
        {
            return Conflict(ApiResponse<CategorySummaryDto>.Fail("ERR_CATEGORY_ALREADY_EXISTS", "INVENTORY"));
        }

        var oldName = entity.Name;
        entity.Name = trimmedName;
        if (request?.Description != null)
        {
            entity.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        }
        entity.UpdatedAt = DateTime.UtcNow;

        _auditLogService.QueueLog(
            action: "CATEGORY_RENAME",
            entityName: "categories",
            entityId: entity.Id.ToString(),
            oldValues: new { name = oldName },
            newValues: new { name = entity.Name },
            tenantIdOverride: tenantId.Value);

        await _context.SaveChangesAsync(ct);

        var count = await _context.Products
            .IgnoreQueryFilters()
            .AsNoTracking()
            .CountAsync(p => p.TenantId == tenantId.Value && p.CategoryId == entity.Id, ct);

        if (_realtimePublisher != null)
        {
            await _realtimePublisher.PublishTenantEventAsync(tenantId.Value, RealtimeEventTypes.InventoryUpdated, entity.Id.ToString(), ct);
        }

        var dto = new CategorySummaryDto(entity.Id, entity.Name, entity.Code, entity.Description, IsProtectedDefaultCategory(entity), count);
        return Ok(ApiResponse<CategorySummaryDto>.Ok(dto));
    }

    [HttpDelete("{id:guid}")]
    [HasPermission(Permissions.Inventory.CategoriesManage)]
    public async Task<ActionResult<ApiResponse<DeleteCategoryResultDto>>> DeleteCategory(
        [FromRoute] Guid id,
        CancellationToken ct = default)
    {
        var tenantId = _tenantProvider.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return Unauthorized(ApiResponse<DeleteCategoryResultDto>.Fail("ERR_TENANT_REQUIRED", "AUTH"));
        }

        var entity = await _context.Categories
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.Id == id && c.TenantId == tenantId.Value, ct);

        if (entity == null)
        {
            return NotFound(ApiResponse<DeleteCategoryResultDto>.Fail("ERR_CATEGORY_NOT_FOUND", "INVENTORY"));
        }

        if (IsProtectedDefaultCategory(entity))
        {
            return BadRequest(ApiResponse<DeleteCategoryResultDto>.Fail("ERR_CANNOT_DELETE_DEFAULT_CATEGORY", "INVENTORY"));
        }

        await using var tx = await _context.Database.BeginTransactionAsync(ct);

        var defaultCategory = await EnsureDefaultCategoryAsync(tenantId.Value, ct);
        if (defaultCategory.Id == entity.Id)
        {
            await tx.RollbackAsync(ct);
            return BadRequest(ApiResponse<DeleteCategoryResultDto>.Fail("ERR_CANNOT_DELETE_DEFAULT_CATEGORY", "INVENTORY"));
        }

        var linkedProducts = await _context.Products
            .IgnoreQueryFilters()
            .Where(p => p.TenantId == tenantId.Value && p.CategoryId == entity.Id)
            .ToListAsync(ct);

        var now = DateTime.UtcNow;
        foreach (var product in linkedProducts)
        {
            product.CategoryId = defaultCategory.Id;
            product.UpdatedAt = now;
        }

        var deletedName = entity.Name;
        var deletedId = entity.Id;
        var reassignedCount = linkedProducts.Count;

        _context.Categories.Remove(entity);

        _auditLogService.QueueLog(
            action: "CATEGORY_DELETE",
            entityName: "categories",
            entityId: deletedId.ToString(),
            oldValues: new { name = deletedName, reassignedCount },
            newValues: new { fallbackCategoryId = defaultCategory.Id, fallbackCategoryName = defaultCategory.Name },
            tenantIdOverride: tenantId.Value);

        await _context.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        if (_realtimePublisher != null)
        {
            await _realtimePublisher.PublishTenantEventAsync(tenantId.Value, RealtimeEventTypes.InventoryUpdated, deletedId.ToString(), ct);
        }

        return Ok(ApiResponse<DeleteCategoryResultDto>.Ok(new DeleteCategoryResultDto(
            deletedId,
            deletedName,
            defaultCategory.Id,
            defaultCategory.Name,
            reassignedCount)));
    }
}

public sealed record UpsertCategoryRequestDto(string Name, string? Description = null);

public sealed record CategorySummaryDto(
    Guid Id,
    string Name,
    string Code,
    string? Description,
    bool IsDefault,
    int ProductCount
);

public sealed record DeleteCategoryResultDto(
    Guid DeletedCategoryId,
    string DeletedCategoryName,
    Guid FallbackCategoryId,
    string FallbackCategoryName,
    int ReassignedProductsCount
);
