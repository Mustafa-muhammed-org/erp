using System.Security.Claims;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace ERP.Warehouse.Api.Services;

public sealed record BranchAccessResolution(
    bool Success,
    int HttpStatusCode,
    string? ErrorCode,
    string? Domain,
    Guid TenantId,
    Guid UserId,
    bool AllBranchesAllowed,
    bool IsAllBranchesMode,
    Guid? EffectiveBranchId,
    IReadOnlyList<Guid> AllowedBranchIds,
    Dictionary<string, object>? Metadata = null);

public sealed record BranchWarehouseScope(
    Guid? InternalWarehouseId,
    bool AllowLinkedWarehouseSales,
    HashSet<Guid> LinkedWarehouseIds,
    HashSet<Guid> AccessibleWarehouseIds);

public sealed record BranchDto(
    Guid Id,
    string Code,
    string Name,
    string? City,
    string? Address,
    string? Phone,
    Guid? DefaultWarehouseId,
    string? DefaultWarehouseName,
    Guid? DefaultCashBoxId,
    string? DefaultCashBoxName,
    bool IsMainBranch,
    bool AllowLinkedWarehouseSales,
    bool IsActive,
    DateTime CreatedAtUtc,
    int AssignedUsersCount,
    Guid? InternalWarehouseId = null,
    string? InternalWarehouseName = null,
    IReadOnlyList<Guid>? LinkedWarehouseIds = null,
    Guid? CardAccountId = null,
    Guid? BankTransferAccountId = null,
    Guid? ZainCashAccountId = null,
    Guid? QiCardAccountId = null);

/// <summary>
/// The treasury account that receives each non-cash payment method in a branch.
/// Null means not configured: sales with that method are rejected in this branch.
/// Cash uses the branch's DefaultCashBoxId.
/// </summary>
public sealed record SetBranchPaymentAccountsRequestDto(
    Guid? CardAccountId = null,
    Guid? BankTransferAccountId = null,
    Guid? ZainCashAccountId = null,
    Guid? QiCardAccountId = null);

public sealed record BranchPaymentAccountsDto(
    Guid BranchId,
    Guid? CashAccountId,
    Guid? CardAccountId,
    Guid? BankTransferAccountId,
    Guid? ZainCashAccountId,
    Guid? QiCardAccountId);

public sealed record BranchPlanQuotaDto(
    int CurrentCount,
    int? MaxAllowed,
    bool CanCreateMore,
    string CurrentPlan,
    string RequiredPlan);

public sealed record BranchListResponseDto(
    IReadOnlyList<BranchDto> Branches,
    BranchPlanQuotaDto Quota);

public sealed record MyBranchesResponseDto(
    bool AllBranches,
    Guid? DefaultBranchId,
    IReadOnlyList<UserBranchSummaryDto> Branches);

public sealed record UpsertBranchRequestDto(
    string Name,
    string? City = null,
    string? Address = null,
    string? Phone = null,
    Guid? DefaultWarehouseId = null,
    Guid? DefaultCashBoxId = null,
    bool CreateDefaultWarehouse = false,
    bool CreateDefaultCashBox = false,
    bool AllowLinkedWarehouseSales = false,
    List<Guid>? LinkedWarehouseIds = null);

public sealed record ToggleBranchStatusRequestDto(bool? IsActive = null);

public sealed record SetBranchUsersRequestDto(List<Guid> UserIds);

public sealed record SetBranchWarehousesRequestDto(List<Guid> WarehouseIds);

public sealed record BranchServiceResult<T>(
    bool Success,
    int HttpStatusCode,
    string? ErrorCode = null,
    string? Domain = null,
    T? Data = default,
    Dictionary<string, object>? Metadata = null);

public interface IBranchContextService
{
    Guid? ReadRequestedBranchHeader();

    Task<BranchAccessResolution> ResolveBranchContextAsync(
        Guid? requestedBranchId = null,
        bool requireSingleBranch = false,
        CancellationToken ct = default,
        bool allowAllBranchesMode = false);

    Task<BranchWarehouseScope> ResolveAccessibleWarehousesAsync(
        Guid tenantId,
        Guid? branchId,
        CancellationToken ct = default);

    Task<BranchWarehouseScope> ResolveAccessibleWarehousesAsync(
        Guid tenantId,
        Guid? branchId,
        bool applyUserWarehouseRestriction,
        CancellationToken ct = default);

    Task<BranchWarehouseScope> ResolveAccessibleWarehousesAsync(
        Guid tenantId,
        Guid? branchId,
        bool applyUserWarehouseRestriction,
        bool includeUnlinkedRealWarehouses,
        CancellationToken ct = default);

    Task<IReadOnlySet<Guid>?> GetExplicitUserWarehouseRestrictionAsync(
        Guid tenantId,
        CancellationToken ct = default);
}

public interface IBranchService
{
    Task<BranchServiceResult<BranchListResponseDto>> GetBranchesAsync(
        bool includeInactive = true,
        CancellationToken ct = default);

    Task<BranchServiceResult<MyBranchesResponseDto>> GetMyBranchesAsync(CancellationToken ct = default);

    Task<BranchServiceResult<BranchDto>> CreateBranchAsync(
        UpsertBranchRequestDto request,
        CancellationToken ct = default);

    Task<BranchServiceResult<BranchDto>> UpdateBranchAsync(
        Guid branchId,
        UpsertBranchRequestDto request,
        CancellationToken ct = default);

    Task<BranchServiceResult<BranchDto>> ToggleBranchStatusAsync(
        Guid branchId,
        bool? targetIsActive,
        CancellationToken ct = default);

    Task<BranchServiceResult<List<Guid>>> GetBranchUserIdsAsync(
        Guid branchId,
        CancellationToken ct = default);

    Task<BranchServiceResult<List<Guid>>> SetBranchUsersAsync(
        Guid branchId,
        List<Guid> userIds,
        CancellationToken ct = default);

    Task<BranchServiceResult<List<Guid>>> SetBranchWarehousesAsync(
        Guid branchId,
        List<Guid> warehouseIds,
        CancellationToken ct = default);

    Task<BranchServiceResult<BranchPaymentAccountsDto>> SetBranchPaymentAccountsAsync(
        Guid branchId,
        SetBranchPaymentAccountsRequestDto request,
        CancellationToken ct = default);
}

public sealed class BranchContextService : IBranchContextService
{
    public const string BranchHeaderName = "X-Branch-Id";

    private readonly AppDbContext _context;
    private readonly IHttpContextAccessor _httpContextAccessor;

    public BranchContextService(AppDbContext context, IHttpContextAccessor httpContextAccessor)
    {
        _context = context;
        _httpContextAccessor = httpContextAccessor;
    }

