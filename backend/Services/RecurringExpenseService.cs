using System.Collections.Concurrent;
using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;

namespace ERP.Warehouse.Api.Services;

public interface IRecurringExpenseService
{
    Task<List<RecurringExpenseDto>> GetAllAsync(CancellationToken ct = default);
    Task<List<RecurringExpenseDto>> GetDueForDashboardAsync(CancellationToken ct = default);
    Task<ApiResponse<RecurringExpenseDto>> CreateAsync(UpsertRecurringExpenseRequest request, CancellationToken ct = default);
    Task<ApiResponse<RecurringExpenseDto>> UpdateAsync(Guid id, UpsertRecurringExpenseRequest request, CancellationToken ct = default);
    Task<ApiResponse<RecurringExpenseDto>> ToggleAsync(Guid id, CancellationToken ct = default);
    Task<ApiResponse<bool>> DeleteAsync(Guid id, CancellationToken ct = default);
    Task<ApiResponse<ConfirmRecurringExpenseResponseDto>> ConfirmAsync(Guid id, ConfirmRecurringExpenseRequest request, string? confirmedBy, CancellationToken ct = default);
    Task ProcessDueAutoPostRulesAsync(Guid? tenantId = null, CancellationToken ct = default);
}

public class RecurringExpenseService : IRecurringExpenseService
{
    private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> InMemoryRuleLocks = new();
    private static readonly TimeSpan LockExpiry = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(3);
    private static readonly JsonSerializerOptions CacheJsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly SemaphoreSlim SchemaInitLock = new(1, 1);
    private static volatile bool _schemaEnsured;

    public static DateTime GetBaghdadTodayDate(DateTime? utcNowOverride = null) =>
        (utcNowOverride ?? DateTime.UtcNow).AddHours(3).Date;

    public static string GetRecurringAllCacheKey(Guid tenantId) =>
        $"erp:{tenantId:N}:recurring:all";

    public static string GetRecurringDueCacheKey(Guid tenantId) =>
        $"erp:{tenantId:N}:recurring:due";

    public static string GetTreasuryLockKey(Guid? tenantId, Guid cashBoxId) =>
        tenantId.HasValue && tenantId.Value != Guid.Empty
            ? $"lock:treasury:{tenantId.Value:N}:{cashBoxId:N}"
            : $"lock:treasury:global:{cashBoxId:N}";

    private async Task InvalidateRecurringAndProfitabilityCachesAsync(Guid? tenantId, CancellationToken ct)
    {
        if (tenantId.HasValue && tenantId.Value != Guid.Empty && _redis != null && _redis.IsConnected)
        {
            try
            {
                var db = _redis.GetDatabase();
                await db.KeyDeleteAsync(new RedisKey[]
                {
                    GetRecurringAllCacheKey(tenantId.Value),
                    GetRecurringDueCacheKey(tenantId.Value)
                });
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Non-fatal Redis recurring cache invalidation failure for tenant {TenantId}", tenantId);
            }
        }

        if (_profitabilityCache != null && tenantId.HasValue && tenantId.Value != Guid.Empty)
        {
            await _profitabilityCache.InvalidateTenantCacheAsync(tenantId.Value, ct);
        }
    }

    private readonly AppDbContext _context;
    private readonly IConnectionMultiplexer? _redis;
    private readonly IAuditLogService? _auditLogService;
    private readonly ITenantSequenceGenerator? _sequenceGenerator;
    private readonly IProfitabilityCacheInvalidator? _profitabilityCache;
    private readonly IBranchContextService? _branchContext;
    private readonly ILogger<RecurringExpenseService> _logger;

    public RecurringExpenseService(
        AppDbContext context,
        IServiceProvider serviceProvider,
        ILogger<RecurringExpenseService> logger)
    {
        _context = context;
        _redis = serviceProvider.GetService<IConnectionMultiplexer>();
        _auditLogService = serviceProvider.GetService<IAuditLogService>();
        _sequenceGenerator = serviceProvider.GetService<ITenantSequenceGenerator>();
        _profitabilityCache = serviceProvider.GetService<IProfitabilityCacheInvalidator>();
        _branchContext = serviceProvider.GetService<IBranchContextService>();
        _logger = logger;
    }

