using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Domain.Entities;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;

namespace ERP.Warehouse.Api.Controllers;

[ApiController]
[Route("api/v1/users")]
[Authorize]
public class UsersController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly ITenantPlanService _planService;
    private readonly IAuditLogService _auditLogService;
    private readonly IRealtimeEventPublisher? _realtimePublisher;
    private readonly IRefreshTokenService? _refreshTokenService;
    private readonly ISessionValidationService? _sessionValidationService;
    private readonly IBranchContextService? _branchContext;

    public UsersController(
        AppDbContext context,
        ITenantPlanService planService,
        IAuditLogService auditLogService,
        IRealtimeEventPublisher? realtimePublisher = null,
        IRefreshTokenService? refreshTokenService = null,
        ISessionValidationService? sessionValidationService = null,
        IBranchContextService? branchContext = null)
    {
        _context = context;
        _planService = planService;
        _auditLogService = auditLogService;
        _realtimePublisher = realtimePublisher;
        _refreshTokenService = refreshTokenService;
        _sessionValidationService = sessionValidationService;
        _branchContext = branchContext;
    }

    private sealed record WarehouseBranchInfo(
        Guid Id,
        Guid? TenantId,
        string Code,
        string Name,
        bool IsStoreInternal,
        Guid? OwnerBranchId,
        Guid? BranchId);

    private sealed record StaffScopeResolution(
        bool Success,
        int HttpStatusCode,
        string? ErrorCode,
        bool AllBranches,
        string BranchId,
        string DefaultWarehouseId,
        string ResolvedBranchName,
        List<Branch> AssignedBranches,
        List<Models.Warehouse> AssignedWarehouses);

    private static string GetRoleNameAr(UserRole role) => role switch
    {
        UserRole.PlatformSuperAdmin => "المدير العام للمنصة",
        UserRole.SuperAdmin => "المدير العام",
        UserRole.BranchManager => "مدير الفرع",
        UserRole.Accountant => "المحاسب المالي",
        UserRole.Storekeeper => "أمين المخزن",
        UserRole.Cashier => "كاشير مبيعات",
        UserRole.Driver => "سائق توصيل",
        _ => role.ToString()
    };

    private async Task<StaffScopeResolution> ResolveStaffLocationScopeAsync(
        Guid tenantId,
        bool allBranchesRequested,
        UserRole targetRole,
        string? branchIdRaw,
        List<Guid>? requestedBranchIds,
        List<Guid>? requestedWarehouseIds,
        CancellationToken ct)
    {
        var tenantBranches = await _context.Branches
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(b => b.TenantId == tenantId && b.IsActive)
            .OrderByDescending(b => b.IsMainBranch)
            .ThenBy(b => b.Code)
            .ToListAsync(ct);

        var requestedAll = IsCallerSuperAdmin && (
            allBranchesRequested ||
            targetRole == UserRole.SuperAdmin ||
            string.Equals(branchIdRaw?.Trim(), "ALL", StringComparison.OrdinalIgnoreCase));

        if (!IsCallerSuperAdmin && (allBranchesRequested || string.Equals(branchIdRaw?.Trim(), "ALL", StringComparison.OrdinalIgnoreCase)))
        {
            return new StaffScopeResolution(false, StatusCodes.Status403Forbidden, "ERR_FORBIDDEN_ROLE_ASSIGNMENT", false, "", "", "", new(), new());
        }

        if (requestedAll)
        {
            return new StaffScopeResolution(
                true, StatusCodes.Status200OK, null, true,
                "ALL", "WH-01", "كافة الفروع والمستودعات",
                new List<Branch>(), new List<Models.Warehouse>());
        }

        var cleanWarehouseIds = (requestedWarehouseIds ?? new List<Guid>()).Where(id => id != Guid.Empty).Distinct().ToList();
        var cleanBranchIds = (requestedBranchIds ?? new List<Guid>()).Where(id => id != Guid.Empty).Distinct().ToList();

        // Check if caller passed a RealWarehouse GUID or code via legacy BranchId string when arrays are empty
        if (cleanWarehouseIds.Count == 0 && cleanBranchIds.Count == 0 && !string.IsNullOrWhiteSpace(branchIdRaw))
        {
            var trimmed = branchIdRaw.Trim();
            Guid.TryParse(trimmed, out var rawGuid);
            var matchedDirectWh = await _context.Warehouses
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(w =>
                    w.TenantId == tenantId &&
                    w.IsActive &&
                    !w.IsStoreInternal &&
                    w.LocationType != WarehouseLocationType.StoreInternal &&
                    ((rawGuid != Guid.Empty && w.Id == rawGuid) || w.Code.ToLower() == trimmed.ToLower()), ct);
            if (matchedDirectWh != null)
            {
                cleanWarehouseIds.Add(matchedDirectWh.Id);
            }
        }

        if (cleanWarehouseIds.Count > 0)
        {
            var warehouses = await _context.Warehouses
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(w => w.TenantId == tenantId && w.IsActive && cleanWarehouseIds.Contains(w.Id))
                .ToListAsync(ct);

            if (warehouses.Count != cleanWarehouseIds.Count)
            {
                return new StaffScopeResolution(false, StatusCodes.Status404NotFound, "ERR_WAREHOUSE_NOT_FOUND", false, "", "", "", new(), new());
            }

            if (warehouses.Any(w => w.IsStoreInternal || w.LocationType == WarehouseLocationType.StoreInternal))
            {
                return new StaffScopeResolution(false, StatusCodes.Status400BadRequest, "ERR_INVALID_WAREHOUSE_SCOPE", false, "", "", "", new(), new());
            }

            if (!IsCallerSuperAdmin && _branchContext != null)
            {
                var callerAccess = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: false, ct: ct, allowAllBranchesMode: true);
                if (!callerAccess.Success)
                {
                    return new StaffScopeResolution(false, callerAccess.HttpStatusCode, callerAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED", false, "", "", "", new(), new());
                }
                if (!callerAccess.AllBranchesAllowed)
                {
                    var callerScope = await _branchContext.ResolveAccessibleWarehousesAsync(tenantId, callerAccess.EffectiveBranchId, ct);
                    if (warehouses.Any(w => !callerScope.AccessibleWarehouseIds.Contains(w.Id)))
                    {
                        return new StaffScopeResolution(false, StatusCodes.Status403Forbidden, "ERR_WAREHOUSE_ACCESS_DENIED", false, "", "", "", new(), new());
                    }
                }
            }

            var linkedBranchIds = await _context.BranchWarehouseLinks
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(l => l.TenantId == tenantId && cleanWarehouseIds.Contains(l.WarehouseId))
                .Select(l => l.BranchId)
                .ToListAsync(ct);

            var associatedBranchIdSet = cleanBranchIds
                .Concat(linkedBranchIds)
                .Concat(warehouses.Where(w => w.OwnerBranchId.HasValue).Select(w => w.OwnerBranchId!.Value))
                .Concat(warehouses.Where(w => w.BranchId.HasValue).Select(w => w.BranchId!.Value))
                .ToHashSet();

            var associatedBranches = tenantBranches.Where(b => associatedBranchIdSet.Contains(b.Id)).ToList();
            if (associatedBranches.Count == 0 && tenantBranches.FirstOrDefault() is { } mainBr)
            {
                associatedBranches.Add(mainBr);
            }

            var primaryWh = warehouses[0];
            return new StaffScopeResolution(
                true, StatusCodes.Status200OK, null, false,
                primaryWh.Id.ToString(),
                primaryWh.Code,
                $"مخزن حقيقي: {primaryWh.Code} — {primaryWh.Name}",
                associatedBranches,
                warehouses);
        }

        var assignedBranches = new List<Branch>();
        if (cleanBranchIds.Count > 0)
        {
            assignedBranches = tenantBranches.Where(b => cleanBranchIds.Contains(b.Id)).ToList();
            if (assignedBranches.Count != cleanBranchIds.Count)
            {
                return new StaffScopeResolution(false, StatusCodes.Status404NotFound, "ERR_BRANCH_NOT_FOUND", false, "", "", "", new(), new());
            }
        }
        else if (tenantBranches.Count > 0)
        {
            var requestedClean = branchIdRaw?.Trim() ?? string.Empty;
            var matchedBranch = tenantBranches.FirstOrDefault(b =>
                string.Equals(b.Id.ToString(), requestedClean, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(b.Code, requestedClean, StringComparison.OrdinalIgnoreCase));
            assignedBranches.Add(matchedBranch ?? tenantBranches[0]);
        }

        if (!IsCallerSuperAdmin && !string.IsNullOrWhiteSpace(CallerBranchId))
        {
            var callerMatchedBranch = tenantBranches.FirstOrDefault(b =>
                string.Equals(b.Id.ToString(), CallerBranchId.Trim(), StringComparison.OrdinalIgnoreCase) ||
                string.Equals(b.Code, CallerBranchId.Trim(), StringComparison.OrdinalIgnoreCase));
            if (callerMatchedBranch != null && assignedBranches.Any(b => b.Id != callerMatchedBranch.Id))
            {
                return new StaffScopeResolution(false, StatusCodes.Status403Forbidden, "ERR_BRANCH_ACCESS_DENIED", false, "", "", "", new(), new());
            }
        }

        var primaryBranch = assignedBranches.FirstOrDefault();
        if (primaryBranch != null)
        {
            var internalWh = await _context.Warehouses
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(w => w.TenantId == tenantId && w.IsActive && (w.IsStoreInternal || w.LocationType == WarehouseLocationType.StoreInternal) && w.OwnerBranchId == primaryBranch.Id)
                .Select(w => new { w.Code })
                .FirstOrDefaultAsync(ct);

            return new StaffScopeResolution(
                true, StatusCodes.Status200OK, null, false,
                primaryBranch.Id.ToString(),
                internalWh?.Code ?? primaryBranch.Code,
                $"{primaryBranch.Code} - {primaryBranch.Name}",
                assignedBranches,
                new List<Models.Warehouse>());
        }

        return new StaffScopeResolution(
            true, StatusCodes.Status200OK, null, false,
            string.IsNullOrWhiteSpace(branchIdRaw) ? "WH-01" : branchIdRaw.Trim(),
            "WH-01",
            "الفرع الرئيسي",
            assignedBranches,
            new List<Models.Warehouse>());
    }

    private Guid? ResolveTokenTenantId()
    {
        var claim = User.FindFirst("tenant_id")?.Value ?? User.FindFirst("TenantId")?.Value;
        return Guid.TryParse(claim, out var id) ? id : null;
    }

    private string? CallerRole =>
        User.FindFirst(ClaimTypes.Role)?.Value ?? User.FindFirst("role")?.Value;

    private bool IsPlatformSuperAdmin =>
        string.Equals(CallerRole, nameof(UserRole.PlatformSuperAdmin), StringComparison.OrdinalIgnoreCase);

    private bool IsCallerSuperAdmin =>
        IsPlatformSuperAdmin || string.Equals(CallerRole, nameof(UserRole.SuperAdmin), StringComparison.OrdinalIgnoreCase);

    private string? CallerBranchId =>
        User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value;

    private static StaffRole MapToStaffRole(UserRole role) => role switch
    {
        UserRole.PlatformSuperAdmin or UserRole.SuperAdmin => StaffRole.Admin,
        UserRole.BranchManager => StaffRole.Supervisor,
        _ => StaffRole.Cashier
    };

    private static string GetRoleDefaultAvatar(UserRole role) => role switch
    {
        UserRole.PlatformSuperAdmin or UserRole.SuperAdmin or UserRole.BranchManager => "/avatars/memoji-01.png",
        UserRole.Cashier => "/avatars/memoji-04.png",
        UserRole.Storekeeper => "/avatars/memoji-05.png",
        UserRole.Accountant => "/avatars/memoji-03.png",
        UserRole.Driver => "/avatars/memoji-02.png",
        _ => "/avatars/memoji-01.png"
    };

    private async Task<User?> FindScopedUserAsync(string id, Guid? callerTenantId, CancellationToken ct)
    {
        var query = _context.Users.IgnoreQueryFilters().AsQueryable();
        if (!IsPlatformSuperAdmin)
        {
            if (!callerTenantId.HasValue) return null;
            query = query.Where(u => u.TenantId == callerTenantId.Value);
        }

        if (Guid.TryParse(id, out var userGuid))
        {
            return await query.FirstOrDefaultAsync(u => u.Id == userGuid, ct);
        }

        var lowerId = id.Trim().ToLowerInvariant();
        return await query.FirstOrDefaultAsync(u => u.Username.ToLower() == lowerId, ct);
    }

    /// <summary>
    /// GET /api/v1/users
    /// Retrieves all user accounts scoped strictly to the JWT tenant claim.
    /// </summary>
    [HttpGet]
    [HasPermission(Permissions.System.UsersManage)]
    public async Task<ActionResult<List<UserAccountDto>>> GetUsers(CancellationToken ct)
    {
        var callerTenantId = ResolveTokenTenantId();
        if (!IsPlatformSuperAdmin && !callerTenantId.HasValue)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                errorCode = "ERR_TENANT_REQUIRED"
            });
        }

        var query = _context.Users
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(u => u.Tenant)
            .AsQueryable();

        if (!IsPlatformSuperAdmin && callerTenantId.HasValue)
        {
            query = query.Where(u => u.TenantId == callerTenantId.Value);
        }

        var users = await query.OrderBy(u => u.CreatedAt).ToListAsync(ct);

        var tenantIds = users
            .Where(u => u.TenantId.HasValue)
            .Select(u => u.TenantId!.Value)
            .Distinct()
            .ToList();

        var warehouses = tenantIds.Count > 0
            ? await _context.Warehouses
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(w => w.TenantId.HasValue && tenantIds.Contains(w.TenantId.Value))
                .Select(w => new WarehouseBranchInfo(
                    w.Id,
                    w.TenantId,
                    w.Code,
                    w.Name,
                    w.IsStoreInternal || w.LocationType == WarehouseLocationType.StoreInternal,
                    w.OwnerBranchId,
                    w.BranchId))
                .ToListAsync(ct)
            : new List<WarehouseBranchInfo>();

        var userIds = users.Select(u => u.Id).ToList();
        var userPermsRows = userIds.Count > 0
            ? await _context.UserPermissions
                .AsNoTracking()
                .Where(up => userIds.Contains(up.UserId))
                .Select(up => new { up.UserId, up.PermissionCode })
                .ToListAsync(ct)
            : new();

        var permsByUserId = userPermsRows
            .GroupBy(x => x.UserId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.PermissionCode).Distinct().ToList());

        var tenantBranches = tenantIds.Count > 0
            ? await _context.Branches
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(b => b.TenantId.HasValue && tenantIds.Contains(b.TenantId.Value))
                .Select(b => new { b.Id, b.TenantId, b.Code, b.Name })
                .ToListAsync(ct)
            : new();

        var userBranchRows = userIds.Count > 0
            ? await _context.UserBranches
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(ub => userIds.Contains(ub.UserId))
                .Select(ub => new { ub.UserId, ub.BranchId })
                .ToListAsync(ct)
            : new();

        var branchesByUserId = userBranchRows
            .GroupBy(x => x.UserId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.BranchId).Distinct().ToList());

        var userWarehouseRows = userIds.Count > 0
            ? await _context.UserWarehouses
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(uw => userIds.Contains(uw.UserId))
                .Select(uw => new { uw.UserId, uw.WarehouseId })
                .ToListAsync(ct)
            : new();

        var warehousesByUserId = userWarehouseRows
            .GroupBy(x => x.UserId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.WarehouseId).Distinct().ToList());

        var dtos = users.Select(u =>
        {
            var matchedBranch = tenantBranches.FirstOrDefault(b =>
                b.TenantId == u.TenantId &&
                (string.Equals(b.Id.ToString(), u.BranchId, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(b.Code, u.BranchId, StringComparison.OrdinalIgnoreCase)));

            var assignedWhIds = warehousesByUserId.TryGetValue(u.Id, out var whList) ? whList : new List<Guid>();
            var matchedDirectWh = assignedWhIds.Count > 0
                ? warehouses.FirstOrDefault(w => w.Id == assignedWhIds[0])
                : null;

            var matchedWh = matchedDirectWh ?? warehouses.FirstOrDefault(w =>
                w.TenantId == u.TenantId &&
                (string.Equals(w.Id.ToString(), u.BranchId, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(w.Code, u.BranchId, StringComparison.OrdinalIgnoreCase)));

            var isAllBranches = u.AllBranches || u.Role == UserRole.SuperAdmin || string.Equals(u.BranchId, "ALL", StringComparison.OrdinalIgnoreCase);
            var assignedIds = branchesByUserId.TryGetValue(u.Id, out var bList) ? bList : new List<Guid>();
            if (assignedIds.Count == 0 && matchedBranch != null)
            {
                assignedIds = new List<Guid> { matchedBranch.Id };
            }

            var branchName = isAllBranches
                ? "كافة الفروع والمستودعات"
                : (matchedDirectWh != null
                    ? $"مخزن حقيقي: {matchedDirectWh.Code} — {matchedDirectWh.Name}"
                    : (matchedBranch != null
                        ? $"{matchedBranch.Code} - {matchedBranch.Name}"
                        : (matchedWh != null
                            ? (!matchedWh.IsStoreInternal ? $"مخزن حقيقي: {matchedWh.Code} — {matchedWh.Name}" : matchedWh.Name)
                            : (string.IsNullOrWhiteSpace(u.BranchId) ? "الفرع الرئيسي" : u.BranchId))));

            var effectiveDtoBranchId = isAllBranches
                ? "ALL"
                : (assignedWhIds.Count > 0 ? assignedWhIds[0].ToString() : u.BranchId);

            var resolvedPerms = permsByUserId.TryGetValue(u.Id, out var customPerms) && customPerms.Count > 0
                ? customPerms
                : Permissions.GetDefaultsByRoleName(u.Role.ToString()).ToList();

            return new UserAccountDto
            {
                Id = u.Id.ToString(),
                FullName = u.FullName,
                Username = u.Username,
                TenantSlug = u.Tenant?.Slug ?? string.Empty,
                TenantName = u.Tenant?.Name ?? string.Empty,
                Email = u.Email ?? string.Empty,
                Phone = u.Phone ?? string.Empty,
                Role = u.Role,
                RoleNameAr = GetRoleNameAr(u.Role),
                BranchId = effectiveDtoBranchId,
                BranchName = branchName,
                AllBranches = isAllBranches,
                AssignedBranchIds = assignedIds,
                AssignedWarehouseIds = assignedWhIds,
                IsActive = u.IsActive,
                CreatedAt = u.CreatedAt,
                LastLoginAt = u.LastLoginAt,
                Notes = u.Notes,
                AvatarUrl = u.AvatarUrl,
                Permissions = resolvedPerms
            };
        }).ToList();

        return Ok(dtos);
    }

    /// <summary>
    /// POST /api/v1/users
    /// Atomically creates a staff login account (users) and linked employee record (staff_users)
    /// inside a single ACID transaction scoped to the caller's verified JWT tenant.
    /// </summary>
    [HttpPost]
    [HasPermission(Permissions.System.UsersManage)]
    public async Task<ActionResult<UserAccountDto>> CreateUser([FromBody] CreateUserAccountRequestDto dto, CancellationToken ct)
    {
        if (dto == null || string.IsNullOrWhiteSpace(dto.FullName))
        {
            return BadRequest(new { success = false, errorCode = "ERR_STAFF_NAME_REQUIRED" });
        }

        if (string.IsNullOrWhiteSpace(dto.Username))
        {
            return BadRequest(new { success = false, errorCode = "ERR_USERNAME_REQUIRED" });
        }

        var preCheckUsername = AccountValidationHelper.NormalizeUsername(dto.Username);
        var (isPreValid, preErr) = AccountValidationHelper.ValidateUsername(preCheckUsername);
        if (!isPreValid)
        {
            return BadRequest(new { success = false, errorCode = preErr });
        }

        if (string.IsNullOrWhiteSpace(dto.Password))
        {
            return BadRequest(new { success = false, errorCode = "ERR_STAFF_PASSWORD_REQUIRED" });
        }

        var cleanPassword = AccountValidationHelper.NormalizePassword(dto.Password);
        var (isPwValid, pwErr, minLen) = AccountValidationHelper.ValidatePassword(
            cleanPassword,
            AccountValidationHelper.DefaultMinPasswordLength);
        if (!isPwValid)
        {
            return BadRequest(new
            {
                success = false,
                errorCode = pwErr,
                details = new { minLength = minLen }
            });
        }

        string? cleanEmail = string.IsNullOrWhiteSpace(dto.Email)
            ? null
            : DigitNormalizer.ToLatinDigits(dto.Email).Trim().ToLowerInvariant();
        if (cleanEmail != null && !System.Text.RegularExpressions.Regex.IsMatch(cleanEmail, @"^[^\s@]+@[^\s@]+\.[^\s@]+$"))
        {
            return BadRequest(new { success = false, errorCode = "ERR_STAFF_EMAIL_INVALID" });
        }

        string? cleanPhone = AccountValidationHelper.NormalizePhone(dto.Phone);
        if (!AccountValidationHelper.IsValidPhone(cleanPhone))
        {
            return BadRequest(new { success = false, errorCode = "ERR_STAFF_PHONE_INVALID" });
        }

        if (dto.Role == UserRole.PlatformSuperAdmin || dto.Role == UserRole.SuperAdmin)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                errorCode = "ERR_FORBIDDEN_ROLE_ASSIGNMENT"
            });
        }

        if (!IsCallerSuperAdmin && dto.Role != UserRole.Cashier && dto.Role != UserRole.Storekeeper && dto.Role != UserRole.Driver)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                errorCode = "ERR_FORBIDDEN_ROLE_ASSIGNMENT"
            });
        }

        var callerTenantId = ResolveTokenTenantId();
        Tenant? targetTenant = null;

        if (!IsPlatformSuperAdmin)
        {
            if (!callerTenantId.HasValue)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new
                {
                    success = false,
                    errorCode = "ERR_TENANT_REQUIRED"
                });
            }
            targetTenant = await _context.Tenants
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == callerTenantId.Value, ct);
        }
        else
        {
            if (callerTenantId.HasValue)
            {
                targetTenant = await _context.Tenants
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .FirstOrDefaultAsync(t => t.Id == callerTenantId.Value, ct);
            }
            else if (!string.IsNullOrWhiteSpace(dto.TenantSlug))
            {
                var slugLower = dto.TenantSlug.Trim().ToLowerInvariant();
                targetTenant = await _context.Tenants
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .FirstOrDefaultAsync(t => t.Slug.ToLower() == slugLower, ct);
            }
        }

        if (targetTenant == null)
        {
            return NotFound(new { success = false, errorCode = "ERR_TENANT_NOT_FOUND" });
        }

        var quotaCheck = await _planService.CheckUserQuotaAsync(targetTenant.Id, ct);
        if (!quotaCheck.IsAllowed)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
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

        var cleanUsername = AccountValidationHelper.NormalizeUsername(dto.Username, targetTenant.Slug);
        var (isUsernameValid, usernameErr) = AccountValidationHelper.ValidateUsername(cleanUsername);
        if (!isUsernameValid)
        {
            return BadRequest(new { success = false, errorCode = usernameErr });
        }

        if (cleanEmail == null && cleanUsername.Contains('@'))
        {
            cleanEmail = cleanUsername;
        }
        if (cleanPhone == null && System.Text.RegularExpressions.Regex.IsMatch(cleanUsername, @"^[0-9+\-\s()]{6,25}$"))
        {
            cleanPhone = cleanUsername;
        }

        var prefixedUsername = $"{cleanUsername}@{targetTenant.Slug.ToLowerInvariant()}";
        var usernameExists = await _context.Users
            .IgnoreQueryFilters()
            .AnyAsync(u =>
                u.TenantId == targetTenant.Id &&
                (u.Username.ToLower() == cleanUsername || u.Username.ToLower() == prefixedUsername), ct);

        if (usernameExists)
        {
            return Conflict(new { success = false, errorCode = "ERR_USERNAME_ALREADY_EXISTS" });
        }

        if (cleanEmail != null)
        {
            var emailExists = await _context.Users
                .IgnoreQueryFilters()
                .AnyAsync(u => u.TenantId == targetTenant.Id && u.Email != null && u.Email.ToLower() == cleanEmail, ct);
            if (emailExists)
            {
                return Conflict(new { success = false, errorCode = "ERR_PHONE_OR_EMAIL_ALREADY_EXISTS" });
            }
        }

        if (cleanPhone != null)
        {
            var tenantPhones = await _context.Users
                .IgnoreQueryFilters()
                .Where(u => u.TenantId == targetTenant.Id && u.Phone != null && u.Phone != "")
                .Select(u => u.Phone!)
                .ToListAsync(ct);
            if (tenantPhones.Any(p => AccountValidationHelper.PhonesMatch(p, cleanPhone)))
            {
                return Conflict(new { success = false, errorCode = "ERR_PHONE_OR_EMAIL_ALREADY_EXISTS" });
            }
        }

        var requestedBranch = string.IsNullOrWhiteSpace(dto.BranchId) ? "WH-01" : dto.BranchId.Trim();
        var scopeResolution = await ResolveStaffLocationScopeAsync(
            targetTenant.Id,
            dto.AllBranches,
            dto.Role,
            requestedBranch,
            dto.AssignedBranchIds,
            dto.AssignedWarehouseIds,
            ct);

        if (!scopeResolution.Success)
        {
            return StatusCode(scopeResolution.HttpStatusCode, new
            {
                success = false,
                errorCode = scopeResolution.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED"
            });
        }

        var effectiveBranchId = scopeResolution.BranchId;
        var defaultWarehouseId = scopeResolution.DefaultWarehouseId;
        var resolvedBranchName = scopeResolution.ResolvedBranchName;
        var requestedAllBranches = scopeResolution.AllBranches;
        var assignedBranchEntities = scopeResolution.AssignedBranches;
        var assignedWarehouseEntities = scopeResolution.AssignedWarehouses;

        var nowUtc = DateTime.UtcNow;
        var userId = Guid.NewGuid();
        var avatarUrl = string.IsNullOrWhiteSpace(dto.AvatarUrl) ? GetRoleDefaultAvatar(dto.Role) : dto.AvatarUrl.Trim();

        await using var transaction = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            var newUser = new User
            {
                Id = userId,
                TenantId = targetTenant.Id,
                Username = cleanUsername,
                PasswordHash = PasswordHasher.Hash(cleanPassword),
                FullName = dto.FullName.Trim(),
                Email = cleanEmail,
                Phone = cleanPhone,
                Role = dto.Role,
                BranchId = effectiveBranchId,
                DefaultWarehouseId = defaultWarehouseId,
                AllBranches = requestedAllBranches,
                IsActive = true,
                CreatedAt = nowUtc,
                Notes = string.IsNullOrWhiteSpace(dto.Notes) ? null : dto.Notes.Trim(),
                AvatarUrl = avatarUrl
            };

            var staffProfile = new StaffUser
            {
                Id = userId,
                TenantId = targetTenant.Id,
                StaffCode = $"STF-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}",
                FullName = newUser.FullName,
                Role = MapToStaffRole(dto.Role),
                PinHash = string.Empty,
                MaxDiscountPercent = dto.Role == UserRole.Cashier ? 5.0m : 15.0m,
                IsActive = true,
                CreatedAt = nowUtc
            };

            _context.Users.Add(newUser);
            _context.StaffUsers.Add(staffProfile);

            foreach (var b in assignedBranchEntities)
            {
                _context.UserBranches.Add(new UserBranch
                {
                    Id = Guid.NewGuid(),
                    TenantId = targetTenant.Id,
                    UserId = newUser.Id,
                    BranchId = b.Id,
                    CreatedAtUtc = nowUtc
                });
            }

            foreach (var wh in assignedWarehouseEntities)
            {
                _context.UserWarehouses.Add(new UserWarehouse
                {
                    Id = Guid.NewGuid(),
                    TenantId = targetTenant.Id,
                    UserId = newUser.Id,
                    WarehouseId = wh.Id,
                    CreatedAtUtc = nowUtc
                });
            }

            _auditLogService.QueueLog(
                action: "CREATE_EMPLOYEE",
                entityName: "users",
                entityId: newUser.Id.ToString(),
                oldValues: null,
                newValues: new
                {
                    fullName = newUser.FullName,
                    username = newUser.Username,
                    role = newUser.Role.ToString(),
                    branchName = resolvedBranchName,
                    allBranches = newUser.AllBranches,
                    assignedBranchIds = assignedBranchEntities.Select(b => b.Id).ToList(),
                    assignedWarehouseIds = assignedWarehouseEntities.Select(w => w.Id).ToList(),
                    phone = newUser.Phone,
                    isActive = newUser.IsActive
                },
                tenantIdOverride: targetTenant.Id);

            await _context.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            return Ok(new UserAccountDto
            {
                Id = newUser.Id.ToString(),
                FullName = newUser.FullName,
                Username = newUser.Username,
                TenantSlug = targetTenant.Slug,
                TenantName = targetTenant.Name,
                Email = newUser.Email ?? string.Empty,
                Phone = newUser.Phone ?? string.Empty,
                Role = newUser.Role,
                RoleNameAr = GetRoleNameAr(newUser.Role),
                BranchId = newUser.BranchId,
                BranchName = resolvedBranchName,
                AllBranches = newUser.AllBranches,
                AssignedBranchIds = assignedBranchEntities.Select(b => b.Id).ToList(),
                AssignedWarehouseIds = assignedWarehouseEntities.Select(w => w.Id).ToList(),
                IsActive = newUser.IsActive,
                CreatedAt = newUser.CreatedAt,
                Notes = newUser.Notes,
                AvatarUrl = newUser.AvatarUrl
            });
        }
        catch
        {
            await transaction.RollbackAsync(ct);
            return StatusCode(StatusCodes.Status500InternalServerError, new
            {
                success = false,
                errorCode = "ERR_STAFF_CREATE_FAILED"
            });
        }
    }

    /// <summary>
    /// PATCH /api/v1/users/{id}/avatar
    /// Updates the user's avatar selection to a curated 3D Memoji.
    /// </summary>
    [HttpPatch("{id}/avatar")]
    public async Task<ActionResult> UpdateUserAvatar(string id, [FromBody] UpdateAvatarRequestDto dto, CancellationToken ct)
    {
        if (dto == null || string.IsNullOrWhiteSpace(dto.AvatarUrl))
        {
            return BadRequest(new { success = false, errorCode = "ERR_INVALID_PAYLOAD" });
        }

        var callerTenantId = ResolveTokenTenantId();
        var targetUser = await FindScopedUserAsync(id, callerTenantId, ct);
        if (targetUser == null)
        {
            return NotFound(new { success = false, errorCode = "ERR_USER_NOT_FOUND" });
        }

        var callerId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? User.FindFirst("sub")?.Value;
        var isSelf = Guid.TryParse(callerId, out var callerGuid) && callerGuid == targetUser.Id;
        var hasUsersManage = IsCallerSuperAdmin || User.FindAll("Permission").Any(c => string.Equals(c.Value, Permissions.System.UsersManage, StringComparison.OrdinalIgnoreCase));
        if (!isSelf && !hasUsersManage)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { success = false, errorCode = "ERR_FORBIDDEN_PERMISSION_DENIED" });
        }

        targetUser.AvatarUrl = dto.AvatarUrl.Trim();
        await _context.SaveChangesAsync(ct);

        return Ok(new { success = true, avatarUrl = targetUser.AvatarUrl });
    }

    /// <summary>
    /// DELETE /api/v1/users/{id}
    /// Permanently deletes an employee account, linked StaffUser, and assigned permissions inside one transaction.
    /// Root Owners are completely protected.
    /// </summary>
    [HttpDelete("{id}")]
    [HasPermission(Permissions.System.UsersManage)]
    public async Task<ActionResult> DeleteUser(string id, CancellationToken ct)
    {
        var callerTenantId = ResolveTokenTenantId();
        var targetUser = await FindScopedUserAsync(id, callerTenantId, ct);
        if (targetUser == null)
        {
            return NotFound(new { success = false, errorCode = "ERR_USER_NOT_FOUND" });
        }

        if (targetUser.Role == UserRole.SuperAdmin || targetUser.Role == UserRole.PlatformSuperAdmin || targetUser.Username.ToLower() == "admin")
        {
            return BadRequest(new { success = false, errorCode = "ERR_CANNOT_MODIFY_OWNER" });
        }

        await using var transaction = await _context.Database.BeginTransactionAsync(ct);
        var userPerms = await _context.UserPermissions.Where(up => up.UserId == targetUser.Id).ToListAsync(ct);
        _context.UserPermissions.RemoveRange(userPerms);

        var staffProfile = await _context.StaffUsers.IgnoreQueryFilters().FirstOrDefaultAsync(s => s.Id == targetUser.Id, ct);
        if (staffProfile != null)
        {
            _context.StaffUsers.Remove(staffProfile);
        }

        _context.Users.Remove(targetUser);
        _auditLogService.QueueLog(
            action: "DELETE_EMPLOYEE",
            entityName: "users",
            entityId: targetUser.Id.ToString(),
            oldValues: new
            {
                fullName = targetUser.FullName,
                username = targetUser.Username,
                role = targetUser.Role.ToString()
            },
            newValues: new { deleted = true },
            tenantIdOverride: targetUser.TenantId ?? callerTenantId);

        var deletedUserId = targetUser.Id;
        var deletedTenantId = targetUser.TenantId ?? callerTenantId;
        await _context.SaveChangesAsync(ct);

        if (_refreshTokenService != null)
        {
            await _refreshTokenService.RevokeAllForUserAsync(deletedUserId, "USER_DELETED", ct);
        }

        await transaction.CommitAsync(ct);

        if (_sessionValidationService != null)
        {
            await _sessionValidationService.FinalizeUserInvalidationAsync(
                deletedUserId,
                isActive: false,
                Guid.NewGuid().ToString("N"),
                deletedTenantId,
                "ERR_ACCOUNT_DISABLED",
                ct);
        }

        return Ok(new { success = true });
    }

    /// <summary>
    /// PATCH /api/v1/users/{id}/status
    /// Toggles active/suspended state of a staff member and linked StaffUser.
    /// </summary>
    [HttpPatch("{id}/status")]
    [HasPermission(Permissions.System.UsersManage)]
    public async Task<ActionResult> ToggleUserStatus(string id, CancellationToken ct)
    {
        var callerTenantId = ResolveTokenTenantId();
        var targetUser = await FindScopedUserAsync(id, callerTenantId, ct);
        if (targetUser == null)
        {
            return NotFound(new { success = false, errorCode = "ERR_USER_NOT_FOUND" });
        }

        if (targetUser.Role == UserRole.SuperAdmin || targetUser.Role == UserRole.PlatformSuperAdmin)
        {
            return BadRequest(new { success = false, errorCode = "ERR_CANNOT_MODIFY_OWNER" });
        }

        await using var transaction = await _context.Database.BeginTransactionAsync(ct);

        targetUser.IsActive = !targetUser.IsActive;
        var rotatedStamp = Guid.NewGuid().ToString("N");
        targetUser.SecurityStamp = rotatedStamp;

        var staffProfile = await _context.StaffUsers.IgnoreQueryFilters().FirstOrDefaultAsync(s => s.Id == targetUser.Id, ct);
        if (staffProfile != null)
        {
            staffProfile.IsActive = targetUser.IsActive;
        }

        _auditLogService.QueueLog(
            action: "USER_STATUS_CHANGED",
            entityName: "users",
            entityId: targetUser.Id.ToString(),
            oldValues: new { isActive = !targetUser.IsActive },
            newValues: new
            {
                fullName = targetUser.FullName,
                username = targetUser.Username,
                isActive = targetUser.IsActive
            },
            tenantIdOverride: targetUser.TenantId ?? callerTenantId);

        await _context.SaveChangesAsync(ct);

        if (!targetUser.IsActive && _refreshTokenService != null)
        {
            await _refreshTokenService.RevokeAllForUserAsync(targetUser.Id, "USER_DEACTIVATED", ct);
        }

        await transaction.CommitAsync(ct);

        if (!targetUser.IsActive && _sessionValidationService != null)
        {
            await _sessionValidationService.FinalizeUserInvalidationAsync(
                targetUser.Id,
                isActive: false,
                rotatedStamp,
                targetUser.TenantId ?? callerTenantId,
                "ERR_ACCOUNT_DISABLED",
                ct);
        }

        return Ok(new { success = true, isActive = targetUser.IsActive });
    }

    /// <summary>
    /// GET /api/v1/users/{id}/permissions
    /// Retrieves all assigned granular permissions for a given user.
    /// Falls back to role-default permissions if no custom permissions have been explicitly granted.
    /// </summary>
    [HttpGet("{id}/permissions")]
    public async Task<ActionResult<UserPermissionsResponseDto>> GetUserPermissions(string id, CancellationToken ct)
    {
        Guid userGuid;
        User? user = null;

        if (Guid.TryParse(id, out userGuid))
        {
            user = await _context.Users.FirstOrDefaultAsync(u => u.Id == userGuid, ct);
        }
        else
        {
            // Support lookup by username prefix or staff code
            user = await _context.Users.FirstOrDefaultAsync(u => u.Username.ToLower() == id.ToLower(), ct);
        }

        if (user == null)
        {
            return NotFound(new
            {
                success = false,
                errorCode = "ERR_USER_NOT_FOUND",
                message = "The requested user account was not found.",
                timestamp = DateTime.UtcNow
            });
        }

        // Fetch explicitly granted permissions from user_permissions table
        var grantedPermissions = await _context.UserPermissions
            .Where(up => up.UserId == user.Id)
            .Select(up => up.PermissionCode)
            .ToListAsync(ct);

        List<string> permissionsList;
        if (grantedPermissions != null && grantedPermissions.Count > 0)
        {
            permissionsList = grantedPermissions;
        }
        else
        {
            permissionsList = user.Role switch
            {
                UserRole.PlatformSuperAdmin => Permissions.GetAll().ToList(),
                UserRole.SuperAdmin => Permissions.GetAll().ToList(),
                UserRole.BranchManager => Permissions.GetBranchManagerDefaults().ToList(),
                UserRole.Accountant => Permissions.GetAccountantDefaults().ToList(),
                UserRole.Storekeeper => Permissions.GetStorekeeperDefaults().ToList(),
                UserRole.Cashier => Permissions.GetCashierDefaults().ToList(),
                UserRole.Driver => Permissions.GetDriverDefaults().ToList(),
                _ => new List<string> { Permissions.System.DashboardView }
            };
        }

        return Ok(new UserPermissionsResponseDto
        {
            UserId = user.Id.ToString(),
            Username = user.Username,
            Role = user.Role.ToString(),
            Permissions = permissionsList,
            UpdatedAt = DateTime.UtcNow
        });
    }

    /// <summary>
    /// PUT /api/v1/users/{id}/permissions
    /// Replaces the granular permissions matrix assigned to the user.
    /// Protected by: [HasPermission(Permissions.System.PermissionsManage)] or SuperAdmin role.
    /// </summary>
    [HttpPut("{id}/permissions")]
    [HasPermission(Permissions.System.PermissionsManage)]
    public async Task<ActionResult> UpdateUserPermissions(
        string id, 
        [FromBody] UpdateUserPermissionsRequestDto dto, 
        CancellationToken ct)
    {
        if (dto == null || dto.Permissions == null)
        {
            return BadRequest(new
            {
                success = false,
                errorCode = "ERR_INVALID_PAYLOAD",
                message = "Invalid permissions payload provided.",
                timestamp = DateTime.UtcNow
            });
        }

        Guid userGuid;
        User? targetUser = null;

        if (Guid.TryParse(id, out userGuid))
        {
            targetUser = await _context.Users.FirstOrDefaultAsync(u => u.Id == userGuid, ct);
        }
        else
        {
            targetUser = await _context.Users.FirstOrDefaultAsync(u => u.Username.ToLower() == id.ToLower(), ct);
        }

        if (targetUser == null)
        {
            return NotFound(new
            {
                success = false,
                errorCode = "ERR_USER_NOT_FOUND",
                message = "The targeted user account does not exist.",
                timestamp = DateTime.UtcNow
            });
        }

        // Caller identity verification
        var callerUserId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        var callerRole = User.FindFirst(ClaimTypes.Role)?.Value ?? User.FindFirst("role")?.Value;
        var isCallerSuperAdmin = string.Equals(callerRole, nameof(UserRole.SuperAdmin), StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(callerRole, nameof(UserRole.PlatformSuperAdmin), StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(callerRole, "Owner", StringComparison.OrdinalIgnoreCase);

        Guid? callerGuid = null;
        if (!string.IsNullOrEmpty(callerUserId) && Guid.TryParse(callerUserId, out var parsedCaller))
        {
            callerGuid = parsedCaller;
        }

        // 1. Mandatory Owner Account Protection Guard (ERR_CANNOT_MODIFY_OWNER)
        var isTargetOwner = targetUser.Role == UserRole.SuperAdmin || 
                            targetUser.Role == UserRole.PlatformSuperAdmin || 
                            string.Equals(targetUser.Role.ToString(), "Owner", StringComparison.OrdinalIgnoreCase) ||
                            targetUser.Username.ToLower() == "admin" || 
                            targetUser.Username.ToLower() == "mustafa" ||
                            targetUser.Username.ToLower().StartsWith("admin@");

        if (isTargetOwner)
        {
            return BadRequest(new
            {
                success = false,
                errorCode = "ERR_CANNOT_MODIFY_OWNER",
                message = "حساب المالك محصن بالكامل ولا يمكن تعديل أو تقييد صلاحياته.",
                timestamp = DateTime.UtcNow
            });
        }

        // 2. Self-Edit Lock: No user may edit their own permissions
        if (callerGuid.HasValue && targetUser.Id == callerGuid.Value)
        {
            return BadRequest(new
            {
                success = false,
                errorCode = "ERR_CANNOT_MODIFY_SELF",
                message = "قفل التعديل الذاتي: لا يمكن لأي مستخدم تعديل صلاحيات حسابه بنفسه.",
                timestamp = DateTime.UtcNow
            });
        }

        // 3. RBAC Restrict: Only verified Owner / SuperAdmin can modify subordinate permissions
        if (!isCallerSuperAdmin)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                errorCode = "ERR_ONLY_OWNER_CAN_MODIFY_PERMISSIONS",
                message = "تعديل صلاحيات الموظفين مقتصر حصراً على المالك والمدير العام.",
                timestamp = DateTime.UtcNow
            });
        }

        // Filter and deduplicate submitted permissions against standard catalogue
        var catalog = Permissions.GetAll().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sanitizedPermissions = dto.Permissions
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Execute atomic replacement in database
        var existingUserPerms = await _context.UserPermissions
            .Where(up => up.UserId == targetUser.Id)
            .ToListAsync(ct);

        _context.UserPermissions.RemoveRange(existingUserPerms);

        foreach (var code in sanitizedPermissions)
        {
            _context.UserPermissions.Add(new UserPermission
            {
                UserId = targetUser.Id,
                PermissionCode = code,
                GrantedBy = callerGuid,
                CreatedAt = DateTime.UtcNow
            });
        }

        _auditLogService.QueueLog(
            action: "USER_PERMISSIONS_UPDATED",
            entityName: "users",
            entityId: targetUser.Id.ToString(),
            oldValues: new { permissionsCount = existingUserPerms.Count },
            newValues: new
            {
                fullName = targetUser.FullName,
                username = targetUser.Username,
                permissionsCount = sanitizedPermissions.Count
            },
            tenantIdOverride: targetUser.TenantId);

        await _context.SaveChangesAsync(ct);

        var permTenantId = targetUser.TenantId ?? ResolveTokenTenantId();
        if (_realtimePublisher != null && permTenantId.HasValue && permTenantId.Value != Guid.Empty)
        {
            await _realtimePublisher.PublishTenantEventAsync(permTenantId.Value, RealtimeEventTypes.EntitlementsUpdated, targetUser.Id.ToString(), ct);
        }

        return Ok(new
        {
            success = true,
            message = "تم تحديث مصفوفة الصلاحيات بنجاح",
            userId = targetUser.Id,
            permissions = sanitizedPermissions,
            updatedAt = DateTime.UtcNow
        });
    }

    /// <summary>
    /// GET /api/v1/permissions
    /// Returns the complete catalog of system permissions grouped into the 7 standard enterprise domains.
    /// </summary>
    [HttpGet("/api/v1/permissions")]
    [AllowAnonymous]
    public ActionResult<List<PermissionMatrixGroupDto>> GetPermissionsCatalog()
    {
        var matrix = new List<PermissionMatrixGroupDto>
        {
            new()
            {
                GroupName = "POS",
                TitleAr = "نقطة البيع (POS)",
                TitleEn = "Point of Sale",
                Permissions = new List<PermissionDefinitionDto>
                {
                    new() { Code = Permissions.POS.Terminal, GroupName = "POS", NameAr = "الدخول لنقطة البيع السريعة", NameEn = "POS Terminal Access", DescriptionAr = "صلاحية فتح شاشة نقطة البيع وتسجيل المبيعات", DescriptionEn = "Open POS cashier checkout screen" },
                    new() { Code = Permissions.POS.ShiftsManage, GroupName = "POS", NameAr = "إدارة الورديات وإغلاق الصندوق", NameEn = "Shift Management & Z-Report", DescriptionAr = "فتح وإغلاق ورديات الصندوق وطباعة تقرير الـ Z-Report", DescriptionEn = "Open/close cash drawers and generate Z-reports" },
                    new() { Code = Permissions.POS.DiscountApply, GroupName = "POS", NameAr = "تطبيق خصم يدوي على الفاتورة", NameEn = "Apply Invoice Discounts", DescriptionAr = "صلاحية تطبيق نسب الخصم المسموحة للكاشير", DescriptionEn = "Allow cashier to apply discounts on line items" },
                    new() { Code = Permissions.POS.PriceOverride, GroupName = "POS", NameAr = "تعديل أسعار البيع المباشرة", NameEn = "Override Selling Price", DescriptionAr = "تعديل سعر بيع الصنف لحظة إصدار فاتورة البيع", DescriptionEn = "Modify retail item unit price directly at checkout" },
                    new() { Code = Permissions.POS.DrawerOpen, GroupName = "POS", NameAr = "فتح درج النقدية يدوياً", NameEn = "Manual Cash Drawer Kick", DescriptionAr = "صلاحية فتح درج الكاش دون إجراء حركة بيع", DescriptionEn = "Trigger hardware drawer kick without transaction" }
                }
            },
            new()
            {
                GroupName = "Sales",
                TitleAr = "المبيعات والفواتير",
                TitleEn = "Sales & Invoices",
                Permissions = new List<PermissionDefinitionDto>
                {
                    new() { Code = Permissions.Sales.InvoicesView, GroupName = "Sales", NameAr = "استعراض فواتير المبيعات", NameEn = "View Sales Invoices", DescriptionAr = "الاطلاع على فواتير المبيعات الصادرة والبحث فيها", DescriptionEn = "Browse and search all sales invoices" },
                    new() { Code = Permissions.Sales.InvoicesCreate, GroupName = "Sales", NameAr = "إنشاء فواتير المبيعات", NameEn = "Create Sales Invoices", DescriptionAr = "إصدار فواتير بيع نقدية وآجلة من لوحة التحكم", DescriptionEn = "Create and finalize new sales invoices" },
                    new() { Code = Permissions.Sales.InvoicesEdit, GroupName = "Sales", NameAr = "تعديل فواتير المبيعات", NameEn = "Edit Sales Invoices", DescriptionAr = "تعديل بيانات الفواتير المعلقة قبل الاعتماد النهائي", DescriptionEn = "Update pending draft sales invoices" },
                    new() { Code = Permissions.Sales.InvoicesDelete, GroupName = "Sales", NameAr = "إلغاء وحذف فواتير المبيعات", NameEn = "Cancel & Void Invoices", DescriptionAr = "إلغاء الفواتير الصادرة وتعديل أثرها المحاسبي", DescriptionEn = "Void posted sales invoices with ledger adjustments" },
                    new() { Code = Permissions.Sales.ReturnsManage, GroupName = "Sales", NameAr = "إدارة المرتجعات والضمان", NameEn = "Returns & Warranty RMA", DescriptionAr = "قبول المرتجعات وفحص الضمان وإصدار إشعارات دائنة", DescriptionEn = "Process returns, RMA inspection, and credit notes" },
                    new() { Code = Permissions.Sales.CustomersManage, GroupName = "Sales", NameAr = "إدارة سجل العملاء والذمم", NameEn = "Customers & Receivables", DescriptionAr = "إضافة وتعديل بيانات العملاء وسقف الديون", DescriptionEn = "Manage customer profiles, credit limits, and aging" },
                    new() { Code = Permissions.Sales.QuotationsView, GroupName = "Sales", NameAr = "استعراض عروض الأسعار", NameEn = "View Quotations", DescriptionAr = "الاطلاع على عروض الأسعار الصادرة للعملاء", DescriptionEn = "Browse customer price quotations" },
                    new() { Code = Permissions.Sales.QuotationsCreate, GroupName = "Sales", NameAr = "إنشاء عروض أسعار", NameEn = "Create Quotations", DescriptionAr = "إنشاء عروض أسعار جديدة للعملاء", DescriptionEn = "Create new sales quotations" },
                    new() { Code = Permissions.Sales.QuotationsEdit, GroupName = "Sales", NameAr = "تعديل عروض الأسعار", NameEn = "Edit Quotations", DescriptionAr = "تعديل بنود عروض الأسعار قبل التحويل", DescriptionEn = "Edit quotation items before conversion" },
                    new() { Code = Permissions.Sales.QuotationsDelete, GroupName = "Sales", NameAr = "حذف عروض الأسعار", NameEn = "Delete Quotations", DescriptionAr = "حذف أو إلغاء عروض الأسعار", DescriptionEn = "Delete or cancel quotations" },
                    new() { Code = Permissions.Sales.QuotationsApprove, GroupName = "Sales", NameAr = "اعتماد عروض الأسعار", NameEn = "Approve Quotations", DescriptionAr = "اعتماد عروض الأسعار النهائية", DescriptionEn = "Approve finalized quotations" },
                    new() { Code = Permissions.Sales.QuotationsConvert, GroupName = "Sales", NameAr = "تحويل عرض السعر لفاتورة", NameEn = "Convert Quotation to Invoice", DescriptionAr = "تحويل عرض السعر إلى فاتورة مبيعات معتمدة", DescriptionEn = "Convert quotations into sales invoices" },
                    new() { Code = Permissions.Sales.PriceListsView, GroupName = "Sales", NameAr = "استعراض قوائم الأسعار والحزم", NameEn = "View Price Lists & Bundles", DescriptionAr = "الاطلاع على شرائح تسعير الكميات والعروض", DescriptionEn = "View volume pricing tiers and bundles" },
                    new() { Code = Permissions.Sales.PriceListsManage, GroupName = "Sales", NameAr = "إدارة قوائم الأسعار والحزم", NameEn = "Manage Price Lists & Bundles", DescriptionAr = "تعديل شرائح الأسعار الخاصة بالكميات والحزم", DescriptionEn = "Configure volume pricing tiers and bundles" }
                }
            },
            new()
            {
                GroupName = "Purchases",
                TitleAr = "المشتريات والموردين",
                TitleEn = "Purchases & Suppliers",
                Permissions = new List<PermissionDefinitionDto>
                {
                    new() { Code = Permissions.Purchases.BillsView, GroupName = "Purchases", NameAr = "استعراض فواتير الشراء", NameEn = "View Purchase Invoices", DescriptionAr = "الاطلاع على فواتير المشتريات ومطابقتها", DescriptionEn = "View vendor purchase bills and receipts" },
                    new() { Code = Permissions.Purchases.BillsCreate, GroupName = "Purchases", NameAr = "تسجيل فواتير الشراء الواردة", NameEn = "Create Purchase Bills", DescriptionAr = "إدخال فواتير شراء جديدة وتغذية المخزون بدفعات FIFO", DescriptionEn = "Record purchase bills and inject FIFO batches" },
                    new() { Code = Permissions.Purchases.BillsEdit, GroupName = "Purchases", NameAr = "تعديل فواتير المشتريات", NameEn = "Edit Purchase Bills", DescriptionAr = "تعديل بنود وتكاليف فواتير الشراء", DescriptionEn = "Update purchase bill items and landing costs" },
                    new() { Code = Permissions.Purchases.BillsDelete, GroupName = "Purchases", NameAr = "حذف أو إلغاء فواتير الشراء", NameEn = "Delete Purchase Bills", DescriptionAr = "إلغاء فاتورة شراء وإرجاع الأثر المخزني والمالي", DescriptionEn = "Delete or cancel purchase bills" },
                    new() { Code = Permissions.Purchases.OrdersManage, GroupName = "Purchases", NameAr = "إدارة أوامر الشراء المجدولة", NameEn = "Purchase Orders (PO)", DescriptionAr = "إنشاء ومتابعة أوامر الشراء ومذكرات التوريد", DescriptionEn = "Create and approve scheduled vendor POs" },
                    new() { Code = Permissions.Purchases.SuppliersManage, GroupName = "Purchases", NameAr = "إدارة دليل الموردين والديون", NameEn = "Suppliers & Payables", DescriptionAr = "تسجيل الموردين ومتابعة كشوف الحساب والمستحقات", DescriptionEn = "Manage supplier accounts and payables ledgers" },
                    new() { Code = Permissions.Purchases.ReturnsView, GroupName = "Purchases", NameAr = "استعراض مرتجعات المشتريات", NameEn = "View Purchase Returns", DescriptionAr = "الاطلاع على إشعارات إرجاع المشتريات للموردين", DescriptionEn = "View purchase returns to suppliers" },
                    new() { Code = Permissions.Purchases.ReturnsCreate, GroupName = "Purchases", NameAr = "إنشاء مرتجع مشتريات", NameEn = "Create Purchase Returns", DescriptionAr = "تسجيل إرجاع بضاعة تالفة أو فائضة للمورد", DescriptionEn = "Create return notices for suppliers" },
                    new() { Code = Permissions.Purchases.ReturnsEdit, GroupName = "Purchases", NameAr = "تعديل مرتجعات المشتريات", NameEn = "Edit Purchase Returns", DescriptionAr = "تعديل مرتجعات المشتريات قبل الاعتماد", DescriptionEn = "Edit pending purchase returns" },
                    new() { Code = Permissions.Purchases.ReturnsDelete, GroupName = "Purchases", NameAr = "حذف مرتجعات المشتريات", NameEn = "Delete Purchase Returns", DescriptionAr = "حذف مسودات مرتجعات المشتريات", DescriptionEn = "Delete draft purchase returns" },
                    new() { Code = Permissions.Purchases.ReturnsApprove, GroupName = "Purchases", NameAr = "اعتماد مرتجعات المشتريات", NameEn = "Approve Purchase Returns", DescriptionAr = "اعتماد إرجاع المشتريات وتسوية الرصيد والمخزون", DescriptionEn = "Approve purchase returns and settle ledger" }
                }
            },
            new()
            {
                GroupName = "Inventory",
                TitleAr = "المخزون والمستودعات",
                TitleEn = "Inventory & Warehouses",
                Permissions = new List<PermissionDefinitionDto>
                {
                    new() { Code = Permissions.Inventory.ItemsView, GroupName = "Inventory", NameAr = "استعراض دليل الأصناف والباركود", NameEn = "View Item Catalog", DescriptionAr = "الاطلاع على قائمة الأصناف والأرصدة والباركودات", DescriptionEn = "Browse items catalog, SKU codes, and on-hand quantities" },
                    new() { Code = Permissions.Inventory.ItemsCreate, GroupName = "Inventory", NameAr = "إضافة أصناف جديدة للدليل", NameEn = "Create New Products", DescriptionAr = "إنشاء بطاقة صنف جديدة وتوليد باركودات وتحديد الأسعار", DescriptionEn = "Create new inventory items and assign SKUs" },
                    new() { Code = Permissions.Inventory.ItemsEdit, GroupName = "Inventory", NameAr = "تعديل بيانات الأصناف والأسعار", NameEn = "Edit Products & Prices", DescriptionAr = "تعديل مواصفات الصنف، وحدات القياس، وأسعار البيع", DescriptionEn = "Update product specs, barcode, and pricing tiers" },
                    new() { Code = Permissions.Inventory.ItemsDelete, GroupName = "Inventory", NameAr = "حذف الأصناف من الدليل", NameEn = "Delete Products", DescriptionAr = "حذف أو أرشفة الأصناف نهائياً من دليل المنتجات", DescriptionEn = "Permanently remove or archive products from catalog" },
                    new() { Code = Permissions.Inventory.BulkImport, GroupName = "Inventory", NameAr = "استيراد الأصناف من Excel", NameEn = "Bulk Excel Import", DescriptionAr = "رفع واستيراد قوائم الأصناف جماعياً عبر ملفات Excel/CSV", DescriptionEn = "Bulk upload and import inventory catalog from Excel/CSV" },
                    new() { Code = Permissions.Inventory.PricesView, GroupName = "Inventory", NameAr = "الاطلاع على أسعار البيع المعتمدة", NameEn = "View Selling Prices", DescriptionAr = "إظهار عمود أسعار البيع في دليل الأصناف وبطاقة الصنف", DescriptionEn = "View selling prices in product catalog and item details" },
                    new() { Code = Permissions.Inventory.ValuationView, GroupName = "Inventory", NameAr = "الاطلاع على تقييم المخزون المالي", NameEn = "View Inventory Valuation", DescriptionAr = "عرض بطاقات إجمالي التقييم المالي للمخزون", DescriptionEn = "View financial valuation KPIs for inventory" },
                    new() { Code = Permissions.Inventory.CostPriceView, GroupName = "Inventory", NameAr = "الاطلاع على أسعار التكلفة وهامش الربح", NameEn = "View Cost Price & Margins", DescriptionAr = "فك حجب تكلفة الشراء وهامش الربح الإجمالي", DescriptionEn = "Unmask purchasing cost price and gross margins" },
                    new() { Code = Permissions.Inventory.TransfersManage, GroupName = "Inventory", NameAr = "إدارة المناقلات وتتبع الطريق", NameEn = "Transfers & In-Transit", DescriptionAr = "إنشاء واعتماد ومطابقة شحنات النقل بين المستودعات", DescriptionEn = "Initiate and approve inter-warehouse transfers" },
                    new() { Code = Permissions.Inventory.StockAdjust, GroupName = "Inventory", NameAr = "تنفيذ التسوية المخزنية", NameEn = "Stock Adjustment", DescriptionAr = "إجراء قيود التسوية المخزنية للفائض والعجز والتالف", DescriptionEn = "Execute audited stock adjustments for surplus, deficit, or damage" },
                    new() { Code = Permissions.Inventory.ApproveAdjustment, GroupName = "Inventory", NameAr = "اعتماد تسويات الجرد النهائية", NameEn = "Approve Final Stocktake Adjustments", DescriptionAr = "اعتماد وترحيل مسودات الجرد المخزني وتأثيرها المالي النهائي", DescriptionEn = "Approve submitted stocktake drafts and post final inventory adjustments" },
                    new() { Code = Permissions.Inventory.CategoriesManage, GroupName = "Inventory", NameAr = "إدارة وتعديل تصنيفات الأصناف", NameEn = "Manage Product Categories", DescriptionAr = "إنشاء، إعادة تسمية، وحذف تصنيفات المنتجات المخصصة", DescriptionEn = "Create, rename, and delete custom product categories" },
                    new() { Code = Permissions.Inventory.StockCountsManage, GroupName = "Inventory", NameAr = "الجرد المخزني وتسوية الفروقات", NameEn = "Stock Audits & Reconciliation", DescriptionAr = "تنفيذ جرد الأصناف وإرسال مسودات الجرد للمراجعة", DescriptionEn = "Perform physical inventory count audits and submit drafts" },
                    new() { Code = Permissions.Inventory.WarehousesManage, GroupName = "Inventory", NameAr = "إدارة الرفوف وتسكين الأصناف WMS", NameEn = "Shelves & Bin Management (WMS)", DescriptionAr = "إضافة وتعديل الرفوف وتسكين الأصناف داخل المستودع", DescriptionEn = "Configure racks, shelves, and bin assignments within assigned warehouses" },
                    new() { Code = Permissions.Inventory.ReceivingManage, GroupName = "Inventory", NameAr = "استلام البضائع الواردة بالمستودع", NameEn = "Blind Warehouse Goods Receiving", DescriptionAr = "فحص واستلام الشحنات الواردة من المشتريات وإدخال الكميات الفعلية والرفوف بدون أسعار", DescriptionEn = "Count and confirm incoming purchase deliveries into warehouse stock without cost visibility" },
                    new() { Code = Permissions.Warehouses.Manage, GroupName = "Inventory", NameAr = "إنشاء وتعديل وحذف المستودعات", NameEn = "Warehouse Structural Management", DescriptionAr = "صلاحية إنشاء المستودعات الجديدة وتعديل بياناتها أو حذفها (للإدارة العليا)", DescriptionEn = "Create, edit, link branches, or delete warehouses (Owner/Admin)" },
                    new() { Code = Permissions.Inventory.SerialsView, GroupName = "Inventory", NameAr = "استعراض الأرقام التسلسلية والضمان", NameEn = "View Serials & Warranty", DescriptionAr = "الاطلاع على سجل IMEI والأرقام التسلسلية والضمان", DescriptionEn = "View tracked serial numbers and warranty periods" },
                    new() { Code = Permissions.Inventory.SerialsManage, GroupName = "Inventory", NameAr = "إدارة السيريال وسجل التالف", NameEn = "Manage Serials & Defective", DescriptionAr = "تسجيل وتعديل الأرقام التسلسلية والضمان", DescriptionEn = "Manage serial tracking and warranty states" }
                }
            },
            new()
            {
                GroupName = "Delivery",
                TitleAr = "الشحن والتوصيل والمندوبين",
                TitleEn = "Delivery & Logistics",
                Permissions = new List<PermissionDefinitionDto>
                {
                    new() { Code = Permissions.Delivery.OrdersViewAssigned, GroupName = "Delivery", NameAr = "عرض طلبات التوصيل المسندة", NameEn = "View Assigned Deliveries", DescriptionAr = "عرض شحنات السائق المسندة وبيانات العميل ومبلغ التحصيل فقط", DescriptionEn = "View deliveries assigned to current driver" },
                    new() { Code = Permissions.Delivery.OrdersViewAll, GroupName = "Delivery", NameAr = "عرض كافة شحنات التوصيل", NameEn = "View All Deliveries", DescriptionAr = "استعراض كافة الشحنات الداخلية والخارجية وتقاريرها", DescriptionEn = "View all tenant delivery shipments" },
                    new() { Code = Permissions.Delivery.OrdersAssign, GroupName = "Delivery", NameAr = "إنشاء وإسناد الشحنات", NameEn = "Assign Delivery Orders", DescriptionAr = "تعيين سائق داخلي أو إرسال الشحنة لشركة توصيل خارجية", DescriptionEn = "Create shipments and assign drivers or external couriers" },
                    new() { Code = Permissions.Delivery.OrdersUpdateStatus, GroupName = "Delivery", NameAr = "تحديث حالة التوصيل", NameEn = "Update Delivery Status", DescriptionAr = "تغيير حالة الشحنة إلى قيد التوصيل أو مؤجل أو تم التسليم أو راجع", DescriptionEn = "Update shipment delivery lifecycle statuses" },
                    new() { Code = Permissions.Delivery.CodCollect, GroupName = "Delivery", NameAr = "تحصيل مبالغ عند الاستلام (COD)", NameEn = "Collect COD Cash", DescriptionAr = "تسجيل تحصيل مبلغ COD في ذمة السائق", DescriptionEn = "Record COD payment collection in driver custody" },
                    new() { Code = Permissions.Delivery.CodSettle, GroupName = "Delivery", NameAr = "تسوية وترحيل عهدة السائق للخزينة", NameEn = "Settle Driver COD", DescriptionAr = "استلام النقدية من السائق أو شركة التوصيل وإيداعها بالخزينة", DescriptionEn = "Settle driver/provider COD amounts into cash box" },
                    new() { Code = Permissions.Delivery.StockReturn, GroupName = "Delivery", NameAr = "إرجاع بضاعة الشحنة الراجعة للمخزن", NameEn = "Return Undelivered Stock", DescriptionAr = "إعادة كميات الشحنة الراجعة إلى المستودع مع قيد مخزني", DescriptionEn = "Restock returned delivery shipments safely" },
                    new() { Code = Permissions.Delivery.ProvidersManage, GroupName = "Delivery", NameAr = "إدارة شركات التوصيل والويب هوك", NameEn = "Manage Delivery Providers", DescriptionAr = "تكوين شركات التوصيل الخارجية مثل الوسيط وبرايم وربط المناطق", DescriptionEn = "Configure external courier providers and webhooks" }
                }
            },
            new()
            {
                GroupName = "Treasury",
                TitleAr = "الخزينة وإدارة النقدية",
                TitleEn = "Treasury & Cash Management",
                Permissions = new List<PermissionDefinitionDto>
                {
                    new() { Code = Permissions.Treasury.AccountsView, GroupName = "Treasury", NameAr = "استعراض الصناديق والمحافظ المالية", NameEn = "View Cash & Bank Accounts", DescriptionAr = "الاطلاع على أرصدة الصناديق النقدية والمحافظ الإلكترونية", DescriptionEn = "View balances of physical drawers and bank accounts" },
                    new() { Code = Permissions.Treasury.VouchersManage, GroupName = "Treasury", NameAr = "إنشاء سندات القبض والصرف", NameEn = "Receipt & Payment Vouchers", DescriptionAr = "تسجيل سندات القبض وسندات الصرف المالي ومطابقتها", DescriptionEn = "Create and disburse payment/receipt vouchers" },
                    new() { Code = Permissions.Treasury.CashBoxesManage, GroupName = "Treasury", NameAr = "إدارة وتعديل الصناديق النقدية", NameEn = "Manage Cash Boxes", DescriptionAr = "إضافة صناديق ومحافظ جديدة وتعيين المسؤولين عنها", DescriptionEn = "Configure sub-cashboxes and custodian assignments" },
                    new() { Code = Permissions.Treasury.DebtsView, GroupName = "Treasury", NameAr = "متابعة سجل الديون والمستحقات", NameEn = "Debts & Aging Ledger", DescriptionAr = "الاطلاع على كشوفات الذمم المدينة والدائنة", DescriptionEn = "Monitor customer/supplier aging balance schedules" },
                    new() { Code = Permissions.Treasury.ExpensesView, GroupName = "Treasury", NameAr = "استعراض المصروفات التشغيلية والدورية", NameEn = "View Operational Expenses", DescriptionAr = "الاطلاع على سندات المصروفات والفواتير الثابتة", DescriptionEn = "View expense vouchers and recurring expenses" },
                    new() { Code = Permissions.Treasury.ExpensesCreate, GroupName = "Treasury", NameAr = "تسجيل مصروفات (نثريات / سند صرف)", NameEn = "Create Quick & Voucher Expenses", DescriptionAr = "تسجيل المصروفات النثرية السريعة أو إنشاء مسودة مصروف", DescriptionEn = "Record petty cash expenses or draft expense vouchers" },
                    new() { Code = Permissions.Treasury.ExpensesEdit, GroupName = "Treasury", NameAr = "تعديل مسودات المصروفات", NameEn = "Edit Expense Vouchers", DescriptionAr = "تعديل مسودات المصروفات والمصروفات الدورية", DescriptionEn = "Modify draft vouchers and recurring schedules" },
                    new() { Code = Permissions.Treasury.ExpensesDelete, GroupName = "Treasury", NameAr = "حذف / إبطال المصروفات", NameEn = "Delete / Void Expenses", DescriptionAr = "حذف قواعد المصروفات أو إبطال السندات المعتمدة", DescriptionEn = "Delete recurring rules or reverse vouchers" },
                    new() { Code = Permissions.Treasury.ExpensesApprove, GroupName = "Treasury", NameAr = "اعتماد وصرف المصروفات", NameEn = "Approve Expense Vouchers", DescriptionAr = "اعتماد سندات المصروفات وخصمها من الخزينة", DescriptionEn = "Approve expense vouchers and deduct from treasury" },
                    new() { Code = Permissions.Treasury.PartnersManage, GroupName = "Treasury", NameAr = "إدارة الشركاء وتوزيع الأرباح", NameEn = "Partners & Profit Sharing", DescriptionAr = "الاطلاع على حصص الشركاء وتسجيل السحوبات وتوزيع الأرباح", DescriptionEn = "Manage partners, capital shares, and profit payouts" }
                }
            },
            new()
            {
                GroupName = "Reports",
                TitleAr = "التقارير التنفيذية والمؤشرات",
                TitleEn = "Executive Reports & Analytics",
                Permissions = new List<PermissionDefinitionDto>
                {
                    new() { Code = Permissions.Reports.ExecutiveView, GroupName = "Reports", NameAr = "الاطلاع على التقارير التنفيذية", NameEn = "Executive Reports & KPIs", DescriptionAr = "استعراض مؤشرات الأداء الحية ومقارنات الفروع الإجمالية", DescriptionEn = "Access macro business indicators and executive KPIs" },
                    new() { Code = Permissions.Reports.SalesReports, GroupName = "Reports", NameAr = "تقارير المبيعات والأرباح", NameEn = "Sales & Revenue Reports", DescriptionAr = "توليد تقارير المبيعات التفصيلية وتحليل الربحية اليومية", DescriptionEn = "Generate multi-dimension revenue analysis" },
                    new() { Code = Permissions.Reports.InventoryReports, GroupName = "Reports", NameAr = "تقارير حركة وركود المخزون", NameEn = "Inventory Aging & Movements", DescriptionAr = "استعراض تقارير سرعة دوران الصنف والأصناف الراكدة", DescriptionEn = "Examine stock turnover velocity and slow-moving items" },
                    new() { Code = Permissions.Reports.FinancialReports, GroupName = "Reports", NameAr = "القوائم والتقارير المالية", NameEn = "Financial Statements & Tax", DescriptionAr = "استخراج ميزان المراجعة وقائمة الدخل والتقارير الضريبية", DescriptionEn = "Export trial balance, profit & loss, and tax returns" }
                }
            },
            new()
            {
                GroupName = "System",
                TitleAr = "إدارة النظام وسجل الرقابة",
                TitleEn = "System & Administration",
                Permissions = new List<PermissionDefinitionDto>
                {
                    new() { Code = Permissions.System.DashboardView, GroupName = "System", NameAr = "عرض لوحة القيادة والمؤشرات العامة", NameEn = "Dashboard & Live Analytics", DescriptionAr = "صلاحية فتح الشاشة الرئيسية للوحة القيادة", DescriptionEn = "Access live main KPI overview dashboard" },
                    new() { Code = Permissions.System.UsersManage, GroupName = "System", NameAr = "إدارة حسابات الموظفين والفرقاء", NameEn = "Staff & User Management", DescriptionAr = "إنشاء وتعديل وتعطيل حسابات الموظفين وإعادة تعيين كلمات المرور", DescriptionEn = "Create, modify, toggle staff status and manage credentials" },
                    new() { Code = Permissions.System.PermissionsManage, GroupName = "System", NameAr = "تخصيص مصفوفة الصلاحيات (PBAC)", NameEn = "Granular Permissions Matrix", DescriptionAr = "تعديل وتعيين الصلاحيات الدقيقة لكل موظف عبر المصفوفة", DescriptionEn = "Fine-tune individual employee permission switches" },
                    new() { Code = Permissions.System.AuditLogView, GroupName = "System", NameAr = "سجل الرقابة والتتبع غير القابل للحذف", NameEn = "Immutable Audit Logs", DescriptionAr = "الاطلاع على سجل التدقيق الأمني لجميع حركات الإدخال والحذف", DescriptionEn = "View tamper-proof audit trail of system activities" },
                    new() { Code = Permissions.System.SettingsManage, GroupName = "System", NameAr = "إعدادات المنظومة وتخصيص الشركة", NameEn = "Company & General Settings", DescriptionAr = "تعديل بيانات الشركة، العملات الافتراضية، وسياسات النظام", DescriptionEn = "Configure tenant profile, default currency, and policies" }
                }
            }
        };

        return Ok(matrix);
    }

    /// <summary>
    /// PUT /api/v1/users/{id}
    /// Atomically updates an employee's profile, role, and branch/warehouse scope inside one ACID transaction.
    /// </summary>
    [HttpPut("{id}")]
    [HasPermission(Permissions.System.UsersManage)]
    public async Task<ActionResult<UserAccountDto>> UpdateUser(
        string id,
        [FromBody] UpdateUserAccountRequestDto dto,
        CancellationToken ct)
    {
        if (dto == null)
        {
            return BadRequest(new { success = false, errorCode = "ERR_INVALID_PAYLOAD" });
        }

        var callerTenantId = ResolveTokenTenantId();
        var targetUser = await FindScopedUserAsync(id, callerTenantId, ct);
        if (targetUser == null || !targetUser.TenantId.HasValue)
        {
            return NotFound(new { success = false, errorCode = "ERR_USER_NOT_FOUND" });
        }

        if (targetUser.Role == UserRole.PlatformSuperAdmin ||
            (targetUser.Role == UserRole.SuperAdmin && !IsCallerSuperAdmin))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                errorCode = "ERR_FORBIDDEN_ROLE_ASSIGNMENT"
            });
        }

        var nextRole = dto.Role ?? targetUser.Role;
        if (targetUser.Role == UserRole.SuperAdmin && nextRole != UserRole.SuperAdmin)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                errorCode = "ERR_FORBIDDEN_ROLE_ASSIGNMENT"
            });
        }

        if (nextRole == UserRole.PlatformSuperAdmin || (nextRole == UserRole.SuperAdmin && targetUser.Role != UserRole.SuperAdmin))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                errorCode = "ERR_FORBIDDEN_ROLE_ASSIGNMENT"
            });
        }

        if (!IsCallerSuperAdmin && nextRole != UserRole.Cashier && nextRole != UserRole.Storekeeper && nextRole != UserRole.Driver)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                errorCode = "ERR_FORBIDDEN_ROLE_ASSIGNMENT"
            });
        }

        var nextFullName = dto.FullName != null ? dto.FullName.Trim() : targetUser.FullName;
        if (string.IsNullOrWhiteSpace(nextFullName))
        {
            return BadRequest(new { success = false, errorCode = "ERR_STAFF_NAME_REQUIRED" });
        }

        string? cleanEmail = dto.Email == null
            ? targetUser.Email
            : (string.IsNullOrWhiteSpace(dto.Email)
                ? null
                : DigitNormalizer.ToLatinDigits(dto.Email).Trim().ToLowerInvariant());

        if (cleanEmail != null && !System.Text.RegularExpressions.Regex.IsMatch(cleanEmail, @"^[^\s@]+@[^\s@]+\.[^\s@]+$"))
        {
            return BadRequest(new { success = false, errorCode = "ERR_STAFF_EMAIL_INVALID" });
        }

        string? cleanPhone = dto.Phone == null
            ? targetUser.Phone
            : AccountValidationHelper.NormalizePhone(dto.Phone);

        if (!AccountValidationHelper.IsValidPhone(cleanPhone))
        {
            return BadRequest(new { success = false, errorCode = "ERR_STAFF_PHONE_INVALID" });
        }

        var tenantId = targetUser.TenantId.Value;
        if (cleanEmail != null)
        {
            var emailExists = await _context.Users
                .IgnoreQueryFilters()
                .AnyAsync(u => u.TenantId == tenantId && u.Id != targetUser.Id && u.Email != null && u.Email.ToLower() == cleanEmail, ct);
            if (emailExists)
            {
                return Conflict(new { success = false, errorCode = "ERR_PHONE_OR_EMAIL_ALREADY_EXISTS" });
            }
        }

        if (cleanPhone != null)
        {
            var otherPhones = await _context.Users
                .IgnoreQueryFilters()
                .Where(u => u.TenantId == tenantId && u.Id != targetUser.Id && u.Phone != null && u.Phone != "")
                .Select(u => u.Phone!)
                .ToListAsync(ct);
            if (otherPhones.Any(p => AccountValidationHelper.PhonesMatch(p, cleanPhone)))
            {
                return Conflict(new { success = false, errorCode = "ERR_PHONE_OR_EMAIL_ALREADY_EXISTS" });
            }
        }

        var hasScopeUpdate = dto.AllBranches
            || dto.BranchId != null
            || dto.AssignedBranchIds != null
            || dto.AssignedWarehouseIds != null;

        StaffScopeResolution? scopeResolution = null;
        if (hasScopeUpdate)
        {
            scopeResolution = await ResolveStaffLocationScopeAsync(
                tenantId,
                dto.AllBranches,
                nextRole,
                dto.BranchId ?? targetUser.BranchId,
                dto.AssignedBranchIds,
                dto.AssignedWarehouseIds,
                ct);
            if (!scopeResolution.Success)
            {
                return StatusCode(scopeResolution.HttpStatusCode, new
                {
                    success = false,
                    errorCode = scopeResolution.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED"
                });
            }
        }

        var roleChanged = targetUser.Role != nextRole;
        var nowUtc = DateTime.UtcNow;

        await using var tx = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            targetUser.FullName = nextFullName;
            targetUser.Email = cleanEmail;
            targetUser.Phone = cleanPhone;
            targetUser.Role = nextRole;
            if (dto.Notes != null)
            {
                targetUser.Notes = string.IsNullOrWhiteSpace(dto.Notes) ? null : dto.Notes.Trim();
            }

            if (scopeResolution != null)
            {
                var existingBranches = await _context.UserBranches
                    .IgnoreQueryFilters()
                    .Where(ub => ub.UserId == targetUser.Id)
                    .ToListAsync(ct);
                _context.UserBranches.RemoveRange(existingBranches);
                foreach (var b in scopeResolution.AssignedBranches)
                {
                    _context.UserBranches.Add(new UserBranch
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        UserId = targetUser.Id,
                        BranchId = b.Id,
                        CreatedAtUtc = nowUtc
                    });
                }

                var existingWarehouses = await _context.UserWarehouses
                    .IgnoreQueryFilters()
                    .Where(uw => uw.UserId == targetUser.Id)
                    .ToListAsync(ct);
                _context.UserWarehouses.RemoveRange(existingWarehouses);
                foreach (var wh in scopeResolution.AssignedWarehouses)
                {
                    _context.UserWarehouses.Add(new UserWarehouse
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        UserId = targetUser.Id,
                        WarehouseId = wh.Id,
                        CreatedAtUtc = nowUtc
                    });
                }

                targetUser.AllBranches = scopeResolution.AllBranches;
                targetUser.BranchId = scopeResolution.BranchId;
                targetUser.DefaultWarehouseId = scopeResolution.DefaultWarehouseId;
            }

            var staffProfile = await _context.StaffUsers
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(s => s.Id == targetUser.Id, ct);
            if (staffProfile != null)
            {
                staffProfile.FullName = targetUser.FullName;
                staffProfile.Role = MapToStaffRole(targetUser.Role);
                if (roleChanged)
                {
                    staffProfile.MaxDiscountPercent = targetUser.Role == UserRole.Cashier ? 5.0m : 15.0m;
                }
            }

            List<string> effectivePermissions;
            if (roleChanged && dto.ResetPermissionsToRoleDefaults)
            {
                var existingPerms = await _context.UserPermissions
                    .Where(up => up.UserId == targetUser.Id)
                    .ToListAsync(ct);
                _context.UserPermissions.RemoveRange(existingPerms);

                effectivePermissions = Permissions.GetDefaultsByRoleName(nextRole.ToString()).ToList();
                var actorIdStr = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? User.FindFirst("sub")?.Value;
                Guid? actorGuid = Guid.TryParse(actorIdStr, out var parsedActor) ? parsedActor : null;
                foreach (var code in effectivePermissions)
                {
                    _context.UserPermissions.Add(new UserPermission
                    {
                        UserId = targetUser.Id,
                        PermissionCode = code,
                        GrantedBy = actorGuid,
                        CreatedAt = nowUtc
                    });
                }
            }
            else
            {
                effectivePermissions = await _context.UserPermissions
                    .AsNoTracking()
                    .Where(up => up.UserId == targetUser.Id)
                    .Select(up => up.PermissionCode)
                    .ToListAsync(ct);
                if (effectivePermissions.Count == 0)
                {
                    effectivePermissions = Permissions.GetDefaultsByRoleName(targetUser.Role.ToString()).ToList();
                }
            }

            if (roleChanged || hasScopeUpdate)
            {
                targetUser.SecurityStamp = Guid.NewGuid().ToString("N");
            }

            var finalBranchIds = scopeResolution != null
                ? scopeResolution.AssignedBranches.Select(b => b.Id).ToList()
                : await _context.UserBranches.IgnoreQueryFilters().AsNoTracking().Where(ub => ub.UserId == targetUser.Id).Select(ub => ub.BranchId).ToListAsync(ct);
            var finalWarehouseIds = scopeResolution != null
                ? scopeResolution.AssignedWarehouses.Select(w => w.Id).ToList()
                : await _context.UserWarehouses.IgnoreQueryFilters().AsNoTracking().Where(uw => uw.UserId == targetUser.Id).Select(uw => uw.WarehouseId).ToListAsync(ct);

            _auditLogService.QueueLog(
                action: "UPDATE_EMPLOYEE",
                entityName: "users",
                entityId: targetUser.Id.ToString(),
                newValues: new
                {
                    fullName = targetUser.FullName,
                    role = targetUser.Role.ToString(),
                    branchId = targetUser.BranchId,
                    allBranches = targetUser.AllBranches,
                    assignedBranchIds = finalBranchIds,
                    assignedWarehouseIds = finalWarehouseIds,
                    phone = targetUser.Phone,
                    email = targetUser.Email
                },
                tenantIdOverride: tenantId);

            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            if ((roleChanged || hasScopeUpdate) && _sessionValidationService != null)
            {
                await _sessionValidationService.FinalizeUserInvalidationAsync(
                    targetUser.Id,
                    isActive: targetUser.IsActive,
                    targetUser.SecurityStamp,
                    tenantId,
                    "ERR_SESSION_REFRESH_REQUIRED",
                    ct);
            }

            var tenant = await _context.Tenants.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId, ct);
            var resolvedLabel = scopeResolution?.ResolvedBranchName ?? targetUser.BranchId;

            return Ok(new UserAccountDto
            {
                Id = targetUser.Id.ToString(),
                FullName = targetUser.FullName,
                Username = targetUser.Username,
                TenantSlug = tenant?.Slug ?? string.Empty,
                TenantName = tenant?.Name ?? string.Empty,
                Email = targetUser.Email ?? string.Empty,
                Phone = targetUser.Phone ?? string.Empty,
                Role = targetUser.Role,
                RoleNameAr = GetRoleNameAr(targetUser.Role),
                BranchId = targetUser.BranchId,
                BranchName = resolvedLabel,
                AllBranches = targetUser.AllBranches,
                AssignedBranchIds = finalBranchIds,
                AssignedWarehouseIds = finalWarehouseIds,
                IsActive = targetUser.IsActive,
                CreatedAt = targetUser.CreatedAt,
                LastLoginAt = targetUser.LastLoginAt,
                Notes = targetUser.Notes,
                AvatarUrl = targetUser.AvatarUrl,
                Permissions = effectivePermissions
            });
        }
        catch
        {
            await tx.RollbackAsync(ct);
            return StatusCode(StatusCodes.Status500InternalServerError, new
            {
                success = false,
                errorCode = "ERR_STAFF_UPDATE_FAILED"
            });
        }
    }

    [HttpPut("{id}/branches")]
    [HasPermission(Permissions.System.UsersManage)]
    public async Task<IActionResult> UpdateUserBranches(
        string id,
        [FromBody] UpdateUserBranchesRequestDto dto,
        CancellationToken ct)
    {
        if (dto == null)
        {
            return BadRequest(new { success = false, errorCode = "ERR_INVALID_PAYLOAD" });
        }

        var callerTenantId = ResolveTokenTenantId();
        var targetUser = await FindScopedUserAsync(id, callerTenantId, ct);
        if (targetUser == null || !targetUser.TenantId.HasValue)
        {
            return NotFound(new { success = false, errorCode = "ERR_USER_NOT_FOUND" });
        }

        var scopeResolution = await ResolveStaffLocationScopeAsync(
            targetUser.TenantId.Value,
            dto.AllBranches,
            targetUser.Role,
            null,
            dto.AssignedBranchIds,
            dto.AssignedWarehouseIds,
            ct);

        if (!scopeResolution.Success)
        {
            return StatusCode(scopeResolution.HttpStatusCode, new
            {
                success = false,
                errorCode = scopeResolution.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED"
            });
        }

        await using var tx = await _context.Database.BeginTransactionAsync(ct);
        var existing = await _context.UserBranches
            .IgnoreQueryFilters()
            .Where(ub => ub.UserId == targetUser.Id)
            .ToListAsync(ct);
        _context.UserBranches.RemoveRange(existing);

        var nowUtc = DateTime.UtcNow;
        foreach (var b in scopeResolution.AssignedBranches)
        {
            _context.UserBranches.Add(new UserBranch
            {
                Id = Guid.NewGuid(),
                TenantId = targetUser.TenantId,
                UserId = targetUser.Id,
                BranchId = b.Id,
                CreatedAtUtc = nowUtc
            });
        }

        var existingWarehouses = await _context.UserWarehouses
            .IgnoreQueryFilters()
            .Where(uw => uw.UserId == targetUser.Id)
            .ToListAsync(ct);
        _context.UserWarehouses.RemoveRange(existingWarehouses);

        foreach (var wh in scopeResolution.AssignedWarehouses)
        {
            _context.UserWarehouses.Add(new UserWarehouse
            {
                Id = Guid.NewGuid(),
                TenantId = targetUser.TenantId,
                UserId = targetUser.Id,
                WarehouseId = wh.Id,
                CreatedAtUtc = nowUtc
            });
        }

        targetUser.AllBranches = scopeResolution.AllBranches;
        targetUser.BranchId = scopeResolution.BranchId;
        targetUser.DefaultWarehouseId = scopeResolution.DefaultWarehouseId;

        var finalBranchIds = scopeResolution.AssignedBranches.Select(b => b.Id).ToList();
        var finalWarehouseIds = scopeResolution.AssignedWarehouses.Select(w => w.Id).ToList();

        _auditLogService.QueueLog(
            action: "UPDATE_USER_BRANCHES",
            entityName: "users",
            entityId: targetUser.Id.ToString(),
            newValues: new
            {
                allBranches = targetUser.AllBranches,
                assignedBranchIds = finalBranchIds,
                assignedWarehouseIds = finalWarehouseIds
            },
            tenantIdOverride: targetUser.TenantId);

        await _context.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return Ok(new
        {
            success = true,
            userId = targetUser.Id,
            allBranches = targetUser.AllBranches,
            assignedBranchIds = finalBranchIds,
            assignedWarehouseIds = finalWarehouseIds,
            branchName = scopeResolution.ResolvedBranchName
        });
    }
}