    public Guid? ReadRequestedBranchHeader()
    {
        var raw = _httpContextAccessor.HttpContext?.Request.Headers[BranchHeaderName].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(raw) || string.Equals(raw.Trim(), "ALL", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return Guid.TryParse(raw.Trim(), out var parsed) && parsed != Guid.Empty ? parsed : (Guid?)null;
    }

    public async Task<BranchAccessResolution> ResolveBranchContextAsync(
        Guid? requestedBranchId = null,
        bool requireSingleBranch = false,
        CancellationToken ct = default,
        bool allowAllBranchesMode = false)
    {
        var user = _httpContextAccessor.HttpContext?.User;
        if (user?.Identity?.IsAuthenticated != true)
        {
            return Deny(StatusCodes.Status401Unauthorized, "ERR_UNAUTHORIZED", "SECURITY");
        }

        var rawTenant = user.FindFirst("tenant_id")?.Value ?? user.FindFirst("TenantId")?.Value;
        var rawUser = user.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? user.FindFirst("sub")?.Value;
        if (!Guid.TryParse(rawTenant, out var tenantId) || tenantId == Guid.Empty)
        {
            return Deny(StatusCodes.Status403Forbidden, "ERR_INVALID_TENANT_CONTEXT", "AUTH");
        }

        Guid.TryParse(rawUser, out var userId);

        var headerRaw = _httpContextAccessor.HttpContext?.Request.Headers[BranchHeaderName].FirstOrDefault()?.Trim();
        var explicitlyRequestedAll = !requestedBranchId.HasValue &&
            string.Equals(headerRaw, "ALL", StringComparison.OrdinalIgnoreCase);

        Guid? targetBranchId = requestedBranchId.HasValue && requestedBranchId.Value != Guid.Empty
            ? requestedBranchId.Value
            : (Guid.TryParse(headerRaw, out var headerGuid) && headerGuid != Guid.Empty ? headerGuid : (Guid?)null);

        var dbUser = userId != Guid.Empty
            ? await _context.Users
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(u => u.Id == userId && u.TenantId == tenantId)
                .Select(u => new { u.Id, u.Role, u.AllBranches, u.BranchId })
                .FirstOrDefaultAsync(ct)
            : null;

        var isSuperAdminRole = user.IsInRole("SuperAdmin") || user.IsInRole("PlatformSuperAdmin")
            || (dbUser != null && (dbUser.Role == UserRole.SuperAdmin || dbUser.Role == UserRole.PlatformSuperAdmin));

        var allBranchesAllowed = isSuperAdminRole
            || (dbUser?.AllBranches == true)
            || string.Equals(user.FindFirst("all_branches")?.Value, "true", StringComparison.OrdinalIgnoreCase);

        // Strict RBAC: Non-owners can NEVER request or operate in AllBranches (BranchId == null)
        if (!allBranchesAllowed && explicitlyRequestedAll)
        {
            return Deny(StatusCodes.Status403Forbidden, "ERR_BRANCH_ACCESS_DENIED", "BRANCH");
        }

        // Even Owners cannot operate in AllBranches mode on transactional endpoints (POS, Shifts, CashBoxes, Vouchers, Purchases)
        if ((requireSingleBranch || !allowAllBranchesMode) && explicitlyRequestedAll)
        {
            return Deny(StatusCodes.Status400BadRequest, "ERR_BRANCH_REQUIRED", "BRANCH");
        }

        var activeTenantBranches = await _context.Branches
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(b => b.TenantId == tenantId && b.IsActive)
            .OrderByDescending(b => b.IsMainBranch)
            .ThenBy(b => b.CreatedAtUtc)
            .Select(b => new { b.Id, b.Code, b.IsMainBranch })
            .ToListAsync(ct);

        List<Guid> assignedBranchIds;
        var explicitWarehouseIds = new List<Guid>();
        if (allBranchesAllowed)
        {
            assignedBranchIds = activeTenantBranches.Select(b => b.Id).ToList();
        }
        else if (userId != Guid.Empty)
        {
            assignedBranchIds = await _context.UserBranches
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(ub => ub.TenantId == tenantId && ub.UserId == userId)
                .Select(ub => ub.BranchId)
                .ToListAsync(ct);

            var activeSet = activeTenantBranches.Select(b => b.Id).ToHashSet();
            assignedBranchIds = assignedBranchIds.Where(id => activeSet.Contains(id)).Distinct().ToList();

            explicitWarehouseIds = await _context.UserWarehouses
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Join(
                    _context.Warehouses.IgnoreQueryFilters().AsNoTracking().Where(w => w.TenantId == tenantId && w.IsActive),
                    uw => uw.WarehouseId,
                    w => w.Id,
                    (uw, w) => new { uw.TenantId, uw.UserId, uw.WarehouseId, w.OwnerBranchId, w.BranchId })
                .Where(x => x.TenantId == tenantId && x.UserId == userId)
                .Select(x => x.WarehouseId)
                .Distinct()
                .ToListAsync(ct);

            if (assignedBranchIds.Count == 0 && explicitWarehouseIds.Count > 0)
            {
                var linkedWhBranchIds = await _context.BranchWarehouseLinks
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(l => l.TenantId == tenantId && explicitWarehouseIds.Contains(l.WarehouseId))
                    .Select(l => l.BranchId)
                    .ToListAsync(ct);

                var ownerWhBranchIds = await _context.Warehouses
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(w => w.TenantId == tenantId && explicitWarehouseIds.Contains(w.Id))
                    .Select(w => w.OwnerBranchId ?? w.BranchId)
                    .ToListAsync(ct);

                foreach (var candidateId in linkedWhBranchIds.Concat(ownerWhBranchIds.Where(id => id.HasValue).Select(id => id!.Value)))
                {
                    if (activeSet.Contains(candidateId) && !assignedBranchIds.Contains(candidateId))
                    {
                        assignedBranchIds.Add(candidateId);
                    }
                }

                if (assignedBranchIds.Count == 0 && activeTenantBranches.Count > 0)
                {
                    assignedBranchIds.Add(activeTenantBranches[0].Id);
                }
            }
        }
        else
        {
            assignedBranchIds = new List<Guid>();
        }

        Dictionary<string, object>? extraMetadata = explicitWarehouseIds.Count > 0
            ? new Dictionary<string, object> { ["assignedWarehouseIds"] = explicitWarehouseIds }
            : null;

        if (targetBranchId.HasValue)
        {
            var matchedBranch = await _context.Branches
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(b => b.Id == targetBranchId.Value)
                .Select(b => new { b.Id, b.TenantId, b.IsActive })
                .FirstOrDefaultAsync(ct);

            if (matchedBranch == null || matchedBranch.TenantId != tenantId)
            {
                return Deny(StatusCodes.Status404NotFound, "ERR_BRANCH_NOT_FOUND", "BRANCH");
            }

            if (!matchedBranch.IsActive)
            {
                return Deny(StatusCodes.Status403Forbidden, "ERR_BRANCH_INACTIVE", "BRANCH");
            }

            if (!allBranchesAllowed && !assignedBranchIds.Contains(matchedBranch.Id))
            {
                return Deny(StatusCodes.Status403Forbidden, "ERR_BRANCH_ACCESS_DENIED", "BRANCH");
            }

            return new BranchAccessResolution(
                Success: true,
                HttpStatusCode: StatusCodes.Status200OK,
                ErrorCode: null,
                Domain: null,
                TenantId: tenantId,
                UserId: userId,
                AllBranchesAllowed: allBranchesAllowed,
                IsAllBranchesMode: false,
                EffectiveBranchId: matchedBranch.Id,
                AllowedBranchIds: new[] { matchedBranch.Id },
                Metadata: extraMetadata);
        }

        // Resolve primary assigned branch when header is omitted
        Guid? ResolvePrimaryAssignedBranchId()
        {
            if (assignedBranchIds.Count == 0) return null;
            if (dbUser != null && !string.IsNullOrWhiteSpace(dbUser.BranchId))
            {
                var legacyMatch = activeTenantBranches.FirstOrDefault(b =>
                    assignedBranchIds.Contains(b.Id) &&
                    (string.Equals(b.Id.ToString(), dbUser.BranchId, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(b.Code, dbUser.BranchId, StringComparison.OrdinalIgnoreCase)));
                if (legacyMatch != null) return legacyMatch.Id;
            }
            return assignedBranchIds[0];
        }

        // Non-owners ALWAYS resolve to a concrete single branch (never BranchId == null)
        if (!allBranchesAllowed)
        {
            var chosenId = ResolvePrimaryAssignedBranchId();
            if (!chosenId.HasValue)
            {
                return Deny(StatusCodes.Status403Forbidden, "ERR_BRANCH_ACCESS_DENIED", "BRANCH");
            }

            if (requireSingleBranch && assignedBranchIds.Count > 1 && string.IsNullOrWhiteSpace(headerRaw))
            {
                return Deny(StatusCodes.Status400BadRequest, "ERR_BRANCH_REQUIRED", "BRANCH");
            }

            return new BranchAccessResolution(
                Success: true,
                HttpStatusCode: StatusCodes.Status200OK,
                ErrorCode: null,
                Domain: null,
                TenantId: tenantId,
                UserId: userId,
                AllBranchesAllowed: false,
                IsAllBranchesMode: false,
                EffectiveBranchId: chosenId.Value,
                AllowedBranchIds: new[] { chosenId.Value },
                Metadata: extraMetadata);
        }

        if (requireSingleBranch || !allowAllBranchesMode)
        {
            if (assignedBranchIds.Count == 1)
            {
                var onlyId = assignedBranchIds[0];
                return new BranchAccessResolution(
                    Success: true,
                    HttpStatusCode: StatusCodes.Status200OK,
                    ErrorCode: null,
                    Domain: null,
                    TenantId: tenantId,
                    UserId: userId,
                    AllBranchesAllowed: true,
                    IsAllBranchesMode: false,
                    EffectiveBranchId: onlyId,
                    AllowedBranchIds: new[] { onlyId });
            }

            return Deny(StatusCodes.Status400BadRequest, "ERR_BRANCH_REQUIRED", "BRANCH");
        }

        return new BranchAccessResolution(
            Success: true,
            HttpStatusCode: StatusCodes.Status200OK,
            ErrorCode: null,
            Domain: null,
            TenantId: tenantId,
            UserId: userId,
            AllBranchesAllowed: true,
            IsAllBranchesMode: true,
            EffectiveBranchId: null,
            AllowedBranchIds: assignedBranchIds);
    }

    public async Task<IReadOnlySet<Guid>?> GetExplicitUserWarehouseRestrictionAsync(
        Guid tenantId,
        CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty) return null;

        var user = _httpContextAccessor.HttpContext?.User;
        if (user?.Identity?.IsAuthenticated != true) return null;

        var rawUser = user.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? user.FindFirst("sub")?.Value;
        if (!Guid.TryParse(rawUser, out var userId) || userId == Guid.Empty) return null;

        if (user.IsInRole("SuperAdmin") || user.IsInRole("PlatformSuperAdmin"))
        {
            return null;
        }

        var dbUser = await _context.Users
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(u => u.Id == userId && u.TenantId == tenantId)
            .Select(u => new { u.Role, u.AllBranches })
            .FirstOrDefaultAsync(ct);

        if (dbUser == null ||
            dbUser.AllBranches ||
            dbUser.Role == UserRole.SuperAdmin ||
            dbUser.Role == UserRole.PlatformSuperAdmin)
        {
            return null;
        }

        var whIds = await _context.UserWarehouses
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Join(
                _context.Warehouses.IgnoreQueryFilters().AsNoTracking().Where(w => w.TenantId == tenantId && w.IsActive),
                uw => uw.WarehouseId,
                w => w.Id,
                (uw, w) => new { uw.TenantId, uw.UserId, uw.WarehouseId })
            .Where(x => x.TenantId == tenantId && x.UserId == userId)
            .Select(x => x.WarehouseId)
            .Distinct()
            .ToListAsync(ct);

        return whIds.Count > 0 ? whIds.ToHashSet() : null;
    }

    public Task<BranchWarehouseScope> ResolveAccessibleWarehousesAsync(
        Guid tenantId,
        Guid? branchId,
        CancellationToken ct = default)
        => ResolveAccessibleWarehousesAsync(tenantId, branchId, applyUserWarehouseRestriction: true, ct);

    public Task<BranchWarehouseScope> ResolveAccessibleWarehousesAsync(
        Guid tenantId,
        Guid? branchId,
        bool applyUserWarehouseRestriction,
        CancellationToken ct = default)
        => ResolveAccessibleWarehousesAsync(tenantId, branchId, applyUserWarehouseRestriction, includeUnlinkedRealWarehouses: true, ct);

    public async Task<BranchWarehouseScope> ResolveAccessibleWarehousesAsync(
        Guid tenantId,
        Guid? branchId,
        bool applyUserWarehouseRestriction,
        bool includeUnlinkedRealWarehouses,
        CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty)
        {
            return new BranchWarehouseScope(null, false, new HashSet<Guid>(), new HashSet<Guid>());
        }

        var explicitRestriction = applyUserWarehouseRestriction
            ? await GetExplicitUserWarehouseRestrictionAsync(tenantId, ct)
            : null;

        if (!branchId.HasValue || branchId.Value == Guid.Empty)
        {
            if (explicitRestriction != null)
            {
                var restrictedSet = explicitRestriction.ToHashSet();
                return new BranchWarehouseScope(null, false, restrictedSet, restrictedSet);
            }

            var allActiveIds = await _context.Warehouses
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(w => w.TenantId == tenantId && w.IsActive)
                .Select(w => w.Id)
                .ToListAsync(ct);
            var set = allActiveIds.ToHashSet();
            return new BranchWarehouseScope(null, true, new HashSet<Guid>(), set);
        }

        var bId = branchId.Value;
        var branchRow = await _context.Branches
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(b => b.TenantId == tenantId && b.Id == bId)
            .Select(b => new { b.AllowLinkedWarehouseSales, b.DefaultWarehouseId })
            .FirstOrDefaultAsync(ct);

        var internalId = await _context.Warehouses
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(w => w.TenantId == tenantId && w.IsActive && (w.IsStoreInternal || w.LocationType == WarehouseLocationType.StoreInternal) && w.OwnerBranchId == bId)
            .Select(w => (Guid?)w.Id)
            .FirstOrDefaultAsync(ct);

        var linkedIds = await (
            from link in _context.BranchWarehouseLinks.IgnoreQueryFilters().AsNoTracking()
            join w in _context.Warehouses.IgnoreQueryFilters().AsNoTracking() on link.WarehouseId equals w.Id
            where link.TenantId == tenantId
                  && link.BranchId == bId
                  && w.TenantId == tenantId
                  && w.IsActive
                  && !w.IsStoreInternal
                  && w.LocationType != WarehouseLocationType.StoreInternal
            select w.Id)
            .Distinct()
            .ToListAsync(ct);

        var linkedSet = linkedIds.ToHashSet();
        var accessibleSet = new HashSet<Guid>(linkedSet);
        if (internalId.HasValue)
        {
            accessibleSet.Add(internalId.Value);
        }

        if (explicitRestriction == null && includeUnlinkedRealWarehouses)
        {
            var allActiveRealIds = await _context.Warehouses
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(w => w.TenantId == tenantId && w.IsActive && !w.IsStoreInternal && w.LocationType != WarehouseLocationType.StoreInternal)
                .Select(w => w.Id)
                .ToListAsync(ct);

            if (linkedIds.Count == 0)
            {
                // Branch has no explicit BranchWarehouseLink restriction: include all active tenant RealWarehouses
                foreach (var rwId in allActiveRealIds)
                {
                    accessibleSet.Add(rwId);
                }
            }
            else
            {
                // Always include standalone RealWarehouses that have zero explicit BranchWarehouseLinks anywhere
                var explicitlyLinkedAcrossTenant = await _context.BranchWarehouseLinks
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(l => l.TenantId == tenantId)
                    .Select(l => l.WarehouseId)
                    .Distinct()
                    .ToListAsync(ct);
                var linkedAnySet = explicitlyLinkedAcrossTenant.ToHashSet();
                foreach (var rwId in allActiveRealIds)
                {
                    if (!linkedAnySet.Contains(rwId))
                    {
                        accessibleSet.Add(rwId);
                    }
                }
            }
        }

        if (explicitRestriction != null)
        {
            var restrictedSet = explicitRestriction.ToHashSet();
            return new BranchWarehouseScope(
                InternalWarehouseId: internalId.HasValue && restrictedSet.Contains(internalId.Value) ? internalId : null,
                AllowLinkedWarehouseSales: branchRow?.AllowLinkedWarehouseSales ?? false,
                LinkedWarehouseIds: linkedSet.Where(restrictedSet.Contains).ToHashSet(),
                AccessibleWarehouseIds: restrictedSet);
        }

        return new BranchWarehouseScope(
            InternalWarehouseId: internalId,
            AllowLinkedWarehouseSales: branchRow?.AllowLinkedWarehouseSales ?? false,
            LinkedWarehouseIds: linkedSet,
            AccessibleWarehouseIds: accessibleSet);
    }