    private async Task EnsureSchemaAsync(CancellationToken ct = default)
    {
        if (_schemaEnsured) return;

        await SchemaInitLock.WaitAsync(ct);
        try
        {
            if (_schemaEnsured) return;

            await _context.Database.ExecuteSqlRawAsync(@"
                CREATE TABLE IF NOT EXISTS recurring_expenses (
                    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
                    tenant_id UUID NULL,
                    title VARCHAR(200) NOT NULL,
                    category VARCHAR(150) NOT NULL,
                    amount NUMERIC(18, 4) NOT NULL,
                    frequency VARCHAR(30) NOT NULL DEFAULT 'Monthly',
                    day_of_month INT NULL,
                    day_of_week INT NULL,
                    interval_days INT NULL,
                    next_due_date TIMESTAMPTZ NOT NULL,
                    last_executed_date TIMESTAMPTZ NULL,
                    execution_mode VARCHAR(30) NOT NULL DEFAULT 'RemindAndConfirm',
                    is_active BOOLEAN NOT NULL DEFAULT TRUE,
                    is_deleted BOOLEAN NOT NULL DEFAULT FALSE,
                    notes VARCHAR(1000) NULL,
                    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
                );", ct);

            _schemaEnsured = true;

            try
            {
                await _context.Database.ExecuteSqlRawAsync(@"
                    CREATE INDEX IF NOT EXISTS ix_recurring_expenses_tenant_due
                        ON recurring_expenses (tenant_id, is_active, is_deleted, next_due_date);
                    CREATE INDEX IF NOT EXISTS ix_recurring_expenses_due_date
                        ON recurring_expenses (next_due_date)
                        WHERE is_active = TRUE AND is_deleted = FALSE;
                    ALTER TABLE IF EXISTS expense_vouchers
                        ADD COLUMN IF NOT EXISTS recurring_expense_id UUID NULL;
                ", ct);
            }
            catch (Exception indexEx)
            {
                _logger.LogWarning(indexEx, "EnsureSchemaAsync index/alter warning (non-fatal).");
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "EnsureSchemaAsync failed for recurring_expenses.");
        }
        finally
        {
            SchemaInitLock.Release();
        }
    }

    public async Task<List<RecurringExpenseDto>> GetAllAsync(CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct);
        var tenantId = _context.CurrentTenantId;
        // Trigger on-demand catch-up for this tenant before returning list
        await ProcessDueAutoPostRulesAsync(tenantId, ct);

        if (tenantId.HasValue && tenantId.Value != Guid.Empty && _redis != null && _redis.IsConnected)
        {
            try
            {
                var cached = await _redis.GetDatabase().StringGetAsync(GetRecurringAllCacheKey(tenantId.Value));
                if (cached.HasValue && !cached.IsNullOrEmpty)
                {
                    var items = JsonSerializer.Deserialize<List<RecurringExpenseDto>>(cached!, CacheJsonOptions);
                    if (items != null) return items;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Non-fatal Redis read failure for {CacheKey}", GetRecurringAllCacheKey(tenantId.Value));
            }
        }

        var todayDate = GetBaghdadTodayDate();
        var rules = await _context.RecurringExpenses
            .AsNoTracking()
            .Where(r => !r.IsDeleted && (!tenantId.HasValue || r.TenantId == tenantId.Value))
            .OrderByDescending(r => r.CreatedAt)
            .ThenBy(r => r.Id)
            .ToListAsync(ct);

        var caps = await LoadCategoryCapsAsync(ct);
        var result = rules.Select(r => MapDto(r, todayDate, caps)).ToList();

        if (tenantId.HasValue && tenantId.Value != Guid.Empty && _redis != null && _redis.IsConnected)
        {
            try
            {
                await _redis.GetDatabase().StringSetAsync(
                    GetRecurringAllCacheKey(tenantId.Value),
                    JsonSerializer.Serialize(result, CacheJsonOptions),
                    CacheTtl);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Non-fatal Redis write failure for {CacheKey}", GetRecurringAllCacheKey(tenantId.Value));
            }
        }

        return result;
    }

    public async Task<List<RecurringExpenseDto>> GetDueForDashboardAsync(CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct);
        var tenantId = _context.CurrentTenantId;
        await ProcessDueAutoPostRulesAsync(tenantId, ct);

        if (tenantId.HasValue && tenantId.Value != Guid.Empty && _redis != null && _redis.IsConnected)
        {
            try
            {
                var cached = await _redis.GetDatabase().StringGetAsync(GetRecurringDueCacheKey(tenantId.Value));
                if (cached.HasValue && !cached.IsNullOrEmpty)
                {
                    var items = JsonSerializer.Deserialize<List<RecurringExpenseDto>>(cached!, CacheJsonOptions);
                    if (items != null) return items;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Non-fatal Redis read failure for {CacheKey}", GetRecurringDueCacheKey(tenantId.Value));
            }
        }

        var todayDate = GetBaghdadTodayDate();
        var todayEndUtc = new DateTimeOffset(todayDate, TimeSpan.Zero).AddDays(1).AddTicks(-1);

        var dueRules = await _context.RecurringExpenses
            .AsNoTracking()
            .Where(r => !r.IsDeleted && r.IsActive && (!tenantId.HasValue || r.TenantId == tenantId.Value) && r.NextDueDate <= todayEndUtc)
            .OrderBy(r => r.NextDueDate)
            .ThenBy(r => r.Title)
            .ToListAsync(ct);

        var caps = await LoadCategoryCapsAsync(ct);
        var result = dueRules.Select(r => MapDto(r, todayDate, caps)).ToList();

        if (tenantId.HasValue && tenantId.Value != Guid.Empty && _redis != null && _redis.IsConnected)
        {
            try
            {
                await _redis.GetDatabase().StringSetAsync(
                    GetRecurringDueCacheKey(tenantId.Value),
                    JsonSerializer.Serialize(result, CacheJsonOptions),
                    CacheTtl);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Non-fatal Redis write failure for {CacheKey}", GetRecurringDueCacheKey(tenantId.Value));
            }
        }

        return result;
    }

    public async Task<ApiResponse<RecurringExpenseDto>> CreateAsync(UpsertRecurringExpenseRequest request, CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct);
        var validationError = ValidateRequest(request);
        if (validationError != null)
        {
            return ApiResponse<RecurringExpenseDto>.Fail(validationError, "RECURRING");
        }

        var now = DateTimeOffset.UtcNow;
        var todayBaghdad = new DateTimeOffset(GetBaghdadTodayDate(now.UtcDateTime), TimeSpan.Zero);
        var frequency = NormalizeFrequency(request.Frequency);
        var mode = request.AutoPostEnabled == true
            ? RecurringExpenseExecutionMode.AutoPost
            : NormalizeExecutionMode(request.ExecutionMode);
        var paymentSource = ExpensePaymentSources.Normalize(request.PaymentSource);
        var nextDue = request.NextDueDate.HasValue
            ? NormalizeUtcDate(request.NextDueDate.Value)
            : ComputeInitialNextDueDate(frequency, request.DayOfMonth, request.DayOfWeek, request.IntervalDays, todayBaghdad);

        var entity = new RecurringExpense
        {
            TenantId = _context.CurrentTenantId,
            BranchId = request.BranchId,
            CategoryId = request.CategoryId,
            CashBoxId = request.CashBoxId,
            PaymentSource = paymentSource,
            AutoPostEnabled = mode == RecurringExpenseExecutionMode.AutoPost,
            Title = request.Title.Trim(),
            Category = (request.Category ?? string.Empty).Trim(),
            Amount = Math.Round(request.Amount, 4, MidpointRounding.AwayFromZero),
            Frequency = frequency,
            DayOfMonth = frequency == RecurringExpenseFrequency.Monthly || frequency == RecurringExpenseFrequency.Yearly
                ? Math.Clamp(request.DayOfMonth ?? todayBaghdad.Day, 1, 31)
                : null,
            DayOfWeek = frequency == RecurringExpenseFrequency.Weekly
                ? Math.Clamp(request.DayOfWeek ?? (int)todayBaghdad.DayOfWeek, 0, 6)
                : null,
            IntervalDays = frequency == RecurringExpenseFrequency.CustomDays
                ? Math.Max(1, request.IntervalDays ?? 30)
                : null,
            NextDueDate = nextDue,
            ExecutionMode = mode,
            IsActive = request.IsActive,
            IsDeleted = false,
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
            CreatedAt = now,
            UpdatedAt = now
        };

        _context.RecurringExpenses.Add(entity);
        await _context.SaveChangesAsync(ct);
        await InvalidateRecurringAndProfitabilityCachesAsync(entity.TenantId ?? _context.CurrentTenantId, ct);

        var caps = await LoadCategoryCapsAsync(ct);
        return ApiResponse<RecurringExpenseDto>.Ok(MapDto(entity, todayBaghdad.Date, caps));
    }

    public async Task<ApiResponse<RecurringExpenseDto>> UpdateAsync(Guid id, UpsertRecurringExpenseRequest request, CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct);
        var validationError = ValidateRequest(request);
        if (validationError != null)
        {
            return ApiResponse<RecurringExpenseDto>.Fail(validationError, "RECURRING");
        }

        var entity = await _context.RecurringExpenses.FirstOrDefaultAsync(r => r.Id == id && !r.IsDeleted, ct);
        if (entity == null)
        {
            return ApiResponse<RecurringExpenseDto>.Fail("ERR_RECURRING_NOT_FOUND", "RECURRING");
        }

        var now = DateTimeOffset.UtcNow;
        var todayBaghdad = new DateTimeOffset(GetBaghdadTodayDate(now.UtcDateTime), TimeSpan.Zero);
        var frequency = NormalizeFrequency(request.Frequency);
        var mode = request.AutoPostEnabled == true
            ? RecurringExpenseExecutionMode.AutoPost
            : NormalizeExecutionMode(request.ExecutionMode);

        entity.BranchId = request.BranchId;
        entity.CategoryId = request.CategoryId;
        entity.CashBoxId = request.CashBoxId;
        if (!string.IsNullOrWhiteSpace(request.PaymentSource))
        {
            entity.PaymentSource = ExpensePaymentSources.Normalize(request.PaymentSource);
        }
        entity.AutoPostEnabled = mode == RecurringExpenseExecutionMode.AutoPost;
        entity.Title = request.Title.Trim();
        entity.Category = (request.Category ?? string.Empty).Trim();
        entity.Amount = Math.Round(request.Amount, 4, MidpointRounding.AwayFromZero);
        entity.Frequency = frequency;
        entity.DayOfMonth = frequency == RecurringExpenseFrequency.Monthly || frequency == RecurringExpenseFrequency.Yearly
            ? Math.Clamp(request.DayOfMonth ?? todayBaghdad.Day, 1, 31)
            : null;
        entity.DayOfWeek = frequency == RecurringExpenseFrequency.Weekly
            ? Math.Clamp(request.DayOfWeek ?? (int)todayBaghdad.DayOfWeek, 0, 6)
            : null;
        entity.IntervalDays = frequency == RecurringExpenseFrequency.CustomDays
            ? Math.Max(1, request.IntervalDays ?? 30)
            : null;
        entity.ExecutionMode = mode;
        entity.IsActive = request.IsActive;
        entity.Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        entity.NextDueDate = request.NextDueDate.HasValue
            ? NormalizeUtcDate(request.NextDueDate.Value)
            : ComputeInitialNextDueDate(frequency, entity.DayOfMonth, entity.DayOfWeek, entity.IntervalDays, todayBaghdad);
        entity.UpdatedAt = now;

        await _context.SaveChangesAsync(ct);
        await InvalidateRecurringAndProfitabilityCachesAsync(entity.TenantId ?? _context.CurrentTenantId, ct);
        var caps = await LoadCategoryCapsAsync(ct);
        return ApiResponse<RecurringExpenseDto>.Ok(MapDto(entity, todayBaghdad.Date, caps));
    }

