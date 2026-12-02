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
    bool IsActive,
    DateTime CreatedAtUtc,
    int AssignedUsersCount);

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
    bool CreateDefaultCashBox = false);

public sealed record ToggleBranchStatusRequestDto(bool? IsActive = null);

public sealed record SetBranchUsersRequestDto(List<Guid> UserIds);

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
        CancellationToken ct = default)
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

        if (requireSingleBranch && explicitlyRequestedAll)
        {
            return Deny(StatusCodes.Status400BadRequest, "ERR_BRANCH_REQUIRED", "BRANCH");
        }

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

        var activeTenantBranches = await _context.Branches
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(b => b.TenantId == tenantId && b.IsActive)
            .OrderByDescending(b => b.IsMainBranch)
            .ThenBy(b => b.CreatedAtUtc)
            .Select(b => new { b.Id, b.Code, b.IsMainBranch })
            .ToListAsync(ct);

        List<Guid> assignedBranchIds;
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
        }
        else
        {
            assignedBranchIds = new List<Guid>();
        }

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
                AllowedBranchIds: new[] { matchedBranch.Id });
        }

        if (requireSingleBranch)
        {
            if (assignedBranchIds.Count == 0)
            {
                return Deny(StatusCodes.Status403Forbidden, "ERR_BRANCH_ACCESS_DENIED", "BRANCH");
            }

            // Pick user's single assigned branch or tenant main branch fallback when omitted
            var chosenId = assignedBranchIds[0];
            if (dbUser != null && !string.IsNullOrWhiteSpace(dbUser.BranchId))
            {
                var legacyMatch = activeTenantBranches.FirstOrDefault(b =>
                    assignedBranchIds.Contains(b.Id) &&
                    (string.Equals(b.Id.ToString(), dbUser.BranchId, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(b.Code, dbUser.BranchId, StringComparison.OrdinalIgnoreCase)));
                if (legacyMatch != null)
                {
                    chosenId = legacyMatch.Id;
                }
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
                EffectiveBranchId: chosenId,
                AllowedBranchIds: new[] { chosenId });
        }

        return new BranchAccessResolution(
            Success: true,
            HttpStatusCode: StatusCodes.Status200OK,
            ErrorCode: null,
            Domain: null,
            TenantId: tenantId,
            UserId: userId,
            AllBranchesAllowed: allBranchesAllowed,
            IsAllBranchesMode: allBranchesAllowed,
            EffectiveBranchId: allBranchesAllowed ? null : (assignedBranchIds.Count == 1 ? assignedBranchIds[0] : (Guid?)null),
            AllowedBranchIds: assignedBranchIds);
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
    private readonly IAuditLogService? _auditLogService;
    private readonly IRealtimeEventPublisher? _realtimePublisher;
    private readonly ILogger<BranchService>? _logger;

    public BranchService(
        AppDbContext context,
        ITenantProvider tenantProvider,
        IBranchContextService branchContext,
        ITenantSequenceGenerator sequenceGenerator,
        IAuditLogService? auditLogService = null,
        IRealtimeEventPublisher? realtimePublisher = null,
        ILogger<BranchService>? logger = null)
    {
        _context = context;
        _tenantProvider = tenantProvider;
        _branchContext = branchContext;
        _sequenceGenerator = sequenceGenerator;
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

        var access = await _branchContext.ResolveBranchContextAsync(null, requireSingleBranch: false, ct);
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
        var warehousesById = await _context.Warehouses
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(w => w.TenantId == tenantId.Value)
            .ToDictionaryAsync(w => w.Id, w => w.Name, ct);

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

        var dtos = rows.Select(b => new BranchDto(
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
            IsActive: b.IsActive,
            CreatedAtUtc: b.CreatedAtUtc,
            AssignedUsersCount: userCounts.TryGetValue(b.Id, out var c) ? c : 0
        )).ToList();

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
        var access = await _branchContext.ResolveBranchContextAsync(null, requireSingleBranch: false, ct);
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
                b.DefaultCashBoxId))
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
                IsActive = true,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            };

            _context.Branches.Add(branch);
            await _context.SaveChangesAsync(ct);

            if (!defaultWarehouseId.HasValue && request.CreateDefaultWarehouse)
            {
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

                var newWh = new ERP.Warehouse.Api.Models.Warehouse
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId.Value,
                    BranchId = branch.Id,
                    Code = whCode,
                    Type = "STORE",
                    Name = $"مخزن {cleanName}",
                    Location = branch.Address ?? branch.City ?? cleanName,
                    ContactPhone = branch.Phone,
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };
                _context.Warehouses.Add(newWh);
                // Persist warehouse before cash_boxes insert: cash_boxes.warehouse_id has a DB FK to warehouses(id)
                // without an EF navigation property on CashBox.
                await _context.SaveChangesAsync(ct);

                branch.DefaultWarehouseId = newWh.Id;
                defaultWarehouseId = newWh.Id;
                defaultWarehouseName = newWh.Name;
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
                    branch.IsActive,
                    branch.CreatedAtUtc,
                    0));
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
        branch.UpdatedAtUtc = DateTime.UtcNow;

        _auditLogService?.QueueLog("BRANCH_UPDATED", "branches", branch.Id.ToString(), newValues: new
        {
            branch.Name,
            branch.City,
            branch.DefaultWarehouseId,
            branch.DefaultCashBoxId
        });

        await _context.SaveChangesAsync(ct);

        var whName = defaultWarehouseId.HasValue
            ? await _context.Warehouses.IgnoreQueryFilters().AsNoTracking().Where(w => w.Id == defaultWarehouseId.Value).Select(w => w.Name).FirstOrDefaultAsync(ct)
            : null;
        var cbName = defaultCashBoxId.HasValue
            ? await _context.CashBoxes.IgnoreQueryFilters().AsNoTracking().Where(c => c.Id == defaultCashBoxId.Value).Select(c => c.Name).FirstOrDefaultAsync(ct)
            : null;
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
                branch.IsActive,
                branch.CreatedAtUtc,
                userCount));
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
                    branch.IsActive,
                    branch.CreatedAtUtc,
                    userCount));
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
}