    private static BranchAccessResolution Deny(int statusCode, string errorCode, string domain) =>
        new(false, statusCode, errorCode, domain, Guid.Empty, Guid.Empty, false, false, null, Array.Empty<Guid>());
}

public sealed class BranchService : IBranchService
{
    private readonly AppDbContext _context;
    private readonly ITenantProvider _tenantProvider;
    private readonly IBranchContextService _branchContext;
    private readonly ITenantSequenceGenerator _sequenceGenerator;
    private readonly IPaymentAccountResolver _paymentAccountResolver;
    private readonly IAuditLogService? _auditLogService;
    private readonly IRealtimeEventPublisher? _realtimePublisher;
    private readonly ILogger<BranchService>? _logger;

    public BranchService(
        AppDbContext context,
        ITenantProvider tenantProvider,
        IBranchContextService branchContext,
        ITenantSequenceGenerator sequenceGenerator,
        IPaymentAccountResolver paymentAccountResolver,
        IAuditLogService? auditLogService = null,
        IRealtimeEventPublisher? realtimePublisher = null,
        ILogger<BranchService>? logger = null)
    {
        _context = context;
        _tenantProvider = tenantProvider;
        _branchContext = branchContext;
        _sequenceGenerator = sequenceGenerator;
        _paymentAccountResolver = paymentAccountResolver;
        _auditLogService = auditLogService;
        _realtimePublisher = realtimePublisher;
        _logger = logger;
    }