    public async Task<ApiResponse<RecurringExpenseDto>> ToggleAsync(Guid id, CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct);
        var tenantId = _context.CurrentTenantId;
        var entity = await _context.RecurringExpenses
            .FirstOrDefaultAsync(r => r.Id == id && !r.IsDeleted && (!tenantId.HasValue || r.TenantId == tenantId.Value), ct);
        if (entity == null)
        {
            return ApiResponse<RecurringExpenseDto>.Fail("ERR_RECURRING_NOT_FOUND", "RECURRING");
        }

        entity.IsActive = !entity.IsActive;
        entity.UpdatedAt = DateTimeOffset.UtcNow;
        await _context.SaveChangesAsync(ct);
        await InvalidateRecurringAndProfitabilityCachesAsync(entity.TenantId ?? _context.CurrentTenantId, ct);

        var caps = await LoadCategoryCapsAsync(ct);
        return ApiResponse<RecurringExpenseDto>.Ok(MapDto(entity, GetBaghdadTodayDate(), caps));
    }

    public async Task<ApiResponse<bool>> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct);
        var entity = await _context.RecurringExpenses.FirstOrDefaultAsync(r => r.Id == id && !r.IsDeleted, ct);
        if (entity == null)
        {
            return ApiResponse<bool>.Fail("ERR_RECURRING_NOT_FOUND", "RECURRING");
        }

        entity.IsDeleted = true;
        entity.IsActive = false;
        entity.UpdatedAt = DateTimeOffset.UtcNow;

        _auditLogService?.QueueLog(
            action: "VOID",
            entityName: "recurring_expenses",
            entityId: entity.Id.ToString(),
            oldValues: new { Title = entity.Title, Amount = entity.Amount, IsDeleted = false },
            newValues: new { Title = entity.Title, Amount = entity.Amount, IsDeleted = true },
            tenantIdOverride: entity.TenantId);

        await _context.SaveChangesAsync(ct);
        await InvalidateRecurringAndProfitabilityCachesAsync(entity.TenantId ?? _context.CurrentTenantId, ct);

        return ApiResponse<bool>.Ok(true);
    }

    public async Task<ApiResponse<ConfirmRecurringExpenseResponseDto>> ConfirmAsync(
        Guid id,
        ConfirmRecurringExpenseRequest request,
        string? confirmedBy,
        CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct);
        var (acquired, releaseLock) = await AcquireRuleLockAsync(id, ct);
        if (!acquired)
        {
            return ApiResponse<ConfirmRecurringExpenseResponseDto>.Fail("ERR_CONCURRENCY_LOCK_TIMEOUT", "RECURRING");
        }

        try
        {
            await using var tx = await _context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            var tenantId = _context.CurrentTenantId;
            RecurringExpense? rule;
            if (tenantId.HasValue && tenantId.Value != Guid.Empty)
            {
                rule = await _context.RecurringExpenses
                    .FromSqlInterpolated($@"SELECT * FROM recurring_expenses WHERE id = {id} AND tenant_id = {tenantId.Value} AND is_deleted = false FOR UPDATE")
                    .SingleOrDefaultAsync(ct);
            }
            else
            {
                rule = await _context.RecurringExpenses
                    .FromSqlInterpolated($@"SELECT * FROM recurring_expenses WHERE id = {id} AND is_deleted = false FOR UPDATE")
                    .SingleOrDefaultAsync(ct);
            }

            if (rule == null)
            {
                await tx.RollbackAsync(ct);
                return ApiResponse<ConfirmRecurringExpenseResponseDto>.Fail("ERR_RECURRING_NOT_FOUND", "RECURRING");
            }

            var finalAmount = request.ActualAmount ?? rule.Amount;
            if (finalAmount <= 0)
            {
                await tx.RollbackAsync(ct);
                return ApiResponse<ConfirmRecurringExpenseResponseDto>.Fail("ERR_INVALID_RECURRING_AMOUNT", "RECURRING");
            }

            var now = DateTimeOffset.UtcNow;
            var todayBaghdad = GetBaghdadTodayDate(now.UtcDateTime);
            var oldNextDue = rule.NextDueDate;
            var oldLastRun = rule.LastExecutedDate;

            rule.LastExecutedDate = now;
            rule.NextDueDate = AdvanceNextCycleAfterManualExecution(rule, todayBaghdad);
            rule.UpdatedAt = now;

            var effectiveBranchId = rule.BranchId;
            if (!effectiveBranchId.HasValue && _branchContext != null)
            {
                var branchAccess = await _branchContext.ResolveBranchContextAsync(null, requireSingleBranch: false, ct: ct, allowAllBranchesMode: true);
                if (branchAccess.Success)
                {
                    effectiveBranchId = branchAccess.EffectiveBranchId;
                }
            }

            var (voucherResult, postError) = await PostExpenseVoucherForCycleAsync(
                rule,
                now,
                finalAmount,
                request.Notes,
                request.CashBoxId,
                confirmedBy ?? "Owner",
                "CONFIRM_RECURRING",
                ct,
                oldNextDue,
                oldLastRun,
                request.PaymentSource,
                request.ShiftId,
                effectiveBranchId);

            if (postError != null || voucherResult == null)
            {
                await tx.RollbackAsync(ct);
                return ApiResponse<ConfirmRecurringExpenseResponseDto>.Fail(postError ?? "ERR_RECURRING_CONFIRM_FAILED", "RECURRING");
            }

            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            await InvalidateRecurringAndProfitabilityCachesAsync(rule.TenantId ?? _context.CurrentTenantId, ct);

            var caps = await LoadCategoryCapsAsync(ct);
            return ApiResponse<ConfirmRecurringExpenseResponseDto>.Ok(new ConfirmRecurringExpenseResponseDto
            {
                Rule = MapDto(rule, todayBaghdad, caps),
                ExpenseVoucher = voucherResult
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error confirming recurring expense {RuleId}", id);
            return ApiResponse<ConfirmRecurringExpenseResponseDto>.Fail("ERR_RECURRING_CONFIRM_FAILED", "RECURRING");
        }
        finally
        {
            await releaseLock();
        }
    }

    public async Task ProcessDueAutoPostRulesAsync(Guid? tenantId = null, CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct);
        var todayEndUtc = new DateTimeOffset(DateTime.UtcNow.Date.AddDays(1).AddTicks(-1), TimeSpan.Zero);

        var query = _context.RecurringExpenses
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(r => !r.IsDeleted
                        && r.IsActive
                        && r.ExecutionMode == RecurringExpenseExecutionMode.AutoPost
                        && r.NextDueDate <= todayEndUtc);

        if (tenantId.HasValue && tenantId.Value != Guid.Empty)
        {
            query = query.Where(r => r.TenantId == tenantId.Value);
        }

        var dueRuleIds = await query.Select(r => r.Id).ToListAsync(ct);
        foreach (var ruleId in dueRuleIds)
        {
            if (ct.IsCancellationRequested) break;
            await ProcessSingleAutoPostRuleAsync(ruleId, ct);
        }
    }

    private async Task ProcessSingleAutoPostRuleAsync(Guid ruleId, CancellationToken ct)
    {
        var (acquired, releaseLock) = await AcquireRuleLockAsync(ruleId, ct);
        if (!acquired) return;

        try
        {
            await using var tx = await _context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            var rule = await _context.RecurringExpenses
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(r => r.Id == ruleId && !r.IsDeleted && r.IsActive, ct);

            if (rule == null || rule.ExecutionMode != RecurringExpenseExecutionMode.AutoPost)
            {
                await tx.RollbackAsync(ct);
                return;
            }

            var todayDate = GetBaghdadTodayDate();
            var cyclesProcessed = 0;

            while (rule.NextDueDate.UtcDateTime.Date <= todayDate && cyclesProcessed < 36)
            {
                var cycleDate = rule.NextDueDate;
                var cycleStart = cycleDate.UtcDateTime.Date;
                var cycleEnd = cycleStart.AddDays(1);
                var previousNextDue = rule.NextDueDate;
                var previousLastRun = rule.LastExecutedDate;

                var alreadyPosted = await _context.ExpenseVouchers
                    .IgnoreQueryFilters()
                    .AnyAsync(v => v.RecurringExpenseId == rule.Id
                                   && v.VoucherDate >= cycleStart
                                   && v.VoucherDate < cycleEnd
                                   && (v.Status == "APPROVED" || v.Status == "POSTED"), ct);

                var nowUtc = DateTimeOffset.UtcNow;
                var advancedDue = AdvanceCycle(rule, cycleDate);
                rule.LastExecutedDate = nowUtc;
                rule.NextDueDate = advancedDue;
                rule.UpdatedAt = nowUtc;

                if (!alreadyPosted)
                {
                    var (_, postError) = await PostExpenseVoucherForCycleAsync(
                        rule,
                        cycleDate,
                        rule.Amount,
                        null,
                        null,
                        "AutoRecurringScheduler",
                        "AUTO_POST_RECURRING",
                        ct,
                        previousNextDue,
                        previousLastRun);

                    if (postError != null)
                    {
                        rule.LastExecutedDate = previousLastRun;
                        rule.NextDueDate = previousNextDue;
                        _logger.LogWarning("Auto-post skipped for recurring rule {RuleId} on cycle {CycleDate}: {ErrorCode}", rule.Id, cycleDate, postError);
                        break;
                    }
                }

                cyclesProcessed++;
            }

            if (cyclesProcessed > 0)
            {
                await _context.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                await InvalidateRecurringAndProfitabilityCachesAsync(rule.TenantId, ct);
            }
            else
            {
                await tx.RollbackAsync(ct);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error auto-posting recurring expense {RuleId}", ruleId);
        }
        finally
        {
            await releaseLock();
        }
    }

    private async Task<(ExpenseVoucherDto? Voucher, string? ErrorCode)> PostExpenseVoucherForCycleAsync(
        RecurringExpense rule,
        DateTimeOffset cycleDate,
        decimal amount,
        string? customNotes,
        Guid? preferredCashBoxId,
        string actor,
        string auditAction,
        CancellationToken ct,
        DateTimeOffset? previousNextDueDate = null,
        DateTimeOffset? previousLastRunDate = null,
        string? paymentSourceOverride = null,
        string? shiftId = null,
        Guid? resolvedBranchId = null)
    {
        var tenantId = rule.TenantId;
        var normCategory = (rule.Category ?? string.Empty).Trim();
        var paymentSource = ExpensePaymentSources.Normalize(
            string.IsNullOrWhiteSpace(paymentSourceOverride) ? rule.PaymentSource : paymentSourceOverride);

        if (paymentSource == ExpensePaymentSources.CashDrawer && !string.IsNullOrWhiteSpace(shiftId))
        {
            var cleanShift = shiftId.Trim();
            Guid.TryParse(cleanShift, out var shiftGuid);
            var matchedShift = await _context.CashierShifts
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(s =>
                    (!tenantId.HasValue || s.TenantId == tenantId) &&
                    (s.ShiftCode == cleanShift || (shiftGuid != Guid.Empty && s.Id == shiftGuid)), ct);

            if (matchedShift == null || !string.Equals(matchedShift.Status, CashierShiftStatuses.Active, StringComparison.OrdinalIgnoreCase))
            {
                return (null, "ERR_EXPENSE_DRAWER_CLOSED");
            }
        }

        ExpenseCategory? category = null;
        if (rule.CategoryId.HasValue && rule.CategoryId.Value != Guid.Empty)
        {
            category = await _context.ExpenseCategories
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(c => c.Id == rule.CategoryId.Value && c.TenantId == tenantId, ct);
        }
        if (category == null && !string.IsNullOrWhiteSpace(normCategory))
        {
            category = await _context.ExpenseCategories
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(c => c.TenantId == tenantId && c.IsActive &&
                                          (c.Name.ToLower() == normCategory.ToLower() || c.Code.ToLower() == normCategory.ToLower()), ct);
        }

        var roundedAmount = Math.Round(amount, 4, MidpointRounding.AwayFromZero);
        CashBox? cashBox = null;
        Func<Task> releaseTreasuryLock = () => Task.CompletedTask;

        try
        {
            if (ExpensePaymentSources.RequiresCashBox(paymentSource))
            {
                Guid? targetBoxId = preferredCashBoxId ?? rule.CashBoxId;
                if (!targetBoxId.HasValue || targetBoxId.Value == Guid.Empty)
                {
                    var branchScope = rule.BranchId ?? resolvedBranchId;
                    targetBoxId = await _context.CashBoxes
                        .IgnoreQueryFilters()
                        .Where(cb => cb.TenantId == tenantId && cb.IsActive && (!branchScope.HasValue || cb.BranchId == branchScope))
                        .OrderByDescending(cb => cb.IsDefaultPos)
                        .ThenBy(cb => cb.Code)
                        .Select(cb => (Guid?)cb.Id)
                        .FirstOrDefaultAsync(ct);
                }

                if (!targetBoxId.HasValue || targetBoxId.Value == Guid.Empty)
                {
                    return (null, "ERR_EXPENSE_ACCOUNT_NOT_FOUND");
                }

                var (treasuryLocked, relTreasury) = await AcquireNamedRedisLockAsync(
                    GetTreasuryLockKey(tenantId, targetBoxId.Value),
                    ct);
                if (!treasuryLocked)
                {
                    return (null, "ERR_CONCURRENCY_LOCK_TIMEOUT");
                }
                releaseTreasuryLock = relTreasury;

                cashBox = await _context.CashBoxes
                    .FromSqlInterpolated($@"SELECT * FROM cash_boxes WHERE id = {targetBoxId.Value} AND tenant_id = {tenantId} AND is_active = true FOR UPDATE")
                    .IgnoreQueryFilters()
                    .SingleOrDefaultAsync(ct);

                if (cashBox == null)
                {
                    return (null, "ERR_EXPENSE_ACCOUNT_NOT_FOUND");
                }

                if (cashBox.CurrentBalance < roundedAmount)
                {
                    return (null, "ERR_INSUFFICIENT_TREASURY_BALANCE");
                }

                cashBox.CurrentBalance = Math.Round(cashBox.CurrentBalance - roundedAmount, 4, MidpointRounding.AwayFromZero);
                cashBox.UpdatedAt = DateTime.UtcNow;
            }

            var voucherNumber = (_sequenceGenerator != null && tenantId.HasValue && tenantId.Value != Guid.Empty)
                ? await _sequenceGenerator.NextCodeAsync(tenantId.Value, SequenceEntityType.PaymentVoucher, ct)
                : $"RECV-{cycleDate:yyyyMMdd}-{rule.Id.ToString("N")[..4].ToUpperInvariant()}";

            var mergedNotes = string.IsNullOrWhiteSpace(customNotes)
                ? rule.Title + (string.IsNullOrWhiteSpace(rule.Notes) ? "" : $" — {rule.Notes}")
                : $"{rule.Title} — {customNotes.Trim()}";

            var paymentMethod = paymentSource switch
            {
                ExpensePaymentSources.BankAccount => "BANK_TRANSFER",
                ExpensePaymentSources.EWallet => "EWALLET",
                ExpensePaymentSources.OwnerLoan => "OWNER_LOAN",
                ExpensePaymentSources.External => "EXTERNAL",
                _ => "CASH"
            };

            var nowUtc = DateTime.UtcNow;
            var voucher = new ExpenseVoucher
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                BranchId = rule.BranchId ?? cashBox?.BranchId ?? resolvedBranchId,
                VoucherNumber = voucherNumber,
                VoucherDate = cycleDate.UtcDateTime,
                ExpenseCategoryId = category?.Id,
                CashBoxId = cashBox?.Id,
                Amount = roundedAmount,
                Currency = cashBox?.Currency ?? "IQD",
                ExchangeRate = 1.0000m,
                BaseCurrencyAmount = roundedAmount,
                PaymentMethod = paymentMethod,
                PaymentSource = paymentSource,
                ShiftId = string.IsNullOrWhiteSpace(shiftId) ? null : shiftId.Trim(),
                BeneficiaryName = rule.Title,
                Status = "APPROVED",
                ApprovedBy = actor,
                ApprovedAt = nowUtc,
                RecurringExpenseId = rule.Id,
                Notes = mergedNotes.Length > 500 ? mergedNotes[..500] : mergedNotes,
                CreatedBy = actor,
                CreatedAt = nowUtc,
                UpdatedAt = nowUtc
            };

            _context.ExpenseVouchers.Add(voucher);

            if (cashBox != null)
            {
                _context.TreasuryTransactions.Add(new TreasuryTransaction
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    BranchId = voucher.BranchId ?? cashBox.BranchId,
                    CashBoxId = cashBox.Id,
                    ExpenseVoucherId = voucher.Id,
                    TransactionType = "PAYMENT",
                    Amount = roundedAmount,
                    BalanceAfter = cashBox.CurrentBalance,
                    ReferenceNumber = voucher.VoucherNumber,
                    Notes = voucher.Notes,
                    CreatedBy = actor,
                    CreatedAt = DateTimeOffset.UtcNow
                });
            }

            _context.AuditLogs.Add(new AuditLog
            {
                TenantId = tenantId,
                UserId = actor,
                Username = actor,
                Action = auditAction,
                EntityName = "recurring_expenses",
                EntityId = rule.Id.ToString(),
                OldValues = JsonSerializer.Serialize(new
                {
                    NextDueDate = previousNextDueDate,
                    LastRunDate = previousLastRunDate
                }),
                NewValues = JsonSerializer.Serialize(new
                {
                    VoucherId = voucher.Id,
                    VoucherNumber = voucher.VoucherNumber,
                    Amount = voucher.Amount,
                    PaymentSource = paymentSource,
                    ShiftId = voucher.ShiftId,
                    CashBoxId = cashBox?.Id,
                    CashBoxBalanceAfter = cashBox?.CurrentBalance,
                    CycleDate = cycleDate.UtcDateTime.Date,
                    NextDueDate = rule.NextDueDate,
                    LastRunDate = rule.LastExecutedDate
                }),
                Timestamp = DateTimeOffset.UtcNow
            });

            var dto = new ExpenseVoucherDto(
                voucher.Id,
                voucher.VoucherNumber,
                voucher.VoucherDate,
                voucher.ExpenseCategoryId,
                category?.Name ?? normCategory,
                voucher.CashBoxId,
                cashBox?.Name,
                voucher.Amount,
                voucher.Currency,
                voucher.ExchangeRate,
                voucher.BaseCurrencyAmount,
                voucher.PaymentMethod,
                voucher.BeneficiaryName,
                voucher.Status,
                voucher.ApprovedBy,
                voucher.ApprovedAt,
                voucher.Notes,
                voucher.ReceiptReference,
                voucher.CreatedBy,
                voucher.CreatedAt,
                null,
                null,
                null,
                ExpenseGroupTypes.Normalize(category?.GroupType),
                category?.Code ?? string.Empty,
                voucher.BranchId,
                voucher.PaymentSource,
                voucher.ShiftId);
            return (dto, null);
        }
        finally
        {
            await releaseTreasuryLock();
        }
    }

    private async Task<(bool Acquired, Func<Task> Release)> AcquireRuleLockAsync(Guid ruleId, CancellationToken ct) =>
        await AcquireNamedRedisLockAsync($"lock:recurring-expense:{ruleId:N}", ct);

    private async Task<(bool Acquired, Func<Task> Release)> AcquireNamedRedisLockAsync(string lockKey, CancellationToken ct)
    {
        if (_redis != null && _redis.IsConnected)
        {
            var db = _redis.GetDatabase();
            var lockToken = Guid.NewGuid().ToString("N");
            var acquired = await db.LockTakeAsync(lockKey, lockToken, LockExpiry);
            if (!acquired)
            {
                return (false, () => Task.CompletedTask);
            }

            return (true, async () =>
            {
                try
                {
                    await db.LockReleaseAsync(lockKey, lockToken);
                }
                catch
                {
                    // Lock TTL expires automatically
                }
            });
        }

        return (true, () => Task.CompletedTask);
    }

    private static string? ValidateRequest(UpsertRecurringExpenseRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Title))
        {
            return "ERR_RECURRING_TITLE_REQUIRED";
        }
        if (request.Amount <= 0)
        {
            return "ERR_INVALID_RECURRING_AMOUNT";
        }

        var freq = NormalizeFrequency(request.Frequency);
        if (freq is not (RecurringExpenseFrequency.Monthly or RecurringExpenseFrequency.Weekly or RecurringExpenseFrequency.Yearly or RecurringExpenseFrequency.CustomDays))
        {
            return "ERR_INVALID_RECURRING_SCHEDULE";
        }

        if (request.DayOfMonth.HasValue && (request.DayOfMonth < 1 || request.DayOfMonth > 31))
        {
            return "ERR_INVALID_RECURRING_SCHEDULE";
        }
        if (request.DayOfWeek.HasValue && (request.DayOfWeek < 0 || request.DayOfWeek > 6))
        {
            return "ERR_INVALID_RECURRING_SCHEDULE";
        }
        if (freq == RecurringExpenseFrequency.CustomDays && (request.IntervalDays ?? 0) < 1)
        {
            return "ERR_INVALID_RECURRING_SCHEDULE";
        }

        return null;
    }

    private static string NormalizeFrequency(string? raw)
    {
        return (raw ?? string.Empty).Trim() switch
        {
            var s when s.Equals(RecurringExpenseFrequency.Weekly, StringComparison.OrdinalIgnoreCase) => RecurringExpenseFrequency.Weekly,
            var s when s.Equals(RecurringExpenseFrequency.Yearly, StringComparison.OrdinalIgnoreCase) => RecurringExpenseFrequency.Yearly,
            var s when s.Equals(RecurringExpenseFrequency.CustomDays, StringComparison.OrdinalIgnoreCase) => RecurringExpenseFrequency.CustomDays,
            _ => RecurringExpenseFrequency.Monthly
        };
    }

    private static string NormalizeExecutionMode(string? raw)
    {
        return string.Equals(raw?.Trim(), RecurringExpenseExecutionMode.AutoPost, StringComparison.OrdinalIgnoreCase)
            ? RecurringExpenseExecutionMode.AutoPost
            : RecurringExpenseExecutionMode.RemindAndConfirm;
    }

    private static DateTimeOffset NormalizeUtcDate(DateTimeOffset input)
    {
        var utc = input.ToUniversalTime();
        return new DateTimeOffset(utc.Year, utc.Month, utc.Day, 0, 0, 0, TimeSpan.Zero);
    }

    public static DateTimeOffset ComputeInitialNextDueDate(
        string frequency,
        int? dayOfMonth,
        int? dayOfWeek,
        int? intervalDays,
        DateTimeOffset referenceNow)
    {
        var today = new DateTimeOffset(referenceNow.Year, referenceNow.Month, referenceNow.Day, 0, 0, 0, TimeSpan.Zero);

        switch (frequency)
        {
            case RecurringExpenseFrequency.Monthly:
            {
                var targetDay = Math.Clamp(dayOfMonth ?? today.Day, 1, 31);
                var daysInCurrentMonth = DateTime.DaysInMonth(today.Year, today.Month);
                var currentMonthDue = new DateTimeOffset(today.Year, today.Month, Math.Min(targetDay, daysInCurrentMonth), 0, 0, 0, TimeSpan.Zero);
                if (currentMonthDue >= today)
                {
                    return currentMonthDue;
                }
                var nextMonth = today.AddMonths(1);
                var daysInNext = DateTime.DaysInMonth(nextMonth.Year, nextMonth.Month);
                return new DateTimeOffset(nextMonth.Year, nextMonth.Month, Math.Min(targetDay, daysInNext), 0, 0, 0, TimeSpan.Zero);
            }
            case RecurringExpenseFrequency.Weekly:
            {
                var targetDow = (DayOfWeek)Math.Clamp(dayOfWeek ?? (int)today.DayOfWeek, 0, 6);
                var delta = ((int)targetDow - (int)today.DayOfWeek + 7) % 7;
                return today.AddDays(delta);
            }
            case RecurringExpenseFrequency.Yearly:
            {
                var targetDay = Math.Clamp(dayOfMonth ?? today.Day, 1, 31);
                var daysInMonth = DateTime.DaysInMonth(today.Year, today.Month);
                var thisYear = new DateTimeOffset(today.Year, today.Month, Math.Min(targetDay, daysInMonth), 0, 0, 0, TimeSpan.Zero);
                if (thisYear >= today) return thisYear;
                var nextYear = today.AddYears(1);
                var daysInNextYearMonth = DateTime.DaysInMonth(nextYear.Year, nextYear.Month);
                return new DateTimeOffset(nextYear.Year, nextYear.Month, Math.Min(targetDay, daysInNextYearMonth), 0, 0, 0, TimeSpan.Zero);
            }
            case RecurringExpenseFrequency.CustomDays:
            default:
            {
                var interval = Math.Max(1, intervalDays ?? 30);
                return today.AddDays(interval);
            }
        }
    }

    public static DateTimeOffset AdvanceNextCycleAfterManualExecution(RecurringExpense rule, DateTime todayLocalDate)
    {
        var todayUtc = DateTime.SpecifyKind(todayLocalDate.Date, DateTimeKind.Utc);
        var nextCycle = AdvanceCycle(rule, rule.NextDueDate);
        var guard = 0;
        while (nextCycle.UtcDateTime.Date <= todayUtc && guard < 1200)
        {
            nextCycle = AdvanceCycle(rule, nextCycle);
            guard++;
        }
        return nextCycle;
    }

    public static DateTimeOffset AdvanceCycle(RecurringExpense rule, DateTimeOffset currentDueDate)
    {
        var date = NormalizeUtcDate(currentDueDate);
        switch (rule.Frequency)
        {
            case RecurringExpenseFrequency.Monthly:
            {
                var nextMonth = date.AddMonths(1);
                var targetDay = Math.Clamp(rule.DayOfMonth ?? date.Day, 1, 31);
                var maxDays = DateTime.DaysInMonth(nextMonth.Year, nextMonth.Month);
                return new DateTimeOffset(nextMonth.Year, nextMonth.Month, Math.Min(targetDay, maxDays), 0, 0, 0, TimeSpan.Zero);
            }
            case RecurringExpenseFrequency.Weekly:
                return date.AddDays(7);
            case RecurringExpenseFrequency.Yearly:
            {
                var nextYear = date.AddYears(1);
                var targetDay = Math.Clamp(rule.DayOfMonth ?? date.Day, 1, 31);
                var maxDays = DateTime.DaysInMonth(nextYear.Year, nextYear.Month);
                return new DateTimeOffset(nextYear.Year, nextYear.Month, Math.Min(targetDay, maxDays), 0, 0, 0, TimeSpan.Zero);
            }
            case RecurringExpenseFrequency.CustomDays:
            default:
                return date.AddDays(Math.Max(1, rule.IntervalDays ?? 30));
        }
    }

    private async Task<Dictionary<string, decimal>> LoadCategoryCapsAsync(CancellationToken ct)
    {
        var cats = await _context.ExpenseCategories
            .AsNoTracking()
            .Where(c => c.IsActive && c.MonthlyBudgetCap > 0)
            .Select(c => new { c.Code, c.Name, c.MonthlyBudgetCap })
            .ToListAsync(ct);

        var dict = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in cats)
        {
            if (!string.IsNullOrWhiteSpace(c.Name)) dict[c.Name.Trim()] = c.MonthlyBudgetCap;
            if (!string.IsNullOrWhiteSpace(c.Code)) dict[c.Code.Trim()] = c.MonthlyBudgetCap;
        }
        return dict;
    }

    public static decimal ComputeProjectedMonthlyAmount(decimal amount, string frequency, int? intervalDays)
    {
        return frequency switch
        {
            RecurringExpenseFrequency.Weekly => Math.Round(amount * 4m, 4, MidpointRounding.AwayFromZero),
            RecurringExpenseFrequency.Yearly => Math.Round(amount / 12m, 4, MidpointRounding.AwayFromZero),
            RecurringExpenseFrequency.CustomDays => Math.Round(amount * (30m / Math.Max(1, intervalDays ?? 30)), 4, MidpointRounding.AwayFromZero),
            _ => Math.Round(amount, 4, MidpointRounding.AwayFromZero)
        };
    }

    private static RecurringExpenseDto MapDto(
        RecurringExpense entity,
        DateTime todayUtc,
        Dictionary<string, decimal>? categoryCaps = null)
    {
        var projected = ComputeProjectedMonthlyAmount(entity.Amount, entity.Frequency, entity.IntervalDays);
        decimal? cap = null;
        if (categoryCaps != null && !string.IsNullOrWhiteSpace(entity.Category) &&
            categoryCaps.TryGetValue(entity.Category.Trim(), out var foundCap) && foundCap > 0)
        {
            cap = foundCap;
        }

        return new RecurringExpenseDto
        {
            Id = entity.Id,
            BranchId = entity.BranchId,
            CategoryId = entity.CategoryId,
            CashBoxId = entity.CashBoxId,
            PaymentSource = entity.PaymentSource,
            AutoPostEnabled = entity.AutoPostEnabled || entity.ExecutionMode == RecurringExpenseExecutionMode.AutoPost,
            Title = entity.Title,
            Category = entity.Category,
            Amount = entity.Amount,
            Frequency = entity.Frequency,
            DayOfMonth = entity.DayOfMonth,
            DayOfWeek = entity.DayOfWeek,
            IntervalDays = entity.IntervalDays,
            NextDueDate = entity.NextDueDate,
            LastExecutedDate = entity.LastExecutedDate,
            ExecutionMode = entity.ExecutionMode,
            IsActive = entity.IsActive,
            IsDue = entity.IsActive && !entity.IsDeleted && entity.NextDueDate.UtcDateTime.Date <= todayUtc.Date,
            ProjectedMonthlyAmount = projected,
            CategoryMonthlyBudgetCap = cap,
            ExceedsMonthlyCap = cap.HasValue && cap.Value > 0 && projected > cap.Value,
            Notes = entity.Notes,
            CreatedAt = entity.CreatedAt,
            UpdatedAt = entity.UpdatedAt
        };
    }
}

public class RecurringExpenseBackgroundWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<RecurringExpenseBackgroundWorker> _logger;

    public RecurringExpenseBackgroundWorker(
        IServiceScopeFactory scopeFactory,
        ILogger<RecurringExpenseBackgroundWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Initial delay so DB schema initialization completes first
        await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var processor = scope.ServiceProvider.GetRequiredService<IRecurringExpenseService>();
                await processor.ProcessDueAutoPostRulesAsync(null, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "RecurringExpenseBackgroundWorker cycle encountered an error.");
            }

            await Task.Delay(TimeSpan.FromMinutes(30), stoppingToken);
        }
    }
}
