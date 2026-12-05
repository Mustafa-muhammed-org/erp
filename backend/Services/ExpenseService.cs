using System.Collections.Concurrent;
using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;

namespace ERP.Warehouse.Api.Services;

public interface IExpenseService
{
    Task<List<ExpenseCategoryDto>> GetCategoriesAsync(CancellationToken ct = default);
    Task<ApiResponse<List<ExpenseCategoryDto>>> SeedDefaultCategoriesAsync(string? locale = null, CancellationToken ct = default);
    Task<ApiResponse<ExpenseCategoryDto>> CreateCategoryAsync(CreateExpenseCategoryRequest request);
    Task<ApiResponse<ExpenseCategoryDto>> UpdateCategoryAsync(Guid id, UpdateExpenseCategoryRequest request);
    Task<ApiResponse<bool>> DeleteCategoryAsync(Guid id);

    Task<List<ExpenseBudgetStatusDto>> GetBudgetsAsync(Guid? branchId = null, CancellationToken ct = default);
    Task<ApiResponse<ExpenseBudgetStatusDto>> UpsertBudgetAsync(UpsertExpenseBudgetRequest request, string? actorName, CancellationToken ct = default);

    Task<List<ExpenseVoucherDto>> GetVouchersAsync(
        DateTime? fromDate,
        DateTime? toDate,
        Guid? categoryId,
        string? status,
        string? groupType = null,
        Guid? branchId = null,
        string? budgetStatus = null);

    Task<ExpenseVoucherDto?> GetVoucherByIdAsync(Guid id);
    Task<ApiResponse<ExpenseVoucherDto>> CreateVoucherAsync(CreateExpenseVoucherRequest request, string? createdBy);
    Task<ApiResponse<ExpenseVoucherDto>> UpdateVoucherAsync(Guid id, UpdateExpenseVoucherRequest request, string? updatedBy);
    Task<ApiResponse<ExpenseVoucherDto>> ApproveVoucherAsync(Guid id, ApproveExpenseVoucherRequest request, string? approvedBy);
    Task<ApiResponse<ExpenseVoucherDto>> RejectVoucherAsync(Guid id, string? rejectedBy, string? reason);
    Task<ApiResponse<ExpenseVoucherDto>> VoidVoucherAsync(Guid id, string? voidedBy, string? reason);
    Task<ExpensesSummaryDto> GetSummaryAsync(DateTime? startDate, DateTime? endDate, Guid? branchId = null);
}

public class ExpenseService : IExpenseService
{
    private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> TenantSeedLocks = new();
    private static readonly TimeSpan RedisLockExpiry = TimeSpan.FromSeconds(15);

    private readonly AppDbContext _context;
    private readonly ILogger<ExpenseService> _logger;
    private readonly IAuditLogService? _auditLogService;
    private readonly ITenantSequenceGenerator _sequenceGenerator;
    private readonly IRealtimeEventPublisher? _realtimePublisher;
    private readonly IBranchContextService? _branchContext;
    private readonly IConnectionMultiplexer? _redis;
    private readonly IProfitabilityCacheInvalidator? _profitabilityCache;

    public ExpenseService(
        AppDbContext context,
        ILogger<ExpenseService> logger,
        ITenantSequenceGenerator sequenceGenerator,
        IAuditLogService? auditLogService = null,
        IRealtimeEventPublisher? realtimePublisher = null,
        IBranchContextService? branchContext = null,
        IConnectionMultiplexer? redis = null,
        IProfitabilityCacheInvalidator? profitabilityCache = null)
    {
        _context = context;
        _logger = logger;
        _sequenceGenerator = sequenceGenerator;
        _auditLogService = auditLogService;
        _realtimePublisher = realtimePublisher;
        _branchContext = branchContext;
        _redis = redis;
        _profitabilityCache = profitabilityCache;
    }

    public async Task<List<ExpenseCategoryDto>> GetCategoriesAsync(CancellationToken ct = default)
    {
        var tenantId = _context.CurrentTenantId;
        var existing = await _context.ExpenseCategories
            .AsNoTracking()
            .OrderBy(c => c.GroupType)
            .ThenBy(c => c.Code)
            .ThenBy(c => c.Name)
            .ToListAsync(ct);

        if (existing.Count == 0 && tenantId.HasValue && tenantId.Value != Guid.Empty)
        {
            var seeded = await SeedDefaultCategoriesAsync("ar", ct);
            if (seeded.Success && seeded.Data != null)
            {
                return seeded.Data;
            }
        }

        return existing.Select(MapCategoryDto).ToList();
    }

    public async Task<ApiResponse<List<ExpenseCategoryDto>>> SeedDefaultCategoriesAsync(string? locale = null, CancellationToken ct = default)
    {
        var tenantId = _context.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return ApiResponse<List<ExpenseCategoryDto>>.Fail("ERR_TENANT_REQUIRED", "EXPENSES");
        }

        var sem = TenantSeedLocks.GetOrAdd(tenantId.Value, _ => new SemaphoreSlim(1, 1));
        await sem.WaitAsync(ct);
        try
        {
            var useEnglish = string.Equals((locale ?? "ar").Trim(), "en", StringComparison.OrdinalIgnoreCase);
            var existingCodes = await _context.ExpenseCategories
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(c => c.TenantId == tenantId.Value)
                .Select(c => c.Code.ToUpper())
                .ToListAsync(ct);

            var codeSet = existingCodes.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var now = DateTime.UtcNow;
            var addedCount = 0;

            foreach (var seed in ExpenseDefaultCategoryCatalog.Items)
            {
                if (codeSet.Contains(seed.Code)) continue;
                _context.ExpenseCategories.Add(new ExpenseCategory
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId.Value,
                    Code = seed.Code,
                    Name = useEnglish ? seed.NameEn : seed.NameAr,
                    GroupType = seed.GroupType,
                    IsDefault = true,
                    MonthlyBudgetCap = 0.0000m,
                    IsActive = true,
                    CreatedAt = now,
                    UpdatedAt = now
                });
                codeSet.Add(seed.Code);
                addedCount++;
            }

            if (addedCount > 0)
            {
                _auditLogService?.QueueLog(
                    action: "EXPENSE_CATEGORIES_SEEDED",
                    entityName: "expense_categories",
                    entityId: tenantId.Value.ToString(),
                    oldValues: null,
                    newValues: new { AddedCount = addedCount },
                    tenantIdOverride: tenantId.Value);

                try
                {
                    await _context.SaveChangesAsync(ct);
                }
                catch (DbUpdateException ex)
                {
                    // Another replica may have inserted default categories concurrently; detach pending adds and re-read.
                    _logger.LogWarning(ex, "Concurrent default expense category seed detected for tenant {TenantId}", tenantId.Value);
                    foreach (var entry in _context.ChangeTracker.Entries<ExpenseCategory>().Where(e => e.State == EntityState.Added).ToList())
                    {
                        entry.State = EntityState.Detached;
                    }
                }
            }

            var all = await _context.ExpenseCategories
                .AsNoTracking()
                .Where(c => c.TenantId == tenantId.Value)
                .OrderBy(c => c.GroupType)
                .ThenBy(c => c.Code)
                .ThenBy(c => c.Name)
                .ToListAsync(ct);