    public async Task<BranchServiceResult<BranchListResponseDto>> GetBranchesAsync(
        bool includeInactive = true,
        CancellationToken ct = default)
    {
        var tenantId = _tenantProvider.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return new BranchServiceResult<BranchListResponseDto>(false, StatusCodes.Status403Forbidden, "ERR_INVALID_TENANT_CONTEXT", "AUTH");
        }

        var access = await _branchContext.ResolveBranchContextAsync(null, requireSingleBranch: false, ct, allowAllBranchesMode: true);
        if (!access.Success)
        {
            return new BranchServiceResult<BranchListResponseDto>(false, access.HttpStatusCode, access.ErrorCode, access.Domain);
        }

        var query = _context.Branches
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(b => b.TenantId == tenantId.Value);

        if (!includeInactive)
        {
            query = query.Where(b => b.IsActive);
        }

        if (!access.AllBranchesAllowed)
        {
            var allowed = access.AllowedBranchIds;
            query = query.Where(b => allowed.Contains(b.Id));
        }

        var rows = await query
            .OrderByDescending(b => b.IsMainBranch)
            .ThenBy(b => b.Code)
            .ToListAsync(ct);

        var branchIds = rows.Select(b => b.Id).ToList();
        var warehouseRows = await _context.Warehouses
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(w => w.TenantId == tenantId.Value)
            .Select(w => new { w.Id, w.Name, w.IsStoreInternal, w.LocationType, w.OwnerBranchId, w.IsActive })
            .ToListAsync(ct);
        var warehousesById = warehouseRows.ToDictionary(w => w.Id, w => w.Name);
        var internalByBranchId = warehouseRows
            .Where(w => (w.IsStoreInternal || w.LocationType == WarehouseLocationType.StoreInternal) && w.OwnerBranchId.HasValue && w.IsActive)
            .GroupBy(w => w.OwnerBranchId!.Value)
            .ToDictionary(g => g.Key, g => g.First());

        var linkRows = branchIds.Count > 0
            ? await _context.BranchWarehouseLinks
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(l => l.TenantId == tenantId.Value && branchIds.Contains(l.BranchId))
                .Select(l => new { l.BranchId, l.WarehouseId })
                .ToListAsync(ct)
            : new();
        var linksByBranchId = linkRows
            .GroupBy(x => x.BranchId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<Guid>)g.Select(x => x.WarehouseId).Distinct().ToList());

        var cashBoxesById = await _context.CashBoxes
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(cb => cb.TenantId == tenantId.Value)
            .ToDictionaryAsync(cb => cb.Id, cb => cb.Name, ct);

        var userCounts = branchIds.Count > 0
            ? await _context.UserBranches
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(ub => ub.TenantId == tenantId.Value && branchIds.Contains(ub.BranchId))
                .GroupBy(ub => ub.BranchId)
                .Select(g => new { BranchId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.BranchId, x => x.Count, ct)
            : new Dictionary<Guid, int>();

        var tenant = await _context.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId.Value, ct);
        var effectivePlan = PlanEntitlementsRegistry.ResolveEffectivePlan(tenant);
        var quotas = PlanEntitlementsRegistry.GetQuotas(effectivePlan);
        var activeCount = await _context.Branches
            .IgnoreQueryFilters()
            .AsNoTracking()
            .CountAsync(b => b.TenantId == tenantId.Value && b.IsActive, ct);

        var dtos = rows.Select(b =>
        {
            internalByBranchId.TryGetValue(b.Id, out var internalWh);
            linksByBranchId.TryGetValue(b.Id, out var linkedIds);
            return new BranchDto(
                Id: b.Id,
                Code: b.Code,
                Name: b.Name,
                City: b.City,
                Address: b.Address,
                Phone: b.Phone,
                DefaultWarehouseId: b.DefaultWarehouseId,
                DefaultWarehouseName: b.DefaultWarehouseId.HasValue && warehousesById.TryGetValue(b.DefaultWarehouseId.Value, out var wn) ? wn : null,
                DefaultCashBoxId: b.DefaultCashBoxId,
                DefaultCashBoxName: b.DefaultCashBoxId.HasValue && cashBoxesById.TryGetValue(b.DefaultCashBoxId.Value, out var cn) ? cn : null,
                IsMainBranch: b.IsMainBranch,
                AllowLinkedWarehouseSales: b.AllowLinkedWarehouseSales,
                IsActive: b.IsActive,
                CreatedAtUtc: b.CreatedAtUtc,
                AssignedUsersCount: userCounts.TryGetValue(b.Id, out var c) ? c : 0,
                InternalWarehouseId: internalWh?.Id,
                InternalWarehouseName: internalWh?.Name,
                LinkedWarehouseIds: linkedIds ?? Array.Empty<Guid>(),
                CardAccountId: b.CardAccountId,
                BankTransferAccountId: b.BankTransferAccountId,
                ZainCashAccountId: b.ZainCashAccountId,
                QiCardAccountId: b.QiCardAccountId);
        }).ToList();

        var quotaDto = new BranchPlanQuotaDto(
            CurrentCount: activeCount,
            MaxAllowed: quotas.MaxBranches,
            CanCreateMore: !quotas.MaxBranches.HasValue || activeCount < quotas.MaxBranches.Value,
            CurrentPlan: PlanEntitlementsRegistry.ToCanonicalTierName(effectivePlan),
            RequiredPlan: nameof(SubscriptionPlan.Enterprise));

        return new BranchServiceResult<BranchListResponseDto>(
            true,
            StatusCodes.Status200OK,
            Data: new BranchListResponseDto(dtos, quotaDto));
    }

    public async Task<BranchServiceResult<MyBranchesResponseDto>> GetMyBranchesAsync(CancellationToken ct = default)
    {
        var access = await _branchContext.ResolveBranchContextAsync(null, requireSingleBranch: false, ct, allowAllBranchesMode: true);
        if (!access.Success)
        {
            return new BranchServiceResult<MyBranchesResponseDto>(false, access.HttpStatusCode, access.ErrorCode, access.Domain);
        }

        var query = _context.Branches
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(b => b.TenantId == access.TenantId && b.IsActive);

        if (!access.AllBranchesAllowed)
        {
            var allowed = access.AllowedBranchIds;
            query = query.Where(b => allowed.Contains(b.Id));
        }

        var branches = await query
            .OrderByDescending(b => b.IsMainBranch)
            .ThenBy(b => b.Code)
            .Select(b => new UserBranchSummaryDto(
                b.Id,
                b.Code,
                b.Name,
                b.IsMainBranch,
                b.IsActive,
                b.DefaultWarehouseId,
                b.DefaultCashBoxId,
                b.AllowLinkedWarehouseSales))
            .ToListAsync(ct);

        var defaultId = branches.FirstOrDefault(b => b.IsMainBranch)?.Id ?? branches.FirstOrDefault()?.Id;

        return new BranchServiceResult<MyBranchesResponseDto>(
            true,
            StatusCodes.Status200OK,
            Data: new MyBranchesResponseDto(access.AllBranchesAllowed, defaultId, branches));
    }

    public async Task<BranchServiceResult<BranchDto>> CreateBranchAsync(
        UpsertBranchRequestDto request,
        CancellationToken ct = default)
    {
        var tenantId = _tenantProvider.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return new BranchServiceResult<BranchDto>(false, StatusCodes.Status403Forbidden, "ERR_INVALID_TENANT_CONTEXT", "AUTH");
        }

        var cleanName = request?.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(cleanName))
        {
            return new BranchServiceResult<BranchDto>(false, StatusCodes.Status400BadRequest, "ERR_BRANCH_NAME_REQUIRED", "BRANCH");
        }

        await using var tx = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            // Lock tenant row to prevent concurrent branch creation exceeding MaxBranches quota
            var tenant = await _context.Tenants
                .FromSqlInterpolated($"SELECT * FROM tenants WHERE id = {tenantId.Value} FOR UPDATE")
                .FirstOrDefaultAsync(ct);

            if (tenant == null)
            {
                await tx.RollbackAsync(ct);
                return new BranchServiceResult<BranchDto>(false, StatusCodes.Status404NotFound, "ERR_TENANT_NOT_FOUND", "AUTH");
            }

            var effectivePlan = PlanEntitlementsRegistry.ResolveEffectivePlan(tenant);
            var quotas = PlanEntitlementsRegistry.GetQuotas(effectivePlan);
            var activeBranchesCount = await _context.Branches
                .IgnoreQueryFilters()
                .CountAsync(b => b.TenantId == tenantId.Value && b.IsActive, ct);

            if (quotas.MaxBranches.HasValue && activeBranchesCount >= quotas.MaxBranches.Value)
            {
                await tx.RollbackAsync(ct);
                return new BranchServiceResult<BranchDto>(
                    false,
                    StatusCodes.Status403Forbidden,
                    "ERR_PLAN_BRANCH_LIMIT_REACHED",
                    "SUBSCRIPTION",
                    Metadata: new Dictionary<string, object>
                    {
                        ["currentCount"] = activeBranchesCount,
                        ["maxAllowed"] = quotas.MaxBranches.Value,
                        ["requiredPlan"] = nameof(SubscriptionPlan.Enterprise)
                    });
            }

            Guid? defaultWarehouseId = null;
            string? defaultWarehouseName = null;
            if (request!.DefaultWarehouseId.HasValue && request.DefaultWarehouseId.Value != Guid.Empty)
            {
                var wh = await _context.Warehouses
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(w => w.Id == request.DefaultWarehouseId.Value && w.TenantId == tenantId.Value, ct);
                if (wh == null)
                {
                    await tx.RollbackAsync(ct);
                    return new BranchServiceResult<BranchDto>(false, StatusCodes.Status404NotFound, "ERR_WAREHOUSE_NOT_FOUND", "INVENTORY");
                }
                defaultWarehouseId = wh.Id;
                defaultWarehouseName = wh.Name;
            }

            Guid? defaultCashBoxId = null;
            string? defaultCashBoxName = null;
            if (request.DefaultCashBoxId.HasValue && request.DefaultCashBoxId.Value != Guid.Empty)
            {
                var cb = await _context.CashBoxes
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(c => c.Id == request.DefaultCashBoxId.Value && c.TenantId == tenantId.Value, ct);
                if (cb == null)
                {
                    await tx.RollbackAsync(ct);
                    return new BranchServiceResult<BranchDto>(false, StatusCodes.Status404NotFound, "ERR_TREASURY_ACCOUNT_NOT_FOUND", "TREASURY");
                }
                defaultCashBoxId = cb.Id;
                defaultCashBoxName = cb.Name;
            }

            var existingBranchCodes = (await _context.Branches
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(b => b.TenantId == tenantId.Value)
                .Select(b => b.Code)
                .ToListAsync(ct))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var code = await _sequenceGenerator.NextCodeAsync(tenantId.Value, SequenceEntityType.Branch, ct);
            if (existingBranchCodes.Contains(code))
            {
                var idx = existingBranchCodes.Count + 1;
                while (existingBranchCodes.Contains($"BR-{idx:D2}"))
                {
                    idx++;
                }
                code = $"BR-{idx:D2}";
            }

            var existingBranchCount = existingBranchCodes.Count;

            var branch = new Branch
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId.Value,
                Code = code,
                Name = cleanName,
                City = string.IsNullOrWhiteSpace(request.City) ? null : request.City.Trim(),
                Address = string.IsNullOrWhiteSpace(request.Address) ? null : request.Address.Trim(),
                Phone = string.IsNullOrWhiteSpace(request.Phone) ? null : DigitNormalizer.ToLatinDigits(request.Phone).Trim(),
                DefaultWarehouseId = defaultWarehouseId,
                DefaultCashBoxId = defaultCashBoxId,
                IsMainBranch = existingBranchCount == 0,
                AllowLinkedWarehouseSales = request.AllowLinkedWarehouseSales,
                IsActive = true,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            };

            _context.Branches.Add(branch);
            await _context.SaveChangesAsync(ct);

            // Every Branch owns one dedicated Internal Store Stock warehouse (IsStoreInternal = true, OwnerBranchId = branch.Id)
            var existingWhCodes = (await _context.Warehouses
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(w => w.TenantId == tenantId.Value)
                .Select(w => w.Code)
                .ToListAsync(ct))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var whCode = await _sequenceGenerator.NextCodeAsync(tenantId.Value, SequenceEntityType.Warehouse, ct);
            if (existingWhCodes.Contains(whCode))
            {
                var idx = existingWhCodes.Count + 1;
                while (existingWhCodes.Contains($"WH-{idx:D2}"))
                {
                    idx++;
                }
                whCode = $"WH-{idx:D2}";
            }

            var internalWh = new ERP.Warehouse.Api.Models.Warehouse
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId.Value,
                BranchId = branch.Id,
                IsStoreInternal = true,
                LocationType = WarehouseLocationType.StoreInternal,
                OwnerBranchId = branch.Id,
                Code = whCode,
                Type = "STORE",
                Name = $"مخزون {cleanName}",
                Location = branch.Address ?? branch.City ?? cleanName,
                ContactPhone = branch.Phone,
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            _context.Warehouses.Add(internalWh);
            // Persist internal store warehouse before cash_boxes or links insert
            await _context.SaveChangesAsync(ct);

            var internalWarehouseId = internalWh.Id;
            var internalWarehouseName = internalWh.Name;
            if (!defaultWarehouseId.HasValue)
            {
                branch.DefaultWarehouseId = internalWh.Id;
                defaultWarehouseId = internalWh.Id;
                defaultWarehouseName = internalWh.Name;
            }

            var linkedIdsToCreate = (request.LinkedWarehouseIds ?? new List<Guid>())
                .Where(id => id != Guid.Empty && id != internalWh.Id)
                .Distinct()
                .ToList();
            if (defaultWarehouseId.HasValue && defaultWarehouseId.Value != internalWh.Id && !linkedIdsToCreate.Contains(defaultWarehouseId.Value))
            {
                linkedIdsToCreate.Add(defaultWarehouseId.Value);
            }

            if (linkedIdsToCreate.Count > 0)
            {
                var validLinkedWarehouses = await _context.Warehouses
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(w => w.TenantId == tenantId.Value && w.IsActive && !w.IsStoreInternal && linkedIdsToCreate.Contains(w.Id))
                    .Select(w => w.Id)
                    .ToListAsync(ct);

                if (validLinkedWarehouses.Count != linkedIdsToCreate.Count)
                {
                    await tx.RollbackAsync(ct);
                    return new BranchServiceResult<BranchDto>(false, StatusCodes.Status400BadRequest, "ERR_CANNOT_LINK_INTERNAL_WAREHOUSE", "BRANCH");
                }

                var linkTime = DateTime.UtcNow;
                foreach (var wid in validLinkedWarehouses)
                {
                    _context.BranchWarehouseLinks.Add(new BranchWarehouseLink
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId.Value,
                        BranchId = branch.Id,
                        WarehouseId = wid,
                        CreatedAtUtc = linkTime
                    });
                }
            }

            if (!defaultCashBoxId.HasValue && request.CreateDefaultCashBox)
            {
                var existingBoxCodes = (await _context.CashBoxes
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(c => c.TenantId == tenantId.Value)
                    .Select(c => c.Code)
                    .ToListAsync(ct))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                var cbIdx = existingBoxCodes.Count + 1;
                while (existingBoxCodes.Contains($"CB-{cbIdx:D2}"))
                {
                    cbIdx++;
                }
                var cbCode = $"CB-{cbIdx:D2}";

                var newCb = new CashBox
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId.Value,
                    BranchId = branch.Id,
                    WarehouseId = branch.DefaultWarehouseId,
                    Code = cbCode,
                    Name = $"صندوق {cleanName}",
                    Currency = string.IsNullOrWhiteSpace(tenant.Currency) ? "IQD" : tenant.Currency,
                    AccountType = "Cashbox",
                    AccountSubtype = "CASH",
                    CurrentBalance = 0m,
                    IsDefaultPos = branch.IsMainBranch,
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };
                _context.CashBoxes.Add(newCb);
                branch.DefaultCashBoxId = newCb.Id;
                defaultCashBoxId = newCb.Id;
                defaultCashBoxName = newCb.Name;
            }

            _auditLogService?.QueueLog("BRANCH_CREATED", "branches", branch.Id.ToString(), newValues: new
            {
                branch.Code,
                branch.Name,
                branch.City,
                branch.DefaultWarehouseId,
                branch.DefaultCashBoxId
            });

            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            if (_realtimePublisher != null)
            {
                await _realtimePublisher.PublishTenantEventAsync(tenantId.Value, RealtimeEventTypes.EntitlementsUpdated, branch.Id.ToString(), ct);
            }

            return new BranchServiceResult<BranchDto>(
                true,
                StatusCodes.Status201Created,
                Data: new BranchDto(
                    branch.Id,
                    branch.Code,
                    branch.Name,
                    branch.City,
                    branch.Address,
                    branch.Phone,
                    defaultWarehouseId,
                    defaultWarehouseName,
                    defaultCashBoxId,
                    defaultCashBoxName,
                    branch.IsMainBranch,
                    branch.AllowLinkedWarehouseSales,
                    branch.IsActive,
                    branch.CreatedAtUtc,
                    0,
                    internalWarehouseId,
                    internalWarehouseName,
                    linkedIdsToCreate));
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "CreateBranchAsync failed for tenant {TenantId} and branch {BranchName}", tenantId, cleanName);
            await tx.RollbackAsync(ct);
            throw;
        }
    }

    public async Task<BranchServiceResult<BranchDto>> UpdateBranchAsync(
        Guid branchId,
        UpsertBranchRequestDto request,
        CancellationToken ct = default)
    {
        var tenantId = _tenantProvider.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return new BranchServiceResult<BranchDto>(false, StatusCodes.Status403Forbidden, "ERR_INVALID_TENANT_CONTEXT", "AUTH");
        }

        var cleanName = request?.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(cleanName))
        {
            return new BranchServiceResult<BranchDto>(false, StatusCodes.Status400BadRequest, "ERR_BRANCH_NAME_REQUIRED", "BRANCH");
        }

        var branch = await _context.Branches
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(b => b.Id == branchId && b.TenantId == tenantId.Value, ct);
        if (branch == null)
        {
            return new BranchServiceResult<BranchDto>(false, StatusCodes.Status404NotFound, "ERR_BRANCH_NOT_FOUND", "BRANCH");
        }

        Guid? defaultWarehouseId = request!.DefaultWarehouseId.HasValue && request.DefaultWarehouseId.Value != Guid.Empty
            ? request.DefaultWarehouseId.Value
            : null;
        if (defaultWarehouseId.HasValue)
        {
            var whExists = await _context.Warehouses
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(w => w.Id == defaultWarehouseId.Value && w.TenantId == tenantId.Value, ct);
            if (!whExists)
            {
                return new BranchServiceResult<BranchDto>(false, StatusCodes.Status404NotFound, "ERR_WAREHOUSE_NOT_FOUND", "INVENTORY");
            }
        }

        Guid? defaultCashBoxId = request.DefaultCashBoxId.HasValue && request.DefaultCashBoxId.Value != Guid.Empty
            ? request.DefaultCashBoxId.Value
            : null;
        if (defaultCashBoxId.HasValue)
        {
            var cbExists = await _context.CashBoxes
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(c => c.Id == defaultCashBoxId.Value && c.TenantId == tenantId.Value, ct);
            if (!cbExists)
            {
                return new BranchServiceResult<BranchDto>(false, StatusCodes.Status404NotFound, "ERR_TREASURY_ACCOUNT_NOT_FOUND", "TREASURY");
            }
        }

        branch.Name = cleanName;
        branch.City = string.IsNullOrWhiteSpace(request.City) ? null : request.City.Trim();
        branch.Address = string.IsNullOrWhiteSpace(request.Address) ? null : request.Address.Trim();
        branch.Phone = string.IsNullOrWhiteSpace(request.Phone) ? null : DigitNormalizer.ToLatinDigits(request.Phone).Trim();
        branch.DefaultWarehouseId = defaultWarehouseId;
        branch.DefaultCashBoxId = defaultCashBoxId;
        branch.AllowLinkedWarehouseSales = request.AllowLinkedWarehouseSales;
        branch.UpdatedAtUtc = DateTime.UtcNow;

        // Keep internal store warehouse name synchronized as "مخزون {branch.Name}"
        var internalToRename = await _context.Warehouses
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(w => w.TenantId == tenantId.Value && w.OwnerBranchId == branch.Id && (w.IsStoreInternal || w.LocationType == WarehouseLocationType.StoreInternal), ct);
        if (internalToRename != null)
        {
            internalToRename.Name = $"مخزون {cleanName}";
            internalToRename.LocationType = WarehouseLocationType.StoreInternal;
            internalToRename.IsStoreInternal = true;
            internalToRename.UpdatedAt = DateTime.UtcNow;
        }

        if (request.LinkedWarehouseIds != null)
        {
            var distinctWhIds = request.LinkedWarehouseIds.Where(id => id != Guid.Empty).Distinct().ToList();
            if (distinctWhIds.Count > 0)
            {
                var validCount = await _context.Warehouses
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .CountAsync(w => w.TenantId == tenantId.Value && w.IsActive && !w.IsStoreInternal && w.LocationType != WarehouseLocationType.StoreInternal && distinctWhIds.Contains(w.Id), ct);
                if (validCount != distinctWhIds.Count)
                {
                    return new BranchServiceResult<BranchDto>(false, StatusCodes.Status400BadRequest, "ERR_CANNOT_LINK_INTERNAL_WAREHOUSE", "BRANCH");
                }
            }

            var existingLinks = await _context.BranchWarehouseLinks
                .IgnoreQueryFilters()
                .Where(l => l.TenantId == tenantId.Value && l.BranchId == branch.Id)
                .ToListAsync(ct);
            _context.BranchWarehouseLinks.RemoveRange(existingLinks);
            var nowUtc = DateTime.UtcNow;
            foreach (var wid in distinctWhIds)
            {
                _context.BranchWarehouseLinks.Add(new BranchWarehouseLink
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId.Value,
                    BranchId = branch.Id,
                    WarehouseId = wid,
                    CreatedAtUtc = nowUtc
                });
            }
        }

        _auditLogService?.QueueLog("BRANCH_UPDATED", "branches", branch.Id.ToString(), newValues: new
        {
            branch.Name,
            branch.City,
            branch.DefaultWarehouseId,
            branch.DefaultCashBoxId,
            branch.AllowLinkedWarehouseSales
        });

        await _context.SaveChangesAsync(ct);

        var whName = defaultWarehouseId.HasValue
            ? await _context.Warehouses.IgnoreQueryFilters().AsNoTracking().Where(w => w.Id == defaultWarehouseId.Value).Select(w => w.Name).FirstOrDefaultAsync(ct)
            : null;
        var cbName = defaultCashBoxId.HasValue
            ? await _context.CashBoxes.IgnoreQueryFilters().AsNoTracking().Where(c => c.Id == defaultCashBoxId.Value).Select(c => c.Name).FirstOrDefaultAsync(ct)
            : null;
        var internalInfo = await _context.Warehouses.IgnoreQueryFilters().AsNoTracking()
            .Where(w => w.TenantId == tenantId.Value && w.IsStoreInternal && w.OwnerBranchId == branch.Id)
            .Select(w => new { w.Id, w.Name })
            .FirstOrDefaultAsync(ct);
        var linkedWarehouseIds = await _context.BranchWarehouseLinks.IgnoreQueryFilters().AsNoTracking()
            .Where(l => l.TenantId == tenantId.Value && l.BranchId == branch.Id)
            .Select(l => l.WarehouseId)
            .ToListAsync(ct);
        var userCount = await _context.UserBranches.IgnoreQueryFilters().CountAsync(ub => ub.TenantId == tenantId.Value && ub.BranchId == branch.Id, ct);

        return new BranchServiceResult<BranchDto>(
            true,
            StatusCodes.Status200OK,
            Data: new BranchDto(
                branch.Id,
                branch.Code,
                branch.Name,
                branch.City,
                branch.Address,
                branch.Phone,
                branch.DefaultWarehouseId,
                whName,
                branch.DefaultCashBoxId,
                cbName,
                branch.IsMainBranch,
                branch.AllowLinkedWarehouseSales,
                branch.IsActive,
                branch.CreatedAtUtc,
                userCount,
                internalInfo?.Id,
                internalInfo?.Name,
                linkedWarehouseIds,
                branch.CardAccountId,
                branch.BankTransferAccountId,
                branch.ZainCashAccountId,
                branch.QiCardAccountId));
    }

    public async Task<BranchServiceResult<BranchPaymentAccountsDto>> SetBranchPaymentAccountsAsync(
        Guid branchId,
        SetBranchPaymentAccountsRequestDto request,
        CancellationToken ct = default)
    {
        var tenantId = _tenantProvider.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return new BranchServiceResult<BranchPaymentAccountsDto>(false, StatusCodes.Status403Forbidden, "ERR_INVALID_TENANT_CONTEXT", "AUTH");
        }

        var branch = await _context.Branches
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(b => b.Id == branchId && b.TenantId == tenantId.Value, ct);
        if (branch == null)
        {
            return new BranchServiceResult<BranchPaymentAccountsDto>(false, StatusCodes.Status404NotFound, "ERR_BRANCH_NOT_FOUND", "BRANCH");
        }

        static Guid? Clean(Guid? id) => id.HasValue && id.Value != Guid.Empty ? id.Value : null;
        var requested = new (string Method, Guid? AccountId)[]
        {
            (SalePaymentMethods.Card, Clean(request?.CardAccountId)),
            (SalePaymentMethods.BankTransfer, Clean(request?.BankTransferAccountId)),
            (SalePaymentMethods.ZainCash, Clean(request?.ZainCashAccountId)),
            (SalePaymentMethods.QiCard, Clean(request?.QiCardAccountId))
        };

        foreach (var (method, accountId) in requested)
        {
            if (!accountId.HasValue)
            {
                continue;
            }

            try
            {
                await _paymentAccountResolver.ValidateAccountForBranchAsync(tenantId.Value, branch.Id, method, accountId.Value, ct);
            }
            catch (PaymentAccountException ex)
            {
                return new BranchServiceResult<BranchPaymentAccountsDto>(
                    false,
                    ex.StatusCode,
                    ex.ErrorCode,
                    "PAYMENT",
                    Metadata: new Dictionary<string, object> { ["paymentMethod"] = method });
            }
        }

        var previous = new
        {
            branch.CardAccountId,
            branch.BankTransferAccountId,
            branch.ZainCashAccountId,
            branch.QiCardAccountId
        };

        branch.CardAccountId = requested[0].AccountId;
        branch.BankTransferAccountId = requested[1].AccountId;
        branch.ZainCashAccountId = requested[2].AccountId;
        branch.QiCardAccountId = requested[3].AccountId;
        branch.UpdatedAtUtc = DateTime.UtcNow;

        _auditLogService?.QueueLog("BRANCH_PAYMENT_ACCOUNTS_UPDATED", "branches", branch.Id.ToString(),
            oldValues: previous,
            newValues: new
            {
                branch.CardAccountId,
                branch.BankTransferAccountId,
                branch.ZainCashAccountId,
                branch.QiCardAccountId
            });

        await _context.SaveChangesAsync(ct);

        return new BranchServiceResult<BranchPaymentAccountsDto>(
            true,
            StatusCodes.Status200OK,
            Data: new BranchPaymentAccountsDto(
                branch.Id,
                branch.DefaultCashBoxId,
                branch.CardAccountId,
                branch.BankTransferAccountId,
                branch.ZainCashAccountId,
                branch.QiCardAccountId));
    }

    public async Task<BranchServiceResult<BranchDto>> ToggleBranchStatusAsync(
        Guid branchId,
        bool? targetIsActive,
        CancellationToken ct = default)
    {
        var tenantId = _tenantProvider.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return new BranchServiceResult<BranchDto>(false, StatusCodes.Status403Forbidden, "ERR_INVALID_TENANT_CONTEXT", "AUTH");
        }

        await using var tx = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            var branch = await _context.Branches
                .FromSqlInterpolated($"SELECT * FROM branches WHERE id = {branchId} AND tenant_id = {tenantId.Value} FOR UPDATE")
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(ct);

            if (branch == null)
            {
                await tx.RollbackAsync(ct);
                return new BranchServiceResult<BranchDto>(false, StatusCodes.Status404NotFound, "ERR_BRANCH_NOT_FOUND", "BRANCH");
            }

            var nextState = targetIsActive ?? !branch.IsActive;

            if (!nextState)
            {
                if (branch.IsMainBranch)
                {
                    await tx.RollbackAsync(ct);
                    return new BranchServiceResult<BranchDto>(
                        false,
                        StatusCodes.Status409Conflict,
                        "ERR_BRANCH_HAS_ACTIVE_OPERATIONS",
                        "BRANCH",
                        Metadata: new Dictionary<string, object> { ["reason"] = "MAIN_BRANCH" });
                }

                var hasOpenShift = await _context.CashierShifts
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .AnyAsync(s => s.TenantId == tenantId.Value
                        && s.BranchId == branch.Id
                        && (s.Status == CashierShiftStatuses.Active || s.Status == "OPEN" || s.Status == "Active"), ct);

                if (hasOpenShift)
                {
                    await tx.RollbackAsync(ct);
                    return new BranchServiceResult<BranchDto>(
                        false,
                        StatusCodes.Status409Conflict,
                        "ERR_BRANCH_HAS_ACTIVE_OPERATIONS",
                        "BRANCH",
                        Metadata: new Dictionary<string, object> { ["reason"] = "OPEN_SHIFT" });
                }

                var hasInTransitTransfer = await _context.StockTransfers
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .AnyAsync(st => st.TenantId == tenantId.Value
                        && st.Status == StockTransferStatuses.InTransit
                        && (st.FromBranchId == branch.Id || st.ToBranchId == branch.Id), ct);

                if (hasInTransitTransfer)
                {
                    await tx.RollbackAsync(ct);
                    return new BranchServiceResult<BranchDto>(
                        false,
                        StatusCodes.Status409Conflict,
                        "ERR_BRANCH_HAS_ACTIVE_OPERATIONS",
                        "BRANCH",
                        Metadata: new Dictionary<string, object> { ["reason"] = "IN_TRANSIT_TRANSFER" });
                }
            }
            else if (!branch.IsActive)
            {
                var tenant = await _context.Tenants
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .FirstOrDefaultAsync(t => t.Id == tenantId.Value, ct);
                var plan = PlanEntitlementsRegistry.ResolveEffectivePlan(tenant);
                var quotas = PlanEntitlementsRegistry.GetQuotas(plan);
                var activeCount = await _context.Branches
                    .IgnoreQueryFilters()
                    .CountAsync(b => b.TenantId == tenantId.Value && b.IsActive, ct);

                if (quotas.MaxBranches.HasValue && activeCount >= quotas.MaxBranches.Value)
                {
                    await tx.RollbackAsync(ct);
                    return new BranchServiceResult<BranchDto>(
                        false,
                        StatusCodes.Status403Forbidden,
                        "ERR_PLAN_BRANCH_LIMIT_REACHED",
                        "SUBSCRIPTION",
                        Metadata: new Dictionary<string, object>
                        {
                            ["currentCount"] = activeCount,
                            ["maxAllowed"] = quotas.MaxBranches.Value,
                            ["requiredPlan"] = nameof(SubscriptionPlan.Enterprise)
                        });
                }
            }

            branch.IsActive = nextState;
            branch.UpdatedAtUtc = DateTime.UtcNow;

            _auditLogService?.QueueLog(
                nextState ? "BRANCH_ACTIVATED" : "BRANCH_DEACTIVATED",
                "branches",
                branch.Id.ToString(),
                newValues: new { branch.Code, branch.Name, branch.IsActive });

            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            var userCount = await _context.UserBranches.IgnoreQueryFilters().CountAsync(ub => ub.TenantId == tenantId.Value && ub.BranchId == branch.Id, ct);
            return new BranchServiceResult<BranchDto>(
                true,
                StatusCodes.Status200OK,
                Data: new BranchDto(
                    branch.Id,
                    branch.Code,
                    branch.Name,
                    branch.City,
                    branch.Address,
                    branch.Phone,
                    branch.DefaultWarehouseId,
                    null,
                    branch.DefaultCashBoxId,
                    null,
                    branch.IsMainBranch,
                    branch.AllowLinkedWarehouseSales,
                    branch.IsActive,
                    branch.CreatedAtUtc,
                    userCount,
                    CardAccountId: branch.CardAccountId,
                    BankTransferAccountId: branch.BankTransferAccountId,
                    ZainCashAccountId: branch.ZainCashAccountId,
                    QiCardAccountId: branch.QiCardAccountId));
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "ToggleBranchStatusAsync failed for tenant {TenantId} and branch {BranchId}", tenantId, branchId);
            await tx.RollbackAsync(ct);
            throw;
        }
    }

    public async Task<BranchServiceResult<List<Guid>>> GetBranchUserIdsAsync(
        Guid branchId,
        CancellationToken ct = default)
    {
        var tenantId = _tenantProvider.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return new BranchServiceResult<List<Guid>>(false, StatusCodes.Status403Forbidden, "ERR_INVALID_TENANT_CONTEXT", "AUTH");
        }

        var exists = await _context.Branches
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(b => b.Id == branchId && b.TenantId == tenantId.Value, ct);
        if (!exists)
        {
            return new BranchServiceResult<List<Guid>>(false, StatusCodes.Status404NotFound, "ERR_BRANCH_NOT_FOUND", "BRANCH");
        }

        var userIds = await _context.UserBranches
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(ub => ub.TenantId == tenantId.Value && ub.BranchId == branchId)
            .Select(ub => ub.UserId)
            .ToListAsync(ct);

        return new BranchServiceResult<List<Guid>>(true, StatusCodes.Status200OK, Data: userIds);
    }

    public async Task<BranchServiceResult<List<Guid>>> SetBranchUsersAsync(
        Guid branchId,
        List<Guid> userIds,
        CancellationToken ct = default)
    {
        var tenantId = _tenantProvider.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return new BranchServiceResult<List<Guid>>(false, StatusCodes.Status403Forbidden, "ERR_INVALID_TENANT_CONTEXT", "AUTH");
        }

        var branch = await _context.Branches
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == branchId && b.TenantId == tenantId.Value, ct);
        if (branch == null)
        {
            return new BranchServiceResult<List<Guid>>(false, StatusCodes.Status404NotFound, "ERR_BRANCH_NOT_FOUND", "BRANCH");
        }

        var distinctInput = (userIds ?? new List<Guid>()).Where(id => id != Guid.Empty).Distinct().ToList();
        var validUserIds = distinctInput.Count > 0
            ? await _context.Users
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(u => u.TenantId == tenantId.Value && distinctInput.Contains(u.Id))
                .Select(u => u.Id)
                .ToListAsync(ct)
            : new List<Guid>();

        if (validUserIds.Count != distinctInput.Count)
        {
            return new BranchServiceResult<List<Guid>>(false, StatusCodes.Status404NotFound, "ERR_USER_NOT_FOUND", "STAFF");
        }

        await using var tx = await _context.Database.BeginTransactionAsync(ct);
        var existing = await _context.UserBranches
            .IgnoreQueryFilters()
            .Where(ub => ub.TenantId == tenantId.Value && ub.BranchId == branchId)
            .ToListAsync(ct);

        var toRemove = existing.Where(e => !validUserIds.Contains(e.UserId)).ToList();
        if (toRemove.Count > 0)
        {
            _context.UserBranches.RemoveRange(toRemove);
        }

        var existingSet = existing.Select(e => e.UserId).ToHashSet();
        var nowUtc = DateTime.UtcNow;
        foreach (var uid in validUserIds.Where(id => !existingSet.Contains(id)))
        {
            _context.UserBranches.Add(new UserBranch
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId.Value,
                UserId = uid,
                BranchId = branchId,
                CreatedAtUtc = nowUtc
            });
        }

        _auditLogService?.QueueLog("BRANCH_USERS_UPDATED", "branches", branch.Id.ToString(), newValues: new
        {
            branch.Code,
            AssignedUserIds = validUserIds
        });

        await _context.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new BranchServiceResult<List<Guid>>(true, StatusCodes.Status200OK, Data: validUserIds);
    }

    public async Task<BranchServiceResult<List<Guid>>> SetBranchWarehousesAsync(
        Guid branchId,
        List<Guid> warehouseIds,
        CancellationToken ct = default)
    {
        var tenantId = _tenantProvider.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return new BranchServiceResult<List<Guid>>(false, StatusCodes.Status403Forbidden, "ERR_INVALID_TENANT_CONTEXT", "AUTH");
        }

        var branch = await _context.Branches
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == branchId && b.TenantId == tenantId.Value, ct);
        if (branch == null)
        {
            return new BranchServiceResult<List<Guid>>(false, StatusCodes.Status404NotFound, "ERR_BRANCH_NOT_FOUND", "BRANCH");
        }

        var distinctInput = (warehouseIds ?? new List<Guid>()).Where(id => id != Guid.Empty).Distinct().ToList();
        if (distinctInput.Count > 0)
        {
            var validWarehouses = await _context.Warehouses
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(w => w.TenantId == tenantId.Value && w.IsActive && distinctInput.Contains(w.Id))
                .Select(w => new { w.Id, IsInternal = w.IsStoreInternal || w.LocationType == WarehouseLocationType.StoreInternal })
                .ToListAsync(ct);

            if (validWarehouses.Count != distinctInput.Count)
            {
                return new BranchServiceResult<List<Guid>>(false, StatusCodes.Status404NotFound, "ERR_WAREHOUSE_NOT_FOUND", "INVENTORY");
            }

            if (validWarehouses.Any(w => w.IsInternal))
            {
                return new BranchServiceResult<List<Guid>>(false, StatusCodes.Status400BadRequest, "ERR_CANNOT_LINK_INTERNAL_WAREHOUSE", "BRANCH");
            }
        }

        await using var tx = await _context.Database.BeginTransactionAsync(ct);
        var existing = await _context.BranchWarehouseLinks
            .IgnoreQueryFilters()
            .Where(l => l.TenantId == tenantId.Value && l.BranchId == branchId)
            .ToListAsync(ct);

        _context.BranchWarehouseLinks.RemoveRange(existing);
        var nowUtc = DateTime.UtcNow;
        foreach (var wid in distinctInput)
        {
            _context.BranchWarehouseLinks.Add(new BranchWarehouseLink
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId.Value,
                BranchId = branchId,
                WarehouseId = wid,
                CreatedAtUtc = nowUtc
            });
        }

        _auditLogService?.QueueLog("BRANCH_WAREHOUSES_UPDATED", "branches", branch.Id.ToString(), newValues: new
        {
            branch.Code,
            LinkedWarehouseIds = distinctInput
        });

        await _context.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        if (_realtimePublisher != null)
        {
            await _realtimePublisher.PublishTenantEventAsync(tenantId.Value, RealtimeEventTypes.InventoryUpdated, branch.Id.ToString(), ct);
        }

        return new BranchServiceResult<List<Guid>>(true, StatusCodes.Status200OK, Data: distinctInput);
    }
}