            return ApiResponse<List<ExpenseCategoryDto>>.Ok(all.Select(MapCategoryDto).ToList());
        }
        finally
        {
            sem.Release();
        }
    }

    public async Task<ApiResponse<ExpenseCategoryDto>> CreateCategoryAsync(CreateExpenseCategoryRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return ApiResponse<ExpenseCategoryDto>.Fail("ERR_CATEGORY_NAME_REQUIRED", "EXPENSES");
        }

        var budgetCap = request.MonthlyBudgetCap ?? 0.0000m;
        if (budgetCap < 0)
        {
            return ApiResponse<ExpenseCategoryDto>.Fail("ERR_INVALID_CATEGORY_BUDGET", "EXPENSES");
        }

        var existingCodes = await _context.ExpenseCategories
            .AsNoTracking()
            .Select(c => c.Code)
            .ToListAsync();

        string generatedCode;
        if (!string.IsNullOrWhiteSpace(request.Code))
        {
            generatedCode = request.Code.Trim().ToUpperInvariant().Replace(' ', '_');
            if (existingCodes.Any(c => string.Equals(c, generatedCode, StringComparison.OrdinalIgnoreCase)))
            {
                return ApiResponse<ExpenseCategoryDto>.Fail("CATEGORY_CODE_EXISTS", "EXPENSES");
            }
        }
        else
        {
            var maxSeq = 0;
            foreach (var existingCode in existingCodes)
            {
                if (existingCode != null && existingCode.StartsWith("CAT-", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(existingCode.AsSpan(4), out var parsedSeq) && parsedSeq > maxSeq)
                {
                    maxSeq = parsedSeq;
                }
            }

            var nextSeq = Math.Max(existingCodes.Count + 1, maxSeq + 1);
            generatedCode = $"CAT-{nextSeq:D3}";
            while (existingCodes.Any(c => string.Equals(c, generatedCode, StringComparison.OrdinalIgnoreCase)))
            {
                nextSeq++;
                generatedCode = $"CAT-{nextSeq:D3}";
            }
        }

        var groupType = ExpenseGroupTypes.Normalize(request.GroupType);
        var now = DateTime.UtcNow;
        var category = new ExpenseCategory
        {
            Code = generatedCode,
            Name = request.Name.Trim(),
            GroupType = groupType,
            IsDefault = false,
            MonthlyBudgetCap = Math.Round(budgetCap, 4, MidpointRounding.AwayFromZero),
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };

        _context.ExpenseCategories.Add(category);
        await _context.SaveChangesAsync();

        return ApiResponse<ExpenseCategoryDto>.Ok(MapCategoryDto(category));
    }

    public async Task<ApiResponse<ExpenseCategoryDto>> UpdateCategoryAsync(Guid id, UpdateExpenseCategoryRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return ApiResponse<ExpenseCategoryDto>.Fail("ERR_CATEGORY_NAME_REQUIRED", "EXPENSES");
        }

        var category = await _context.ExpenseCategories.FindAsync(id);
        if (category == null)
        {
            return ApiResponse<ExpenseCategoryDto>.Fail("ERR_CATEGORY_NOT_FOUND", "EXPENSES");
        }

        var budgetCap = request.MonthlyBudgetCap ?? category.MonthlyBudgetCap;
        if (budgetCap < 0)
        {
            return ApiResponse<ExpenseCategoryDto>.Fail("ERR_INVALID_CATEGORY_BUDGET", "EXPENSES");
        }

        category.Name = request.Name.Trim();
        if (!string.IsNullOrWhiteSpace(request.GroupType))
        {
            category.GroupType = ExpenseGroupTypes.Normalize(request.GroupType);
        }
        category.MonthlyBudgetCap = Math.Round(budgetCap, 4, MidpointRounding.AwayFromZero);
        category.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        category.IsActive = request.IsActive;
        category.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();
        await InvalidateCacheSafeAsync(category.TenantId);

        return ApiResponse<ExpenseCategoryDto>.Ok(MapCategoryDto(category));
    }

    public async Task<ApiResponse<bool>> DeleteCategoryAsync(Guid id)
    {
        var category = await _context.ExpenseCategories.FindAsync(id);
        if (category == null)
        {
            return ApiResponse<bool>.Fail("ERR_CATEGORY_NOT_FOUND", "EXPENSES");
        }

        var hasRefs = await _context.ExpenseVouchers.AnyAsync(v => v.ExpenseCategoryId == id)
                      || await _context.ExpenseBudgets.AnyAsync(b => b.CategoryId == id);
        if (hasRefs)
        {
            category.IsActive = false;
            category.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            await InvalidateCacheSafeAsync(category.TenantId);
            return ApiResponse<bool>.Ok(true, new Dictionary<string, object> { ["deactivated"] = true });
        }

        _context.ExpenseCategories.Remove(category);
        await _context.SaveChangesAsync();
        await InvalidateCacheSafeAsync(category.TenantId);
        return ApiResponse<bool>.Ok(true);
    }

    public async Task<List<ExpenseBudgetStatusDto>> GetBudgetsAsync(Guid? branchId = null, CancellationToken ct = default)
    {
        var tenantId = _context.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return new List<ExpenseBudgetStatusDto>();
        }

        Guid? effectiveBranchId = branchId;
        IReadOnlyList<Guid>? allowedBranchIds = null;
        if (_branchContext != null)
        {
            var access = await _branchContext.ResolveBranchContextAsync(branchId, requireSingleBranch: false, ct: ct, allowAllBranchesMode: true);
            if (!access.Success) return new List<ExpenseBudgetStatusDto>();
            effectiveBranchId = access.EffectiveBranchId;
            allowedBranchIds = access.AllBranchesAllowed ? null : access.AllowedBranchIds;
        }

        var branchNames = await _context.Branches
            .AsNoTracking()
            .Where(b => b.TenantId == tenantId.Value)
            .ToDictionaryAsync(b => b.Id, b => b.Name, ct);

        var evaluator = new ExpenseBudgetEvaluator(_context);
        return await evaluator.EvaluateMonthBudgetsAsync(
            tenantId.Value,
            DateTime.UtcNow,
            effectiveBranchId,
            allowedBranchIds,
            branchNames,
            ct);
    }

    public async Task<ApiResponse<ExpenseBudgetStatusDto>> UpsertBudgetAsync(
        UpsertExpenseBudgetRequest request,
        string? actorName,
        CancellationToken ct = default)
    {
        var tenantId = _context.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return ApiResponse<ExpenseBudgetStatusDto>.Fail("ERR_TENANT_REQUIRED", "EXPENSES");
        }

        if (request.LimitAmount < 0m)
        {
            return ApiResponse<ExpenseBudgetStatusDto>.Fail("ERR_INVALID_CATEGORY_BUDGET", "EXPENSES");
        }

        if (request.WarningThresholdPercent <= 0m || request.WarningThresholdPercent > 100m)
        {
            return ApiResponse<ExpenseBudgetStatusDto>.Fail("ERR_EXPENSE_INVALID_BUDGET_THRESHOLD", "EXPENSES");
        }

        var category = await _context.ExpenseCategories
            .FirstOrDefaultAsync(c => c.Id == request.CategoryId && c.TenantId == tenantId.Value, ct);
        if (category == null)
        {
            return ApiResponse<ExpenseBudgetStatusDto>.Fail("ERR_EXPENSE_CATEGORY_INVALID", "EXPENSES");
        }

        string? branchName = null;
        if (request.BranchId.HasValue && request.BranchId.Value != Guid.Empty)
        {
            var branch = await _context.Branches
                .AsNoTracking()
                .FirstOrDefaultAsync(b => b.Id == request.BranchId.Value && b.TenantId == tenantId.Value && b.IsActive, ct);
            if (branch == null)
            {
                return ApiResponse<ExpenseBudgetStatusDto>.Fail("ERR_EXPENSE_INVALID_ALLOCATION", "EXPENSES");
            }
            branchName = branch.Name;
        }

        var normBranchId = request.BranchId.HasValue && request.BranchId.Value != Guid.Empty ? request.BranchId : null;
        var limit = Math.Round(request.LimitAmount, 4, MidpointRounding.AwayFromZero);
        var threshold = Math.Round(request.WarningThresholdPercent, 4, MidpointRounding.AwayFromZero);
        var now = DateTime.UtcNow;

        var existing = await _context.ExpenseBudgets
            .FirstOrDefaultAsync(b => b.TenantId == tenantId.Value
                                      && b.CategoryId == category.Id
                                      && b.BranchId == normBranchId
                                      && b.PeriodType == "Monthly", ct);

        if (existing == null)
        {
            existing = new ExpenseBudget
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId.Value,
                BranchId = normBranchId,
                CategoryId = category.Id,
                PeriodType = "Monthly",
                LimitAmount = limit,
                WarningThresholdPercent = threshold,
                CreatedAt = now,
                UpdatedAt = now
            };
            _context.ExpenseBudgets.Add(existing);
        }
        else
        {
            existing.LimitAmount = limit;
            existing.WarningThresholdPercent = threshold;
            existing.UpdatedAt = now;
        }

        if (!normBranchId.HasValue)
        {
            category.MonthlyBudgetCap = limit;
            category.UpdatedAt = now;
        }

        _auditLogService?.QueueLog(
            action: "EXPENSE_BUDGET_UPDATED",
            entityName: "expense_budgets",
            entityId: existing.Id.ToString(),
            oldValues: null,
            newValues: new { category.Code, BranchId = normBranchId, LimitAmount = limit, WarningThresholdPercent = threshold },
            tenantIdOverride: tenantId.Value,
            userIdOverride: actorName,
            usernameOverride: actorName);

        await _context.SaveChangesAsync(ct);
        await InvalidateCacheSafeAsync(tenantId.Value, ct);

        var branchMap = normBranchId.HasValue && branchName != null
            ? new Dictionary<Guid, string> { [normBranchId.Value] = branchName }
            : new Dictionary<Guid, string>();
        var evaluated = await new ExpenseBudgetEvaluator(_context).EvaluateMonthBudgetsAsync(
            tenantId.Value,
            now,
            normBranchId,
            null,
            branchMap,
            ct);

        var match = evaluated.FirstOrDefault(e => e.CategoryId == category.Id && e.BranchId == normBranchId)
            ?? new ExpenseBudgetStatusDto(
                category.Id,
                category.Code,
                category.Name,
                ExpenseGroupTypes.Normalize(category.GroupType),
                normBranchId,
                branchName,
                limit,
                threshold,
                0m,
                0m,
                false,
                false);

        return ApiResponse<ExpenseBudgetStatusDto>.Ok(match);
    }

    public async Task<List<ExpenseVoucherDto>> GetVouchersAsync(
        DateTime? fromDate,
        DateTime? toDate,
        Guid? categoryId,
        string? status,
        string? groupType = null,
        Guid? branchId = null,
        string? budgetStatus = null)
    {
        var query = _context.ExpenseVouchers
            .Include(v => v.ExpenseCategory)
            .Include(v => v.CashBox)
            .Include(v => v.Allocations)
            .AsNoTracking()
            .AsQueryable();

        if (_branchContext != null)
        {
            var branchAccess = await _branchContext.ResolveBranchContextAsync(branchId, requireSingleBranch: false, allowAllBranchesMode: true);
            if (!branchAccess.Success)
            {
                return new List<ExpenseVoucherDto>();
            }

            if (branchAccess.EffectiveBranchId.HasValue)
            {
                var eff = branchAccess.EffectiveBranchId.Value;
                query = query.Where(v =>
                    v.BranchId == eff ||
                    v.Allocations.Any(a => a.BranchId == eff) ||
                    (v.BranchId == null && v.Allocations.Count == 0 && v.CashBox != null && v.CashBox.BranchId == eff));
            }
            else if (!branchAccess.AllBranchesAllowed)
            {
                var allowed = branchAccess.AllowedBranchIds;
                query = query.Where(v =>
                    (v.BranchId.HasValue && allowed.Contains(v.BranchId.Value)) ||
                    v.Allocations.Any(a => allowed.Contains(a.BranchId)) ||
                    (v.BranchId == null && v.Allocations.Count == 0 && v.CashBox != null && v.CashBox.BranchId.HasValue && allowed.Contains(v.CashBox.BranchId.Value)));
            }
        }

        if (fromDate.HasValue)
        {
            var f = fromDate.Value.Kind switch
            {
                DateTimeKind.Utc => fromDate.Value,
                DateTimeKind.Local => fromDate.Value.ToUniversalTime(),
                _ => DateTime.SpecifyKind(fromDate.Value, DateTimeKind.Utc)
            };
            query = query.Where(v => v.VoucherDate >= f);
        }

        if (toDate.HasValue)
        {
            var t = toDate.Value.Kind switch
            {
                DateTimeKind.Utc => toDate.Value,
                DateTimeKind.Local => toDate.Value.ToUniversalTime(),
                _ => DateTime.SpecifyKind(toDate.Value, DateTimeKind.Utc)
            };
            query = query.Where(v => v.VoucherDate <= t);
        }

        if (categoryId.HasValue)
        {
            query = query.Where(v => v.ExpenseCategoryId == categoryId.Value);
        }

        if (!string.IsNullOrWhiteSpace(groupType) && !string.Equals(groupType, "ALL", StringComparison.OrdinalIgnoreCase))
        {
            var normGroup = ExpenseGroupTypes.Normalize(groupType);
            query = query.Where(v => v.ExpenseCategory != null && v.ExpenseCategory.GroupType == normGroup);
        }

        if (!string.IsNullOrWhiteSpace(status) && !string.Equals(status, "ALL", StringComparison.OrdinalIgnoreCase))
        {
            var s = status.Trim().ToUpperInvariant();
            if (s == "REVERSED")
            {
                query = query.Where(v => v.Status == "REVERSED" || v.Status == "VOIDED");
            }
            else if (s == "POSTED" || s == "APPROVED")
            {
                query = query.Where(v => v.Status == "APPROVED" || v.Status == "POSTED");
            }
            else
            {
                query = query.Where(v => v.Status == s);
            }
        }

        var rows = await query
            .OrderByDescending(v => v.VoucherDate)
            .ThenByDescending(v => v.CreatedAt)
            .Take(400)
            .ToListAsync();

        var tenantId = _context.CurrentTenantId ?? Guid.Empty;
        var branchNames = tenantId != Guid.Empty
            ? await _context.Branches.AsNoTracking().Where(b => b.TenantId == tenantId).ToDictionaryAsync(b => b.Id, b => b.Name)
            : new Dictionary<Guid, string>();

        var budgetMap = new Dictionary<Guid, ExpenseBudgetStatusDto>();
        if (tenantId != Guid.Empty)
        {
            var statuses = await new ExpenseBudgetEvaluator(_context).EvaluateMonthBudgetsAsync(
                tenantId,
                DateTime.UtcNow,
                branchId,
                null,
                branchNames);
            foreach (var st in statuses)
            {
                if (!budgetMap.ContainsKey(st.CategoryId) || st.BranchId == branchId)
                {
                    budgetMap[st.CategoryId] = st;
                }
            }
        }

        var mapped = rows.Select(v =>
        {
            ExpenseBudgetStatusDto? alert = null;
            if (v.ExpenseCategoryId.HasValue && budgetMap.TryGetValue(v.ExpenseCategoryId.Value, out var bStatus))
            {
                alert = bStatus;
            }
            return MapVoucherDto(v, branchNames, alert);
        }).ToList();

        if (!string.IsNullOrWhiteSpace(budgetStatus) && !string.Equals(budgetStatus, "ALL", StringComparison.OrdinalIgnoreCase))
        {
            var normFilter = budgetStatus.Trim().ToUpperInvariant();
            mapped = normFilter switch
            {
                "EXCEEDED" => mapped.Where(m => m.BudgetAlert?.IsExceeded == true).ToList(),
                "WARNING" => mapped.Where(m => m.BudgetAlert?.IsWarning == true).ToList(),
                "WITHIN" => mapped.Where(m => m.BudgetAlert == null || (!m.BudgetAlert.IsWarning && !m.BudgetAlert.IsExceeded)).ToList(),
                _ => mapped
            };
        }

        return mapped;
    }

    public async Task<ExpenseVoucherDto?> GetVoucherByIdAsync(Guid id)
    {
        var v = await _context.ExpenseVouchers
            .Include(x => x.ExpenseCategory)
            .Include(x => x.CashBox)
            .Include(x => x.Allocations)
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id);

        if (v == null) return null;

        if (_branchContext != null)
        {
            var targetBranch = v.BranchId ?? v.CashBox?.BranchId ?? v.Allocations.FirstOrDefault()?.BranchId;
            var branchAccess = await _branchContext.ResolveBranchContextAsync(targetBranch, requireSingleBranch: false, allowAllBranchesMode: true);
            if (!branchAccess.Success)
            {
                return null;
            }
        }

        var tenantId = v.TenantId ?? _context.CurrentTenantId ?? Guid.Empty;
        var branchNames = tenantId != Guid.Empty
            ? await _context.Branches.AsNoTracking().Where(b => b.TenantId == tenantId).ToDictionaryAsync(b => b.Id, b => b.Name)
            : new Dictionary<Guid, string>();

        return MapVoucherDto(v, branchNames, null);
    }

    public async Task<ApiResponse<ExpenseVoucherDto>> CreateVoucherAsync(CreateExpenseVoucherRequest request, string? createdBy)
    {
        if (request.Amount <= 0m)
        {
            return ApiResponse<ExpenseVoucherDto>.Fail("ERR_INVALID_EXPENSE_AMOUNT", "EXPENSES");
        }

        var tenantId = _context.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return ApiResponse<ExpenseVoucherDto>.Fail("ERR_TENANT_REQUIRED", "EXPENSES");
        }

        var voucherDateUtc = NormalizeAndValidateVoucherDate(request.ExpenseDate, out var periodError);
        if (periodError != null)
        {
            return ApiResponse<ExpenseVoucherDto>.Fail(periodError, "EXPENSES");
        }

        ExpenseCategory? category = null;
        if (request.ExpenseCategoryId.HasValue && request.ExpenseCategoryId.Value != Guid.Empty)
        {
            category = await _context.ExpenseCategories.FindAsync(request.ExpenseCategoryId.Value);
            if (category == null || !category.IsActive)
            {
                return ApiResponse<ExpenseVoucherDto>.Fail("ERR_EXPENSE_CATEGORY_INVALID", "EXPENSES");
            }
        }

        var paymentSource = ResolvePaymentSource(request.PaymentSource, request.PaymentMethod);
        var hasMultiBranchAllocations = request.Allocations != null && request.Allocations.Count > 0;
        var roundedAmount = Math.Round(request.Amount, 4, MidpointRounding.AwayFromZero);

        // Validate multi-branch allocations before writing
        List<(Guid BranchId, string BranchName, decimal Amount, decimal Percentage)> resolvedAllocations = new();
        if (hasMultiBranchAllocations)
        {
            var allocValidation = await ResolveAndValidateAllocationsAsync(tenantId.Value, roundedAmount, request.Allocations!);
            if (!allocValidation.Success)
            {
                return ApiResponse<ExpenseVoucherDto>.Fail(allocValidation.ErrorCode!, "EXPENSES");
            }
            resolvedAllocations = allocValidation.Items;
        }

        Guid? resolvedBranchId = request.BranchId.HasValue && request.BranchId.Value != Guid.Empty ? request.BranchId : null;
        if (!hasMultiBranchAllocations && _branchContext != null)
        {
            var branchAccess = await _branchContext.ResolveBranchContextAsync(resolvedBranchId, requireSingleBranch: true);
            if (!branchAccess.Success || !branchAccess.EffectiveBranchId.HasValue)
            {
                return ApiResponse<ExpenseVoucherDto>.Fail(branchAccess.ErrorCode ?? "ERR_BRANCH_REQUIRED", branchAccess.Domain ?? "BRANCH");
            }
            resolvedBranchId = branchAccess.EffectiveBranchId.Value;

            if (ExpensePaymentSources.RequiresCashBox(paymentSource) && request.CashBoxId.HasValue && request.CashBoxId.Value != Guid.Empty)
            {
                var boxBranchId = await _context.CashBoxes
                    .AsNoTracking()
                    .Where(cb => cb.Id == request.CashBoxId.Value && cb.IsActive)
                    .Select(cb => cb.BranchId)
                    .FirstOrDefaultAsync();
                if (boxBranchId.HasValue && boxBranchId.Value != resolvedBranchId.Value)
                {
                    return ApiResponse<ExpenseVoucherDto>.Fail("ERR_BRANCH_ACCESS_DENIED", "BRANCH");
                }
            }
        }
        else if (hasMultiBranchAllocations && resolvedAllocations.Count == 1)
        {
            resolvedBranchId = resolvedAllocations[0].BranchId;
        }

        var exchangeRate = request.ExchangeRate > 0m ? Math.Round(request.ExchangeRate, 4, MidpointRounding.AwayFromZero) : 1.0000m;
        var baseAmount = Math.Round(roundedAmount * exchangeRate, 4, MidpointRounding.AwayFromZero);
        var voucherNumber = await _sequenceGenerator.NextCodeAsync(tenantId.Value, SequenceEntityType.PaymentVoucher);
        var nowUtc = DateTime.UtcNow;

        var voucher = new ExpenseVoucher
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId.Value,
            BranchId = hasMultiBranchAllocations && resolvedAllocations.Count > 1 ? null : resolvedBranchId,
            VoucherNumber = voucherNumber,
            VoucherDate = voucherDateUtc,
            ExpenseCategoryId = category?.Id,
            CashBoxId = ExpensePaymentSources.RequiresCashBox(paymentSource) ? request.CashBoxId : null,
            Amount = roundedAmount,
            Currency = string.IsNullOrWhiteSpace(request.Currency) ? "IQD" : request.Currency.Trim().ToUpperInvariant(),
            ExchangeRate = exchangeRate,
            BaseCurrencyAmount = baseAmount,
            PaymentMethod = MapPaymentMethodFromSource(paymentSource, request.PaymentMethod),
            PaymentSource = paymentSource,
            ShiftId = string.IsNullOrWhiteSpace(request.ShiftId) ? null : request.ShiftId.Trim(),
            LinkedReferenceType = string.IsNullOrWhiteSpace(request.LinkedReferenceType) ? null : request.LinkedReferenceType.Trim().ToUpperInvariant(),
            LinkedReferenceId = request.LinkedReferenceId,
            BeneficiaryName = request.BeneficiaryName?.Trim(),
            Status = ExpenseVoucherStatuses.Draft,
            Notes = request.Notes?.Trim(),
            ReceiptReference = request.ReceiptReference?.Trim(),
            CreatedBy = createdBy ?? "System",
            CreatedAt = nowUtc,
            UpdatedAt = nowUtc
        };

        foreach (var alloc in resolvedAllocations)
        {
            voucher.Allocations.Add(new ExpenseAllocation
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId.Value,
                ExpenseId = voucher.Id,
                BranchId = alloc.BranchId,
                AllocatedAmount = alloc.Amount,
                AllocationPercentage = alloc.Percentage,
                CreatedAt = nowUtc
            });
        }

        _context.ExpenseVouchers.Add(voucher);
        await _context.SaveChangesAsync();

        if (request.AutoApprove)
        {
            return await ApproveVoucherAsync(
                voucher.Id,
                new ApproveExpenseVoucherRequest(voucher.CashBoxId, request.Notes, paymentSource, voucher.ShiftId),
                createdBy);
        }

        var branchMap = resolvedAllocations.ToDictionary(a => a.BranchId, a => a.BranchName);
        return ApiResponse<ExpenseVoucherDto>.Ok(MapVoucherDto(voucher, branchMap, null));
    }

    public async Task<ApiResponse<ExpenseVoucherDto>> UpdateVoucherAsync(Guid id, UpdateExpenseVoucherRequest request, string? updatedBy)
    {
        if (request.Amount <= 0m)
        {
            return ApiResponse<ExpenseVoucherDto>.Fail("ERR_INVALID_EXPENSE_AMOUNT", "EXPENSES");
        }

        var voucher = await _context.ExpenseVouchers
            .Include(v => v.ExpenseCategory)
            .Include(v => v.CashBox)
            .Include(v => v.Allocations)
            .FirstOrDefaultAsync(v => v.Id == id);

        if (voucher == null)
        {
            return ApiResponse<ExpenseVoucherDto>.Fail("ERR_VOUCHER_NOT_FOUND", "EXPENSES");
        }

        if (voucher.Status != ExpenseVoucherStatuses.Draft)
        {
            return ApiResponse<ExpenseVoucherDto>.Fail("ERR_VOUCHER_NOT_IN_DRAFT", "EXPENSES");
        }

        var voucherDateUtc = NormalizeAndValidateVoucherDate(request.ExpenseDate, out var periodError);
        if (periodError != null)
        {
            return ApiResponse<ExpenseVoucherDto>.Fail(periodError, "EXPENSES");
        }

        ExpenseCategory? category = null;
        if (request.ExpenseCategoryId.HasValue && request.ExpenseCategoryId.Value != Guid.Empty)
        {
            category = await _context.ExpenseCategories.FindAsync(request.ExpenseCategoryId.Value);
            if (category == null || !category.IsActive)
            {
                return ApiResponse<ExpenseVoucherDto>.Fail("ERR_EXPENSE_CATEGORY_INVALID", "EXPENSES");
            }
        }

        var paymentSource = ResolvePaymentSource(request.PaymentSource, request.PaymentMethod);
        var roundedAmount = Math.Round(request.Amount, 4, MidpointRounding.AwayFromZero);
        var exchangeRate = request.ExchangeRate > 0m ? Math.Round(request.ExchangeRate, 4, MidpointRounding.AwayFromZero) : 1.0000m;

        var tenantId = voucher.TenantId ?? _context.CurrentTenantId ?? Guid.Empty;
        if (request.Allocations != null)
        {
            if (voucher.Allocations.Count > 0)
            {
                _context.ExpenseAllocations.RemoveRange(voucher.Allocations);
            }
            if (request.Allocations.Count > 0)
            {
                var allocValidation = await ResolveAndValidateAllocationsAsync(tenantId, roundedAmount, request.Allocations);
                if (!allocValidation.Success)
                {
                    return ApiResponse<ExpenseVoucherDto>.Fail(allocValidation.ErrorCode!, "EXPENSES");
                }
                foreach (var alloc in allocValidation.Items)
                {
                    _context.ExpenseAllocations.Add(new ExpenseAllocation
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        ExpenseId = voucher.Id,
                        BranchId = alloc.BranchId,
                        AllocatedAmount = alloc.Amount,
                        AllocationPercentage = alloc.Percentage,
                        CreatedAt = DateTime.UtcNow
                    });
                }
                voucher.BranchId = allocValidation.Items.Count > 1 ? null : allocValidation.Items[0].BranchId;
            }
            else if (request.BranchId.HasValue)
            {
                voucher.BranchId = request.BranchId;
            }
        }

        voucher.VoucherDate = request.ExpenseDate.HasValue ? voucherDateUtc : voucher.VoucherDate;
        voucher.ExpenseCategoryId = category?.Id;
        voucher.CashBoxId = ExpensePaymentSources.RequiresCashBox(paymentSource) ? request.CashBoxId : null;
        voucher.Amount = roundedAmount;
        voucher.Currency = string.IsNullOrWhiteSpace(request.Currency) ? "IQD" : request.Currency.Trim().ToUpperInvariant();
        voucher.ExchangeRate = exchangeRate;
        voucher.BaseCurrencyAmount = Math.Round(roundedAmount * exchangeRate, 4, MidpointRounding.AwayFromZero);
        voucher.PaymentMethod = MapPaymentMethodFromSource(paymentSource, request.PaymentMethod);
        voucher.PaymentSource = paymentSource;
        voucher.ShiftId = string.IsNullOrWhiteSpace(request.ShiftId) ? null : request.ShiftId.Trim();
        voucher.BeneficiaryName = request.BeneficiaryName?.Trim();
        voucher.Notes = request.Notes?.Trim();
        voucher.ReceiptReference = request.ReceiptReference?.Trim();
        voucher.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        var branchMap = tenantId != Guid.Empty
            ? await _context.Branches.AsNoTracking().Where(b => b.TenantId == tenantId).ToDictionaryAsync(b => b.Id, b => b.Name)
            : new Dictionary<Guid, string>();

        return ApiResponse<ExpenseVoucherDto>.Ok(MapVoucherDto(voucher, branchMap, null));
    }

    public async Task<ApiResponse<ExpenseVoucherDto>> ApproveVoucherAsync(Guid id, ApproveExpenseVoucherRequest request, string? approvedBy)
    {
        var preload = await _context.ExpenseVouchers
            .Include(v => v.ExpenseCategory)
            .Include(v => v.Allocations)
            .FirstOrDefaultAsync(v => v.Id == id);

        if (preload == null)
        {
            return ApiResponse<ExpenseVoucherDto>.Fail("ERR_VOUCHER_NOT_FOUND", "EXPENSES");
        }

        if (ExpenseVoucherStatuses.IsPosted(preload.Status))
        {
            return ApiResponse<ExpenseVoucherDto>.Fail("ERR_VOUCHER_ALREADY_APPROVED", "EXPENSES");
        }

        if (preload.Status != ExpenseVoucherStatuses.Draft)
        {
            return ApiResponse<ExpenseVoucherDto>.Fail("ERR_VOUCHER_CANNOT_BE_APPROVED", "EXPENSES");
        }

        var tenantId = preload.TenantId ?? _context.CurrentTenantId ?? Guid.Empty;
        if (tenantId == Guid.Empty)
        {
            return ApiResponse<ExpenseVoucherDto>.Fail("ERR_TENANT_REQUIRED", "EXPENSES");
        }

        var paymentSource = ExpensePaymentSources.Normalize(request.PaymentSource ?? preload.PaymentSource);
        var cashBoxId = request.CashBoxId ?? preload.CashBoxId;
        var shiftRef = !string.IsNullOrWhiteSpace(request.ShiftId) ? request.ShiftId.Trim() : preload.ShiftId;
        var hasMultiBranchAllocs = preload.Allocations.Count > 1;

        // Enforce active open shift when paying directly out of POS CashDrawer
        if (paymentSource == ExpensePaymentSources.CashDrawer)
        {
            var shiftBranchScope = preload.BranchId ?? preload.Allocations.FirstOrDefault()?.BranchId;
            var shiftOpen = await VerifyCashDrawerShiftOpenAsync(tenantId, shiftBranchScope, shiftRef);
            if (!shiftOpen)
            {
                return ApiResponse<ExpenseVoucherDto>.Fail("ERR_EXPENSE_DRAWER_CLOSED", "EXPENSES");
            }
        }

        // Acquire Redis distributed locks before mutating treasury/voucher
        var voucherLockKey = $"lock:expense:{tenantId:N}:{id:N}";
        var (vLockOk, releaseVoucherLock) = await AcquireRedisLockAsync(voucherLockKey);
        if (!vLockOk)
        {
            return ApiResponse<ExpenseVoucherDto>.Fail("ERR_CONCURRENCY_LOCK_TIMEOUT", "EXPENSES");
        }

        Func<Task> releaseCashLock = () => Task.CompletedTask;
        try
        {
            if (ExpensePaymentSources.RequiresCashBox(paymentSource) && cashBoxId.HasValue && cashBoxId.Value != Guid.Empty)
            {
                var cashLockKey = $"lock:treasury:{tenantId:N}:{cashBoxId.Value:N}";
                var (cLockOk, rel) = await AcquireRedisLockAsync(cashLockKey);
                if (!cLockOk)
                {
                    return ApiResponse<ExpenseVoucherDto>.Fail("ERR_CONCURRENCY_LOCK_TIMEOUT", "EXPENSES");
                }
                releaseCashLock = rel;
            }

            await using var transaction = await _context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            try
            {
                var voucher = await _context.ExpenseVouchers
                    .Include(v => v.ExpenseCategory)
                    .Include(v => v.Allocations)
                    .FirstOrDefaultAsync(v => v.Id == id);

                if (voucher == null)
                {
                    await transaction.RollbackAsync();
                    return ApiResponse<ExpenseVoucherDto>.Fail("ERR_VOUCHER_NOT_FOUND", "EXPENSES");
                }

                if (ExpenseVoucherStatuses.IsPosted(voucher.Status))
                {
                    await transaction.RollbackAsync();
                    return ApiResponse<ExpenseVoucherDto>.Fail("ERR_VOUCHER_ALREADY_APPROVED", "EXPENSES");
                }

                if (voucher.Status != ExpenseVoucherStatuses.Draft)
                {
                    await transaction.RollbackAsync();
                    return ApiResponse<ExpenseVoucherDto>.Fail("ERR_VOUCHER_CANNOT_BE_APPROVED", "EXPENSES");
                }

                var voucherCurrency = (voucher.Currency ?? "IQD").Trim().ToUpperInvariant();
                Guid? effectiveBranchId = voucher.BranchId;
                if (!hasMultiBranchAllocs && _branchContext != null)
                {
                    var branchAccess = await _branchContext.ResolveBranchContextAsync(voucher.BranchId, requireSingleBranch: true);
                    if (!branchAccess.Success || !branchAccess.EffectiveBranchId.HasValue)
                    {
                        await transaction.RollbackAsync();
                        return ApiResponse<ExpenseVoucherDto>.Fail(branchAccess.ErrorCode ?? "ERR_BRANCH_REQUIRED", branchAccess.Domain ?? "BRANCH");
                    }
                    effectiveBranchId = branchAccess.EffectiveBranchId.Value;
                    voucher.BranchId ??= effectiveBranchId;
                }

                CashBox? cashBox = null;
                decimal? previousCashBoxBalance = null;
                if (ExpensePaymentSources.RequiresCashBox(paymentSource))
                {
                    if (cashBoxId.HasValue && cashBoxId.Value != Guid.Empty)
                    {
                        cashBox = await _context.CashBoxes
                            .FromSqlInterpolated($@"SELECT * FROM cash_boxes WHERE id = {cashBoxId.Value} AND tenant_id = {tenantId} AND is_active = true FOR UPDATE")
                            .SingleOrDefaultAsync();

                        if (cashBox != null && !hasMultiBranchAllocs && effectiveBranchId.HasValue && cashBox.BranchId.HasValue && cashBox.BranchId.Value != effectiveBranchId.Value)
                        {
                            await transaction.RollbackAsync();
                            return ApiResponse<ExpenseVoucherDto>.Fail("ERR_BRANCH_ACCESS_DENIED", "BRANCH");
                        }
                    }
                    else
                    {
                        var defaultBoxId = await _context.CashBoxes
                            .Where(cb => cb.IsActive &&
                                         cb.TenantId == tenantId &&
                                         (!effectiveBranchId.HasValue || cb.BranchId == effectiveBranchId.Value))
                            .OrderByDescending(cb => cb.Currency.ToUpper() == voucherCurrency)
                            .ThenByDescending(cb => paymentSource == ExpensePaymentSources.BankAccount
                                ? cb.AccountType == "Bank"
                                : paymentSource == ExpensePaymentSources.EWallet
                                    ? cb.AccountType == "DigitalWallet"
                                    : cb.AccountType == "Cashbox")
                            .ThenByDescending(cb => cb.IsDefaultPos)
                            .ThenBy(cb => cb.Code)
                            .Select(cb => (Guid?)cb.Id)
                            .FirstOrDefaultAsync();

                        if (defaultBoxId.HasValue)
                        {
                            cashBox = await _context.CashBoxes
                                .FromSqlInterpolated($@"SELECT * FROM cash_boxes WHERE id = {defaultBoxId.Value} AND tenant_id = {tenantId} FOR UPDATE")
                                .SingleOrDefaultAsync();
                        }
                    }

                    if (cashBox == null)
                    {
                        await transaction.RollbackAsync();
                        return ApiResponse<ExpenseVoucherDto>.Fail("ERR_EXPENSE_ACCOUNT_NOT_FOUND", "EXPENSES");
                    }

                    var boxCurrency = (cashBox.Currency ?? "IQD").Trim().ToUpperInvariant();
                    if (boxCurrency != voucherCurrency)
                    {
                        await transaction.RollbackAsync();
                        return ApiResponse<ExpenseVoucherDto>.Fail("ERR_CURRENCY_MISMATCH", "EXPENSES");
                    }

                    if (cashBox.CurrentBalance < voucher.Amount)
                    {
                        await transaction.RollbackAsync();
                        return ApiResponse<ExpenseVoucherDto>.Fail("ERR_INSUFFICIENT_TREASURY_BALANCE", "EXPENSES");
                    }

                    previousCashBoxBalance = cashBox.CurrentBalance;
                    cashBox.CurrentBalance = Math.Round(cashBox.CurrentBalance - voucher.Amount, 4, MidpointRounding.AwayFromZero);
                    cashBox.UpdatedAt = DateTime.UtcNow;

                    _context.TreasuryTransactions.Add(new TreasuryTransaction
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        BranchId = voucher.BranchId ?? cashBox.BranchId,
                        CashBoxId = cashBox.Id,
                        ExpenseVoucherId = voucher.Id,
                        TransactionType = "PAYMENT",
                        Amount = voucher.Amount,
                        BalanceAfter = cashBox.CurrentBalance,
                        ReferenceNumber = voucher.VoucherNumber,
                        Notes = voucher.BeneficiaryName ?? voucher.Notes,
                        CreatedBy = approvedBy ?? "Manager",
                        CreatedAt = DateTimeOffset.UtcNow
                    });
                }

                voucher.CashBoxId = cashBox?.Id;
                voucher.PaymentSource = paymentSource;
                voucher.ShiftId = shiftRef;
                voucher.Status = ExpenseVoucherStatuses.Approved;
                voucher.ApprovedBy = approvedBy ?? "Manager";
                voucher.ApprovedAt = DateTime.UtcNow;
                if (!string.IsNullOrWhiteSpace(request.Notes))
                {
                    voucher.Notes = $"{voucher.Notes} | {request.Notes}".Trim(' ', '|');
                }
                voucher.UpdatedAt = DateTime.UtcNow;

                _context.AuditLogs.Add(new AuditLog
                {
                    TenantId = tenantId,
                    UserId = approvedBy ?? "Manager",
                    Username = approvedBy ?? "Manager",
                    Action = "APPROVE",
                    EntityName = "expense_vouchers",
                    EntityId = voucher.Id.ToString(),
                    OldValues = JsonSerializer.Serialize(new { status = "DRAFT", cashBoxBalance = previousCashBoxBalance }),
                    NewValues = JsonSerializer.Serialize(new
                    {
                        status = "APPROVED",
                        voucherNumber = voucher.VoucherNumber,
                        paymentSource,
                        shiftId = shiftRef,
                        cashBoxName = cashBox?.Name,
                        amount = voucher.Amount,
                        currency = voucherCurrency,
                        cashBoxBalance = cashBox?.CurrentBalance,
                        allocationsCount = voucher.Allocations.Count,
                        beneficiaryName = voucher.BeneficiaryName,
                        notes = voucher.Notes
                    }),
                    Timestamp = DateTimeOffset.UtcNow
                });

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                await InvalidateCacheSafeAsync(tenantId);
                if (_realtimePublisher != null)
                {
                    await _realtimePublisher.PublishTenantEventAsync(tenantId, RealtimeEventTypes.InvoiceOrTreasuryUpdated, voucher.Id.ToString());
                }

                var branchNames = await _context.Branches.AsNoTracking().Where(b => b.TenantId == tenantId).ToDictionaryAsync(b => b.Id, b => b.Name);
                ExpenseBudgetStatusDto? budgetAlert = null;
                if (voucher.ExpenseCategoryId.HasValue)
                {
                    var statuses = await new ExpenseBudgetEvaluator(_context).EvaluateMonthBudgetsAsync(
                        tenantId,
                        voucher.VoucherDate,
                        voucher.BranchId,
                        null,
                        branchNames);
                    budgetAlert = statuses.FirstOrDefault(s => s.CategoryId == voucher.ExpenseCategoryId.Value && s.BranchId == voucher.BranchId)
                        ?? statuses.FirstOrDefault(s => s.CategoryId == voucher.ExpenseCategoryId.Value);
                }

                return ApiResponse<ExpenseVoucherDto>.Ok(MapVoucherDto(voucher, branchNames, budgetAlert));
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                _logger.LogError(ex, "Failed to approve expense voucher {VoucherId}", id);
                return ApiResponse<ExpenseVoucherDto>.Fail("ERR_EXPENSE_APPROVAL_FAILED", "EXPENSES");
            }
        }
        finally
        {
            await releaseCashLock();
            await releaseVoucherLock();
        }
    }

    public async Task<ApiResponse<ExpenseVoucherDto>> RejectVoucherAsync(Guid id, string? rejectedBy, string? reason)
    {
        var voucher = await _context.ExpenseVouchers
            .Include(v => v.ExpenseCategory)
            .Include(v => v.CashBox)
            .Include(v => v.Allocations)
            .FirstOrDefaultAsync(v => v.Id == id);

        if (voucher == null)
        {
            return ApiResponse<ExpenseVoucherDto>.Fail("ERR_VOUCHER_NOT_FOUND", "EXPENSES");
        }

        if (voucher.Status != ExpenseVoucherStatuses.Draft)
        {
            return ApiResponse<ExpenseVoucherDto>.Fail("ERR_VOUCHER_NOT_IN_DRAFT", "EXPENSES");
        }

        voucher.Status = ExpenseVoucherStatuses.Rejected;
        voucher.ApprovedBy = rejectedBy ?? "Supervisor";
        voucher.ApprovedAt = DateTime.UtcNow;
        if (!string.IsNullOrWhiteSpace(reason))
        {
            voucher.Notes = $"{voucher.Notes} | {reason}".Trim(' ', '|');
        }
        voucher.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        var tenantId = voucher.TenantId ?? _context.CurrentTenantId ?? Guid.Empty;
        var branchNames = tenantId != Guid.Empty
            ? await _context.Branches.AsNoTracking().Where(b => b.TenantId == tenantId).ToDictionaryAsync(b => b.Id, b => b.Name)
            : new Dictionary<Guid, string>();

        return ApiResponse<ExpenseVoucherDto>.Ok(MapVoucherDto(voucher, branchNames, null));
    }

    public async Task<ApiResponse<ExpenseVoucherDto>> VoidVoucherAsync(Guid id, string? voidedBy, string? reason)
    {
        var trimmedReason = (reason ?? string.Empty).Trim();
        if (trimmedReason.Length < 3)
        {
            return ApiResponse<ExpenseVoucherDto>.Fail("ERR_REVERSAL_REASON_REQUIRED", "EXPENSES");
        }

        var preload = await _context.ExpenseVouchers.AsNoTracking().FirstOrDefaultAsync(v => v.Id == id);
        if (preload == null)
        {
            return ApiResponse<ExpenseVoucherDto>.Fail("ERR_VOUCHER_NOT_FOUND", "EXPENSES");
        }

        if (ExpenseVoucherStatuses.IsReversedOrVoided(preload.Status) || preload.Status == ExpenseVoucherStatuses.Reversal)
        {
            return ApiResponse<ExpenseVoucherDto>.Fail("ERR_EXPENSE_ALREADY_REVERSED", "EXPENSES");
        }

        var tenantId = preload.TenantId ?? _context.CurrentTenantId ?? Guid.Empty;
        if (tenantId == Guid.Empty)
        {
            return ApiResponse<ExpenseVoucherDto>.Fail("ERR_TENANT_REQUIRED", "EXPENSES");
        }

        NormalizeAndValidateVoucherDate(preload.VoucherDate, out var periodError);
        if (periodError != null)
        {
            return ApiResponse<ExpenseVoucherDto>.Fail(periodError, "EXPENSES");
        }

        var reversalLockKey = $"lock:expense-reversal:{tenantId:N}:{id:N}";
        var (revLockOk, releaseRevLock) = await AcquireRedisLockAsync(reversalLockKey);
        if (!revLockOk)
        {
            return ApiResponse<ExpenseVoucherDto>.Fail("ERR_CONCURRENCY_LOCK_TIMEOUT", "EXPENSES");
        }

        Func<Task> releaseCashLock = () => Task.CompletedTask;
        try
        {
            if (preload.CashBoxId.HasValue && preload.CashBoxId.Value != Guid.Empty)
            {
                var cashLockKey = $"lock:treasury:{tenantId:N}:{preload.CashBoxId.Value:N}";
                var (cLockOk, rel) = await AcquireRedisLockAsync(cashLockKey);
                if (!cLockOk)
                {
                    return ApiResponse<ExpenseVoucherDto>.Fail("ERR_CONCURRENCY_LOCK_TIMEOUT", "EXPENSES");
                }
                releaseCashLock = rel;
            }

            await using var transaction = await _context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            try
            {
                var voucher = await _context.ExpenseVouchers
                    .Include(v => v.ExpenseCategory)
                    .Include(v => v.CashBox)
                    .Include(v => v.Allocations)
                    .FirstOrDefaultAsync(v => v.Id == id);

                if (voucher == null)
                {
                    await transaction.RollbackAsync();
                    return ApiResponse<ExpenseVoucherDto>.Fail("ERR_VOUCHER_NOT_FOUND", "EXPENSES");
                }

                if (ExpenseVoucherStatuses.IsReversedOrVoided(voucher.Status) || voucher.Status == ExpenseVoucherStatuses.Reversal)
                {
                    await transaction.RollbackAsync();
                    return ApiResponse<ExpenseVoucherDto>.Fail("ERR_EXPENSE_ALREADY_REVERSED", "EXPENSES");
                }

                var previousStatus = voucher.Status;
                decimal? refundedAmount = null;
                decimal? updatedBalance = null;

                var recordedPayment = await _context.TreasuryTransactions
                    .FirstOrDefaultAsync(t => t.ExpenseVoucherId == voucher.Id && t.TransactionType == "PAYMENT");

                var alreadyRefunded = await _context.TreasuryTransactions
                    .AnyAsync(t => t.ExpenseVoucherId == voucher.Id && t.TransactionType == "REFUND");

                if (!alreadyRefunded && ExpenseVoucherStatuses.IsPosted(previousStatus) && voucher.CashBoxId.HasValue)
                {
                    var hasAuditDeduction = recordedPayment != null || await _context.AuditLogs.AnyAsync(a =>
                        a.EntityId == voucher.Id.ToString() && a.Action == "APPROVE");

                    if (hasAuditDeduction)
                    {
                        var cashBox = await _context.CashBoxes
                            .FromSqlInterpolated($@"SELECT * FROM cash_boxes WHERE id = {voucher.CashBoxId.Value} AND tenant_id = {tenantId} FOR UPDATE")
                            .SingleOrDefaultAsync();

                        if (cashBox != null)
                        {
                            var amountToRefund = recordedPayment?.Amount ?? voucher.Amount;
                            cashBox.CurrentBalance = Math.Round(cashBox.CurrentBalance + amountToRefund, 4, MidpointRounding.AwayFromZero);
                            cashBox.UpdatedAt = DateTime.UtcNow;
                            refundedAmount = amountToRefund;
                            updatedBalance = cashBox.CurrentBalance;

                            _context.TreasuryTransactions.Add(new TreasuryTransaction
                            {
                                Id = Guid.NewGuid(),
                                TenantId = tenantId,
                                BranchId = voucher.BranchId ?? cashBox.BranchId,
                                CashBoxId = cashBox.Id,
                                ExpenseVoucherId = voucher.Id,
                                TransactionType = "REFUND",
                                Amount = amountToRefund,
                                BalanceAfter = cashBox.CurrentBalance,
                                ReferenceNumber = voucher.VoucherNumber,
                                Notes = trimmedReason,
                                CreatedBy = voidedBy ?? "Admin",
                                CreatedAt = DateTimeOffset.UtcNow
                            });
                        }
                    }
                }

                var nowUtc = DateTime.UtcNow;
                var safeReason = trimmedReason.Length > 500 ? trimmedReason[..500] : trimmedReason;

                // Mark original posted voucher REVERSED without deleting or changing original monetary columns
                voucher.Status = ExpenseVoucherStatuses.Reversed;
                voucher.VoidedAt = nowUtc;
                voucher.VoidedByUserId = voidedBy ?? "Admin";
                voucher.VoidReason = safeReason;
                voucher.UpdatedAt = nowUtc;

                // Create formal linked reversal ledger record if original was posted
                ExpenseVoucher? reversalEntry = null;
                if (ExpenseVoucherStatuses.IsPosted(previousStatus))
                {
                    var reversalNumber = await _sequenceGenerator.NextCodeAsync(tenantId, SequenceEntityType.ReceiptVoucher);
                    reversalEntry = new ExpenseVoucher
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        BranchId = voucher.BranchId,
                        VoucherNumber = $"{reversalNumber}-REV",
                        VoucherDate = nowUtc,
                        ExpenseCategoryId = voucher.ExpenseCategoryId,
                        CashBoxId = voucher.CashBoxId,
                        Amount = voucher.Amount,
                        Currency = voucher.Currency,
                        ExchangeRate = voucher.ExchangeRate,
                        BaseCurrencyAmount = voucher.BaseCurrencyAmount,
                        PaymentMethod = voucher.PaymentMethod,
                        PaymentSource = voucher.PaymentSource,
                        ShiftId = voucher.ShiftId,
                        BeneficiaryName = voucher.BeneficiaryName,
                        Status = ExpenseVoucherStatuses.Reversal,
                        ReversalOfExpenseId = voucher.Id,
                        ApprovedBy = voidedBy ?? "Admin",
                        ApprovedAt = nowUtc,
                        Notes = safeReason,
                        ReceiptReference = voucher.VoucherNumber,
                        CreatedBy = voidedBy ?? "Admin",
                        CreatedAt = nowUtc,
                        UpdatedAt = nowUtc
                    };
                    _context.ExpenseVouchers.Add(reversalEntry);
                }

                var auditNewValues = new
                {
                    Status = ExpenseVoucherStatuses.Reversed,
                    ReversalVoucherId = reversalEntry?.Id,
                    ReversalVoucherNumber = reversalEntry?.VoucherNumber,
                    VoidReason = voucher.VoidReason,
                    RefundedAmount = refundedAmount,
                    CashBoxBalance = updatedBalance
                };

                if (_auditLogService != null)
                {
                    _auditLogService.QueueLog(
                        action: "EXPENSE_REVERSED",
                        entityName: "expense_vouchers",
                        entityId: voucher.Id.ToString(),
                        oldValues: new { Status = previousStatus, Amount = voucher.Amount, VoucherNumber = voucher.VoucherNumber },
                        newValues: auditNewValues,
                        tenantIdOverride: tenantId,
                        userIdOverride: voidedBy ?? "Admin",
                        usernameOverride: voidedBy ?? "Admin");
                }
                else
                {
                    _context.AuditLogs.Add(new AuditLog
                    {
                        TenantId = tenantId,
                        UserId = voidedBy ?? "Admin",
                        Username = voidedBy ?? "Admin",
                        Action = "EXPENSE_REVERSED",
                        EntityName = "expense_vouchers",
                        EntityId = voucher.Id.ToString(),
                        OldValues = JsonSerializer.Serialize(new { Status = previousStatus, Amount = voucher.Amount, VoucherNumber = voucher.VoucherNumber }),
                        NewValues = JsonSerializer.Serialize(auditNewValues),
                        Timestamp = DateTimeOffset.UtcNow
                    });
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                await InvalidateCacheSafeAsync(tenantId);
                if (_realtimePublisher != null)
                {
                    await _realtimePublisher.PublishTenantEventAsync(tenantId, RealtimeEventTypes.InvoiceOrTreasuryUpdated, voucher.Id.ToString());
                }

                var branchNames = await _context.Branches.AsNoTracking().Where(b => b.TenantId == tenantId).ToDictionaryAsync(b => b.Id, b => b.Name);
                return ApiResponse<ExpenseVoucherDto>.Ok(MapVoucherDto(voucher, branchNames, null));
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                _logger.LogError(ex, "Failed to reverse expense voucher {VoucherId}", id);
                return ApiResponse<ExpenseVoucherDto>.Fail("ERR_VOUCHER_VOID_FAILED", "EXPENSES");
            }
        }
        finally
        {
            await releaseCashLock();
            await releaseRevLock();
        }
    }

    public async Task<ExpensesSummaryDto> GetSummaryAsync(DateTime? startDate, DateTime? endDate, Guid? branchId = null)
    {
        var (_, resolvedStart, resolvedEndExclusive) = PartnersService.ResolveBaghdadPeriodBounds(
            startDate.HasValue || endDate.HasValue ? "custom" : "month",
            startDate,
            endDate);

        var vouchersQuery = _context.ExpenseVouchers
            .Include(v => v.ExpenseCategory)
            .Include(v => v.CashBox)
            .Include(v => v.Allocations)
            .AsNoTracking()
            .Where(v => v.VoucherDate >= resolvedStart && v.VoucherDate < resolvedEndExclusive);

        var pendingQuery = _context.ExpenseVouchers
            .Include(v => v.CashBox)
            .Include(v => v.Allocations)
            .AsNoTracking()
            .Where(v => v.Status == ExpenseVoucherStatuses.Draft);

        Guid? effectiveBranchId = branchId;
        IReadOnlyList<Guid>? allowedBranchIds = null;

        if (_branchContext != null)
        {
            var branchAccess = await _branchContext.ResolveBranchContextAsync(branchId, requireSingleBranch: false, allowAllBranchesMode: true);
            if (!branchAccess.Success)
            {
                return new ExpensesSummaryDto(0m, 0m, 0, new List<CategoryExpenseSummaryDto>());
            }

            effectiveBranchId = branchAccess.EffectiveBranchId;
            allowedBranchIds = branchAccess.AllBranchesAllowed ? null : branchAccess.AllowedBranchIds;

            if (effectiveBranchId.HasValue)
            {
                var eff = effectiveBranchId.Value;
                vouchersQuery = vouchersQuery.Where(v =>
                    v.BranchId == eff ||
                    v.Allocations.Any(a => a.BranchId == eff) ||
                    (v.BranchId == null && v.Allocations.Count == 0 && v.CashBox != null && v.CashBox.BranchId == eff));
                pendingQuery = pendingQuery.Where(v =>
                    v.BranchId == eff ||
                    v.Allocations.Any(a => a.BranchId == eff) ||
                    (v.BranchId == null && v.Allocations.Count == 0 && v.CashBox != null && v.CashBox.BranchId == eff));
            }
            else if (allowedBranchIds != null)
            {
                vouchersQuery = vouchersQuery.Where(v =>
                    (v.BranchId.HasValue && allowedBranchIds.Contains(v.BranchId.Value)) ||
                    v.Allocations.Any(a => allowedBranchIds.Contains(a.BranchId)) ||
                    (v.BranchId == null && v.Allocations.Count == 0 && v.CashBox != null && v.CashBox.BranchId.HasValue && allowedBranchIds.Contains(v.CashBox.BranchId.Value)));
                pendingQuery = pendingQuery.Where(v =>
                    (v.BranchId.HasValue && allowedBranchIds.Contains(v.BranchId.Value)) ||
                    v.Allocations.Any(a => allowedBranchIds.Contains(a.BranchId)) ||
                    (v.BranchId == null && v.Allocations.Count == 0 && v.CashBox != null && v.CashBox.BranchId.HasValue && allowedBranchIds.Contains(v.CashBox.BranchId.Value)));
            }
        }

        var approvedVouchers = await vouchersQuery
            .Where(v => v.Status == ExpenseVoucherStatuses.Approved || v.Status == ExpenseVoucherStatuses.Posted)
            .ToListAsync();

        decimal GetEffectiveSliceAmount(ExpenseVoucher v)
        {
            if (v.Allocations.Count > 0)
            {
                var rate = v.ExchangeRate > 0m ? v.ExchangeRate : 1m;
                if (effectiveBranchId.HasValue)
                {
                    return v.Allocations
                        .Where(a => a.BranchId == effectiveBranchId.Value)
                        .Sum(a => Math.Round(a.AllocatedAmount * rate, 4, MidpointRounding.AwayFromZero));
                }
                if (allowedBranchIds != null)
                {
                    return v.Allocations
                        .Where(a => allowedBranchIds.Contains(a.BranchId))
                        .Sum(a => Math.Round(a.AllocatedAmount * rate, 4, MidpointRounding.AwayFromZero));
                }
            }
            return v.BaseCurrencyAmount;
        }

        var slices = approvedVouchers
            .Select(v => new
            {
                Code = v.ExpenseCategory?.Code ?? "OTHER",
                Name = v.ExpenseCategory?.Name ?? "أخرى",
                GroupType = ExpenseGroupTypes.Normalize(v.ExpenseCategory?.GroupType),
                Amount = GetEffectiveSliceAmount(v)
            })
            .ToList();

        var total = Math.Round(slices.Sum(s => s.Amount), 4, MidpointRounding.AwayFromZero);

        var byCat = slices
            .GroupBy(s => new { s.Code, s.Name, s.GroupType })
            .Select(g => new CategoryExpenseSummaryDto(
                g.Key.Code,
                g.Key.Name,
                Math.Round(g.Sum(x => x.Amount), 4, MidpointRounding.AwayFromZero),
                g.Count(),
                g.Key.GroupType))
            .OrderByDescending(x => x.TotalAmount)
            .ToList();

        var byGroup = slices
            .GroupBy(s => s.GroupType)
            .Select(g => new ExpenseGroupSummaryDto(
                g.Key,
                Math.Round(g.Sum(x => x.Amount), 4, MidpointRounding.AwayFromZero),
                g.Count()))
            .OrderByDescending(x => x.TotalAmount)
            .ToList();

        var pendingCount = await pendingQuery.CountAsync();

        var tenantId = _context.CurrentTenantId ?? Guid.Empty;
        var budgetAlerts = new List<ExpenseBudgetStatusDto>();
        if (tenantId != Guid.Empty)
        {
            var branchNames = await _context.Branches.AsNoTracking().Where(b => b.TenantId == tenantId).ToDictionaryAsync(b => b.Id, b => b.Name);
            budgetAlerts = await new ExpenseBudgetEvaluator(_context).EvaluateMonthBudgetsAsync(
                tenantId,
                resolvedStart,
                effectiveBranchId,
                allowedBranchIds,
                branchNames);
        }

        return new ExpensesSummaryDto(
            TotalOperationalExpenses: total,
            ApprovedExpensesMonth: total,
            PendingExpensesCount: pendingCount,
            ByCategory: byCat,
            ByGroup: byGroup,
            BudgetAlerts: budgetAlerts
        );
    }

    public static DateTime NormalizeAndValidateVoucherDate(DateTime? rawDate, out string? errorCode, DateTime? lockedBeforeUtc = null)
    {
        errorCode = null;
        var nowUtc = DateTime.UtcNow;
        var resolved = rawDate.HasValue
            ? (rawDate.Value.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(rawDate.Value, DateTimeKind.Utc) : rawDate.Value.ToUniversalTime())
            : nowUtc;

        // Reject dates in a locked/closed fiscal period or more than 1 day in the future (Baghdad local day tolerance)
        var maxFutureUtc = nowUtc.AddHours(3).Date.AddDays(2).AddHours(-3);
        if (resolved > maxFutureUtc || (lockedBeforeUtc.HasValue && resolved < lockedBeforeUtc.Value))
        {
            errorCode = "ERR_EXPENSE_LOCKED_PERIOD";
            return resolved;
        }

        return resolved;
    }

    public static (bool Success, string? ErrorCode, List<(Guid BranchId, decimal Amount, decimal Percentage)> Items) ValidateAllocationMath(
        decimal voucherAmount,
        IReadOnlyList<ExpenseAllocationInputDto> inputs)
    {
        if (voucherAmount <= 0m || inputs.Count == 0)
        {
            return (false, "ERR_EXPENSE_INVALID_ALLOCATION", new());
        }

        var seenBranches = new HashSet<Guid>();
        var items = new List<(Guid BranchId, decimal Amount, decimal Percentage)>();

        foreach (var raw in inputs)
        {
            if (raw.BranchId == Guid.Empty || !seenBranches.Add(raw.BranchId))
            {
                return (false, "ERR_EXPENSE_INVALID_ALLOCATION", new());
            }

            decimal pct;
            decimal amt;
            if (raw.AllocationPercentage.HasValue && !raw.AllocatedAmount.HasValue)
            {
                pct = Math.Round(raw.AllocationPercentage.Value, 4, MidpointRounding.AwayFromZero);
                amt = Math.Round(voucherAmount * (pct / 100m), 4, MidpointRounding.AwayFromZero);
            }
            else if (raw.AllocatedAmount.HasValue && !raw.AllocationPercentage.HasValue)
            {
                amt = Math.Round(raw.AllocatedAmount.Value, 4, MidpointRounding.AwayFromZero);
                pct = Math.Round((amt / voucherAmount) * 100m, 4, MidpointRounding.AwayFromZero);
            }
            else if (raw.AllocatedAmount.HasValue && raw.AllocationPercentage.HasValue)
            {
                amt = Math.Round(raw.AllocatedAmount.Value, 4, MidpointRounding.AwayFromZero);
                pct = Math.Round(raw.AllocationPercentage.Value, 4, MidpointRounding.AwayFromZero);
            }
            else
            {
                return (false, "ERR_EXPENSE_INVALID_ALLOCATION", new());
            }

            if (amt <= 0m || pct <= 0m || pct > 100m)
            {
                return (false, "ERR_EXPENSE_INVALID_ALLOCATION", new());
            }

            items.Add((raw.BranchId, amt, pct));
        }

        var totalAllocated = items.Sum(x => x.Amount);
        var totalPct = items.Sum(x => x.Percentage);
        if (Math.Abs(totalAllocated - voucherAmount) > 0.05m || Math.Abs(totalPct - 100m) > 0.1m)
        {
            return (false, "ERR_EXPENSE_INVALID_ALLOCATION", new());
        }

        return (true, null, items);
    }

    private async Task<(bool Success, string? ErrorCode, List<(Guid BranchId, string BranchName, decimal Amount, decimal Percentage)> Items)> ResolveAndValidateAllocationsAsync(
        Guid tenantId,
        decimal voucherAmount,
        IReadOnlyList<ExpenseAllocationInputDto> inputs)
    {
        var math = ValidateAllocationMath(voucherAmount, inputs);
        if (!math.Success)
        {
            return (false, math.ErrorCode, new());
        }

        var branchIds = math.Items.Select(x => x.BranchId).ToList();
        var branches = await _context.Branches
            .AsNoTracking()
            .Where(b => b.TenantId == tenantId && b.IsActive && branchIds.Contains(b.Id))
            .ToDictionaryAsync(b => b.Id, b => b.Name);

        if (branches.Count != branchIds.Count)
        {
            return (false, "ERR_EXPENSE_INVALID_ALLOCATION", new());
        }

        return (true, null, math.Items.Select(x => (x.BranchId, branches[x.BranchId], x.Amount, x.Percentage)).ToList());
    }

    private async Task<bool> VerifyCashDrawerShiftOpenAsync(Guid tenantId, Guid? branchId, string? shiftRef)
    {
        if (!string.IsNullOrWhiteSpace(shiftRef))
        {
            var clean = shiftRef.Trim();
            Guid.TryParse(clean, out var shiftGuid);
            var matched = await _context.CashierShifts
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.TenantId == tenantId && (s.ShiftCode == clean || (shiftGuid != Guid.Empty && s.Id == shiftGuid)));
            return matched != null && string.Equals(matched.Status, CashierShiftStatuses.Active, StringComparison.OrdinalIgnoreCase);
        }

        var query = _context.CashierShifts
            .AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.Status == CashierShiftStatuses.Active);

        if (branchId.HasValue && branchId.Value != Guid.Empty)
        {
            query = query.Where(s => s.BranchId == branchId.Value || s.BranchId == null);
        }

        return await query.AnyAsync();
    }

    private async Task<(bool Acquired, Func<Task> Release)> AcquireRedisLockAsync(string lockKey)
    {
        if (_redis == null || !_redis.IsConnected)
        {
            return (true, () => Task.CompletedTask);
        }

        try
        {
            var db = _redis.GetDatabase();
            var token = Guid.NewGuid().ToString("N");
            var acquired = await db.LockTakeAsync(lockKey, token, RedisLockExpiry);
            if (!acquired)
            {
                return (false, () => Task.CompletedTask);
            }

            return (true, async () =>
            {
                try
                {
                    await db.LockReleaseAsync(lockKey, token);
                }
                catch
                {
                    // TTL guarantees release
                }
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Non-fatal Redis lock acquisition failure for key {LockKey}", lockKey);
            return (true, () => Task.CompletedTask);
        }
    }

    private async Task InvalidateCacheSafeAsync(Guid? tenantId, CancellationToken ct = default)
    {
        if (_profitabilityCache != null && tenantId.HasValue && tenantId.Value != Guid.Empty)
        {
            await _profitabilityCache.InvalidateTenantCacheAsync(tenantId.Value, ct);
        }
    }

    private static string ResolvePaymentSource(string? paymentSource, string? paymentMethod)
    {
        if (!string.IsNullOrWhiteSpace(paymentSource))
        {
            return ExpensePaymentSources.Normalize(paymentSource);
        }
        return ExpensePaymentSources.Normalize(paymentMethod);
    }

    private static string MapPaymentMethodFromSource(string paymentSource, string? rawMethod)
    {
        if (!string.IsNullOrWhiteSpace(rawMethod))
        {
            return rawMethod.Trim().ToUpperInvariant();
        }
        return paymentSource switch
        {
            ExpensePaymentSources.BankAccount => "BANK_TRANSFER",
            ExpensePaymentSources.EWallet => "EWALLET",
            ExpensePaymentSources.OwnerLoan => "OWNER_LOAN",
            ExpensePaymentSources.External => "EXTERNAL",
            _ => "CASH"
        };
    }

    private static ExpenseCategoryDto MapCategoryDto(ExpenseCategory c) => new(
        c.Id,
        c.Code,
        c.Name,
        c.MonthlyBudgetCap,
        c.Description,
        c.IsActive,
        c.CreatedAt,
        c.UpdatedAt,
        ExpenseGroupTypes.Normalize(c.GroupType),
        c.IsDefault);

    private static ExpenseVoucherDto MapVoucherDto(
        ExpenseVoucher v,
        IReadOnlyDictionary<Guid, string> branchNames,
        ExpenseBudgetStatusDto? budgetAlert)
    {
        var allocDtos = v.Allocations.Count > 0
            ? v.Allocations.Select(a => new ExpenseAllocationDto(
                a.Id,
                a.BranchId,
                branchNames.TryGetValue(a.BranchId, out var bn) ? bn : a.BranchId.ToString()[..8],
                a.AllocatedAmount,
                a.AllocationPercentage)).ToList()
            : null;

        return new ExpenseVoucherDto(
            v.Id,
            v.VoucherNumber,
            v.VoucherDate,
            v.ExpenseCategoryId,
            v.ExpenseCategory?.Name ?? string.Empty,
            v.CashBoxId,
            v.CashBox?.Name,
            v.Amount,
            v.Currency,
            v.ExchangeRate,
            v.BaseCurrencyAmount,
            v.PaymentMethod,
            v.BeneficiaryName,
            v.Status,
            v.ApprovedBy,
            v.ApprovedAt,
            v.Notes,
            v.ReceiptReference,
            v.CreatedBy,
            v.CreatedAt,
            v.VoidedAt,
            v.VoidedByUserId,
            v.VoidReason,
            ExpenseGroupTypes.Normalize(v.ExpenseCategory?.GroupType),
            v.ExpenseCategory?.Code ?? string.Empty,
            v.BranchId,
            v.PaymentSource,
            v.ShiftId,
            v.ReversalOfExpenseId,
            v.LinkedReferenceType,
            v.LinkedReferenceId,
            allocDtos,
            budgetAlert);
    }
}
