using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;

namespace ERP.Warehouse.Api.Services;

public interface IShiftAutomationService
{
    Task<ApiResponse<ShiftConfigurationDto>> GetConfigurationAsync(Guid tenantId, Guid? branchId, CancellationToken ct = default);
    Task<ApiResponse<ShiftConfigurationDto>> UpdateConfigurationAsync(Guid tenantId, UpdateShiftConfigurationRequest request, string? actorName, CancellationToken ct = default);
    Task<ApiResponse<ActiveShiftStatusDto>> GetActiveShiftStatusAsync(Guid tenantId, Guid? branchId, CancellationToken ct = default);
    Task<ApiResponse<ShiftAuditRecordDto>> OpenShiftManuallyAsync(Guid tenantId, OpenShiftApiRequest request, string? actorId, string? actorName, CancellationToken ct = default);
    Task<ApiResponse<ShiftAuditRecordDto>> CloseShiftManuallyAsync(Guid tenantId, CloseShiftApiRequest request, string? actorName, CancellationToken ct = default);
    Task<ApiResponse<ShiftAuditRecordDto>> ReconcileAutoClosedShiftAsync(Guid tenantId, Guid shiftEntityId, ReconcileShiftRequest request, string? actorName, CancellationToken ct = default);
    Task<ApiResponse<List<ShiftAuditRecordDto>>> GetShiftHistoryAsync(Guid tenantId, Guid? branchId, int page, int pageSize, CancellationToken ct = default);
    Task<ApiResponse<CashierShift>> EnsureActiveShiftForPosCheckoutAsync(Guid tenantId, Guid? branchId, string? actorId, string? actorName, CancellationToken ct = default);
    Task<CashierShift?> FindShiftAsync(Guid tenantId, string shiftIdOrCode, CancellationToken ct = default);
    Task<CashierShift?> FindActiveShiftAsync(Guid tenantId, Guid? branchId, CancellationToken ct = default);
    Task<ShiftBreakdownSummaryDto> GetShiftSummaryAsync(Guid tenantId, CashierShift shift, CancellationToken ct = default);
    Task ProcessAllTenantsDueTransitionsAsync(CancellationToken ct = default);
}

public sealed record ShiftWindowEvaluation(
    bool IsWithinWindow,
    bool CrossesMidnight,
    DateTimeOffset? WindowStartUtc,
    DateTimeOffset? WindowEndUtc
);

public class ShiftAutomationService : IShiftAutomationService
{
    private readonly AppDbContext _context;
    private readonly IAuditLogService _auditLogService;
    private readonly ILogger<ShiftAutomationService> _logger;

    public ShiftAutomationService(
        AppDbContext context,
        IAuditLogService auditLogService,
        ILogger<ShiftAutomationService> logger)
    {
        _context = context;
        _auditLogService = auditLogService;
        _logger = logger;
    }

    public static TimeZoneInfo ResolveTimeZone(string? timezoneId)
    {
        var candidate = string.IsNullOrWhiteSpace(timezoneId) ? "Asia/Baghdad" : timezoneId.Trim();
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(candidate);
        }
        catch
        {
            if (string.Equals(candidate, "Asia/Baghdad", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    return TimeZoneInfo.FindSystemTimeZoneById("Arabic Standard Time");
                }
                catch
                {
                    // Fall through to fixed UTC+3 Baghdad offset
                }
            }

            return TimeZoneInfo.CreateCustomTimeZone("Baghdad", TimeSpan.FromHours(3), "Asia/Baghdad", "Asia/Baghdad");
        }
    }

    public static ShiftWindowEvaluation EvaluateScheduleWindow(
        DateTimeOffset nowUtc,
        TimeOnly openTime,
        TimeOnly closeTime,
        string? timezoneId)
    {
        var tz = ResolveTimeZone(timezoneId);
        var localNow = TimeZoneInfo.ConvertTime(nowUtc, tz).DateTime;
        var localDate = DateOnly.FromDateTime(localNow);
        var localTime = TimeOnly.FromDateTime(localNow);
        bool crossesMidnight = closeTime < openTime;

        DateTime windowStartLocal;
        DateTime windowEndLocal;
        bool isWithin;

        if (!crossesMidnight)
        {
            // Same-day shift window: [today OpenTime, today CloseTime)
            windowStartLocal = localDate.ToDateTime(openTime);
            windowEndLocal = localDate.ToDateTime(closeTime);
            isWithin = localTime >= openTime && localTime < closeTime;
        }
        else
        {
            // Cross-midnight continuous window (e.g. 10:00 -> 01:30 next day)
            if (localTime >= openTime)
            {
                windowStartLocal = localDate.ToDateTime(openTime);
                windowEndLocal = localDate.AddDays(1).ToDateTime(closeTime);
                isWithin = true;
            }
            else if (localTime < closeTime)
            {
                windowStartLocal = localDate.AddDays(-1).ToDateTime(openTime);
                windowEndLocal = localDate.ToDateTime(closeTime);
                isWithin = true;
            }
            else
            {
                // Outside hours between today's CloseTime and today's next OpenTime
                windowStartLocal = localDate.ToDateTime(openTime);
                windowEndLocal = localDate.AddDays(1).ToDateTime(closeTime);
                isWithin = false;
            }
        }

        var startUtc = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(windowStartLocal, DateTimeKind.Unspecified), tz), TimeSpan.Zero);
        var endUtc = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(windowEndLocal, DateTimeKind.Unspecified), tz), TimeSpan.Zero);

        return new ShiftWindowEvaluation(isWithin, crossesMidnight, startUtc, endUtc);
    }

    private async Task<ShiftConfiguration?> LoadEffectiveConfigAsync(Guid tenantId, Guid? branchId, bool asNoTracking, CancellationToken ct)
    {
        var query = _context.ShiftConfigurations
            .IgnoreQueryFilters()
            .Where(c => c.TenantId == tenantId);

        if (asNoTracking)
        {
            query = query.AsNoTracking();
        }

        var configs = await query.ToListAsync(ct);
        if (branchId.HasValue && branchId.Value != Guid.Empty)
        {
            var branchSpecific = configs.FirstOrDefault(c => c.BranchId == branchId.Value);
            if (branchSpecific != null) return branchSpecific;
        }

        return configs.FirstOrDefault(c => c.BranchId == null);
    }

    private ShiftConfigurationDto MapConfigDto(ShiftConfiguration? cfg, Guid? branchId)
    {
        var effective = cfg ?? new ShiftConfiguration
        {
            BranchId = branchId,
            ShiftMode = ShiftAutomationModes.Manual,
            AutoOpenTime = new TimeOnly(9, 0),
            AutoCloseTime = new TimeOnly(23, 30),
            AutoOpeningBalancePolicy = ShiftOpeningBalancePolicies.CarryOverExpected,
            FixedOpeningAmount = 0m,
            AllowManualOverride = true,
            Timezone = "Asia/Baghdad"
        };

        var eval = EvaluateScheduleWindow(DateTimeOffset.UtcNow, effective.AutoOpenTime, effective.AutoCloseTime, effective.Timezone);

        return new ShiftConfigurationDto
        {
            Id = cfg?.Id,
            BranchId = effective.BranchId,
            ShiftMode = effective.ShiftMode,
            AutoOpenTime = effective.AutoOpenTime.ToString("HH:mm", CultureInfo.InvariantCulture),
            AutoCloseTime = effective.AutoCloseTime.ToString("HH:mm", CultureInfo.InvariantCulture),
            AutoOpeningBalancePolicy = effective.AutoOpeningBalancePolicy,
            FixedOpeningAmount = effective.FixedOpeningAmount,
            AllowManualOverride = effective.AllowManualOverride,
            Timezone = effective.Timezone,
            CrossesMidnight = eval.CrossesMidnight,
            IsWithinScheduledWindow = eval.IsWithinWindow,
            CurrentWindowOpenAt = eval.WindowStartUtc,
            CurrentWindowCloseAt = eval.WindowEndUtc,
            UpdatedAt = cfg?.UpdatedAt
        };
    }

    private static ShiftAuditRecordDto MapShiftDto(CashierShift s, string? timezoneId = "Asia/Baghdad")
    {
        var tz = ResolveTimeZone(timezoneId);
        var localOpen = TimeZoneInfo.ConvertTime(s.OpenedAt, tz).DateTime;
        DateTime? localClose = s.ClosedAt.HasValue
            ? TimeZoneInfo.ConvertTime(s.ClosedAt.Value, tz).DateTime
            : null;

        var endPoint = s.ClosedAt ?? DateTimeOffset.UtcNow;
        var span = endPoint > s.OpenedAt ? endPoint - s.OpenedAt : TimeSpan.Zero;
        var totalHours = (int)span.TotalHours;
        var durationStr = $"{totalHours:D2}:{span.Minutes:D2}";

        var counted = s.ActualCountedCash ?? 0m;
        var diff = s.Variance ?? (s.Status == CashierShiftStatuses.Active ? 0m : counted - s.ExpectedCash);

        return new ShiftAuditRecordDto
        {
            Id = s.ShiftCode,
            ShiftEntityId = s.Id,
            ZReportNumber = s.ZReportNumber ?? string.Empty,
            CashierName = s.CashierName,
            TerminalId = s.TerminalId,
            OpenedAt = s.OpenedAt.UtcDateTime,
            ClosedAt = s.ClosedAt?.UtcDateTime,
            StartTime = localOpen.ToString("yyyy/MM/dd hh:mm tt", CultureInfo.InvariantCulture),
            EndTime = localClose.HasValue ? localClose.Value.ToString("yyyy/MM/dd hh:mm tt", CultureInfo.InvariantCulture) : string.Empty,
            Duration = durationStr,
            OpeningFloat = s.OpeningFloat,
            CashSales = s.CashSales,
            CardSales = s.CardSales,
            ZainCashSales = s.ZainCashSales,
            QiCardSales = s.QiCardSales,
            PettyExpenses = s.PettyExpenses,
            ExpectedCash = s.ExpectedCash,
            ActualCash = counted,
            ActualCountedCash = s.ActualCountedCash,
            Difference = diff,
            Variance = s.Variance,
            Status = s.Status,
            OpenTrigger = s.OpenTrigger,
            CloseTrigger = s.CloseTrigger,
            ScheduledOpenAt = s.ScheduledOpenAt,
            ScheduledCloseAt = s.ScheduledCloseAt,
            ReconciledBy = s.ReconciledBy,
            ReconciledAt = s.ReconciledAt,
            ReconciliationNotes = s.ReconciliationNotes
        };
    }

    public async Task<ApiResponse<ShiftConfigurationDto>> GetConfigurationAsync(Guid tenantId, Guid? branchId, CancellationToken ct = default)
    {
        var cfg = await LoadEffectiveConfigAsync(tenantId, branchId, asNoTracking: true, ct);
        return ApiResponse<ShiftConfigurationDto>.Ok(MapConfigDto(cfg, branchId));
    }

    public async Task<ApiResponse<ShiftConfigurationDto>> UpdateConfigurationAsync(
        Guid tenantId,
        UpdateShiftConfigurationRequest request,
        string? actorName,
        CancellationToken ct = default)
    {
        if (request == null)
        {
            return ApiResponse<ShiftConfigurationDto>.Fail("ERR_INVALID_SHIFT_SCHEDULE", "POS");
        }

        var normalizedMode = string.Equals(request.ShiftMode?.Trim(), ShiftAutomationModes.Automatic, StringComparison.OrdinalIgnoreCase)
            ? ShiftAutomationModes.Automatic
            : string.Equals(request.ShiftMode?.Trim(), ShiftAutomationModes.Manual, StringComparison.OrdinalIgnoreCase)
                ? ShiftAutomationModes.Manual
                : string.Empty;

        if (string.IsNullOrEmpty(normalizedMode))
        {
            return ApiResponse<ShiftConfigurationDto>.Fail("ERR_INVALID_SHIFT_SCHEDULE", "POS");
        }

        var normalizedPolicy = request.AutoOpeningBalancePolicy?.Trim() switch
        {
            var p when string.Equals(p, ShiftOpeningBalancePolicies.CarryOverExpected, StringComparison.OrdinalIgnoreCase) => ShiftOpeningBalancePolicies.CarryOverExpected,
            var p when string.Equals(p, ShiftOpeningBalancePolicies.FixedFloat, StringComparison.OrdinalIgnoreCase) => ShiftOpeningBalancePolicies.FixedFloat,
            var p when string.Equals(p, ShiftOpeningBalancePolicies.Zero, StringComparison.OrdinalIgnoreCase) => ShiftOpeningBalancePolicies.Zero,
            _ => string.Empty
        };

        if (string.IsNullOrEmpty(normalizedPolicy) || request.FixedOpeningAmount < 0m)
        {
            return ApiResponse<ShiftConfigurationDto>.Fail("ERR_INVALID_SHIFT_SCHEDULE", "POS");
        }

        if (!TimeOnly.TryParseExact(request.AutoOpenTime?.Trim(), new[] { "HH:mm", "H:mm", "HH:mm:ss" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var openTime)
            || !TimeOnly.TryParseExact(request.AutoCloseTime?.Trim(), new[] { "HH:mm", "H:mm", "HH:mm:ss" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var closeTime))
        {
            return ApiResponse<ShiftConfigurationDto>.Fail("ERR_INVALID_SHIFT_SCHEDULE", "POS");
        }

        if (openTime == closeTime)
        {
            return ApiResponse<ShiftConfigurationDto>.Fail("ERR_INVALID_SHIFT_SCHEDULE", "POS");
        }

        var tzId = string.IsNullOrWhiteSpace(request.Timezone) ? "Asia/Baghdad" : request.Timezone.Trim();
        // Validate timezone resolves cleanly
        _ = ResolveTimeZone(tzId);

        var branchId = request.BranchId.HasValue && request.BranchId.Value != Guid.Empty ? request.BranchId : null;

        await using var tx = await _context.Database.BeginTransactionAsync(ct);

        var existing = await _context.ShiftConfigurations
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.TenantId == tenantId && c.BranchId == branchId, ct);

        object? oldValues = existing == null ? null : new
        {
            existing.ShiftMode,
            AutoOpenTime = existing.AutoOpenTime.ToString("HH:mm", CultureInfo.InvariantCulture),
            AutoCloseTime = existing.AutoCloseTime.ToString("HH:mm", CultureInfo.InvariantCulture),
            existing.AutoOpeningBalancePolicy,
            existing.FixedOpeningAmount,
            existing.AllowManualOverride
        };

        if (existing == null)
        {
            existing = new ShiftConfiguration
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                BranchId = branchId,
                CreatedAt = DateTimeOffset.UtcNow
            };
            _context.ShiftConfigurations.Add(existing);
        }

        existing.ShiftMode = normalizedMode;
        existing.AutoOpenTime = openTime;
        existing.AutoCloseTime = closeTime;
        existing.AutoOpeningBalancePolicy = normalizedPolicy;
        existing.FixedOpeningAmount = Math.Round(request.FixedOpeningAmount, 4, MidpointRounding.AwayFromZero);
        existing.AllowManualOverride = request.AllowManualOverride;
        existing.Timezone = tzId;
        existing.UpdatedAt = DateTimeOffset.UtcNow;

        _auditLogService.QueueLog(
            action: "SHIFT_CONFIG_UPDATED",
            entityName: "shift_configurations",
            entityId: existing.Id.ToString(),
            oldValues: oldValues,
            newValues: new
            {
                existing.ShiftMode,
                AutoOpenTime = existing.AutoOpenTime.ToString("HH:mm", CultureInfo.InvariantCulture),
                AutoCloseTime = existing.AutoCloseTime.ToString("HH:mm", CultureInfo.InvariantCulture),
                existing.AutoOpeningBalancePolicy,
                existing.FixedOpeningAmount,
                existing.AllowManualOverride
            },
            tenantIdOverride: tenantId,
            usernameOverride: actorName);

        await _context.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        // If switched to Automatic and currently inside window, reconcile immediately so UI sees live status right away
        if (existing.ShiftMode == ShiftAutomationModes.Automatic)
        {
            await ReconcileScheduleForTenantAsync(tenantId, branchId, ct);
        }

        return ApiResponse<ShiftConfigurationDto>.Ok(MapConfigDto(existing, branchId));
    }

    public async Task<ApiResponse<ActiveShiftStatusDto>> GetActiveShiftStatusAsync(Guid tenantId, Guid? branchId, CancellationToken ct = default)
    {
        var cfg = await LoadEffectiveConfigAsync(tenantId, branchId, asNoTracking: true, ct);
        if (cfg?.ShiftMode == ShiftAutomationModes.Automatic)
        {
            await ReconcileScheduleForTenantAsync(tenantId, branchId, ct);
        }

        var cfgDto = MapConfigDto(cfg, branchId);
        var activeShift = await LoadActiveShiftAsync(tenantId, branchId, asNoTracking: true, ct);

        bool canCheckout;
        string? blockReason = null;

        if (activeShift != null)
        {
            canCheckout = true;
        }
        else if (cfgDto.ShiftMode == ShiftAutomationModes.Automatic && !cfgDto.IsWithinScheduledWindow)
        {
            canCheckout = false;
            blockReason = "ERR_OUTSIDE_SHIFT_HOURS";
        }
        else
        {
            canCheckout = false;
            blockReason = "ERR_NO_ACTIVE_SHIFT";
        }

        if (activeShift != null)
        {
            var liveTotals = await ComputeShiftFinancialsAsync(tenantId, activeShift, ct);
            var dto = MapShiftDto(activeShift, cfgDto.Timezone);
            dto.CashSales = liveTotals.CashSales;
            dto.CardSales = liveTotals.CardSales;
            dto.ZainCashSales = liveTotals.ZainCashSales;
            dto.QiCardSales = liveTotals.QiCardSales;
            dto.PettyExpenses = liveTotals.PettyExpenses;
            dto.ExpectedCash = liveTotals.ExpectedCash;

            return ApiResponse<ActiveShiftStatusDto>.Ok(new ActiveShiftStatusDto
            {
                Configuration = cfgDto,
                ActiveShift = dto,
                CanProcessPosCheckout = canCheckout,
                BlockReasonCode = blockReason
            });
        }

        return ApiResponse<ActiveShiftStatusDto>.Ok(new ActiveShiftStatusDto
        {
            Configuration = cfgDto,
            ActiveShift = null,
            CanProcessPosCheckout = canCheckout,
            BlockReasonCode = blockReason
        });
    }

    public async Task<ApiResponse<ShiftAuditRecordDto>> OpenShiftManuallyAsync(
        Guid tenantId,
        OpenShiftApiRequest request,
        string? actorId,
        string? actorName,
        CancellationToken ct = default)
    {
        if (request == null)
        {
            return ApiResponse<ShiftAuditRecordDto>.Fail("ERR_INVALID_PAYLOAD", "POS");
        }

        var currencyCode = string.IsNullOrWhiteSpace(request.CurrencyCode)
            ? "IQD"
            : request.CurrencyCode.Trim().ToUpperInvariant();

        if (request.OpeningFloat < 0m || (currencyCode == "IQD" && request.OpeningFloat % 250m != 0m))
        {
            return ApiResponse<ShiftAuditRecordDto>.Fail(
                "ERR_INVALID_CURRENCY_DENOMINATION",
                "POS",
                new Dictionary<string, object> { { "openingFloat", request.OpeningFloat }, { "step", 250 } });
        }

        var branchId = request.BranchId.HasValue && request.BranchId.Value != Guid.Empty ? request.BranchId : null;
        var cfg = await LoadEffectiveConfigAsync(tenantId, branchId, asNoTracking: true, ct);
        if (cfg?.ShiftMode == ShiftAutomationModes.Automatic)
        {
            await ReconcileScheduleForTenantAsync(tenantId, branchId, ct);
            if (!cfg.AllowManualOverride)
            {
                var window = EvaluateScheduleWindow(DateTimeOffset.UtcNow, cfg.AutoOpenTime, cfg.AutoCloseTime, cfg.Timezone);
                if (!window.IsWithinWindow)
                {
                    return ApiResponse<ShiftAuditRecordDto>.Fail("ERR_OUTSIDE_SHIFT_HOURS", "POS");
                }
            }
        }

        // The cashier is the authenticated user; a name sent by the client is not accepted.
        if (string.IsNullOrWhiteSpace(actorName))
        {
            return ApiResponse<ShiftAuditRecordDto>.Fail("ERR_USER_IDENTITY_REQUIRED", "AUTH");
        }
        var effectiveCashier = actorName.Trim();
        var terminalId = string.IsNullOrWhiteSpace(request.TerminalId) ? "POS-1" : request.TerminalId.Trim();

        await using var tx = await _context.Database.BeginTransactionAsync(ct);

        var existingActive = branchId.HasValue
            ? await _context.CashierShifts
                .FromSqlInterpolated($@"
                    SELECT * FROM cashier_shifts
                    WHERE tenant_id = {tenantId} AND status = {CashierShiftStatuses.Active}
                      AND (branch_id IS NULL OR branch_id = {branchId.Value})
                    FOR UPDATE")
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(ct)
            : await _context.CashierShifts
                .FromSqlInterpolated($@"
                    SELECT * FROM cashier_shifts
                    WHERE tenant_id = {tenantId} AND status = {CashierShiftStatuses.Active}
                    FOR UPDATE")
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(ct);

        if (existingActive != null)
        {
            return ApiResponse<ShiftAuditRecordDto>.Fail(
                "ERR_SHIFT_ALREADY_OPEN",
                "POS",
                new Dictionary<string, object> { { "shiftCode", existingActive.ShiftCode } });
        }

        var openedAt = DateTimeOffset.UtcNow;

        var shiftCode = await GenerateNextShiftCodeAsync(tenantId, openedAt, ct);
        DateTimeOffset? scheduledClose = null;
        DateTimeOffset? scheduledOpen = null;
        if (cfg?.ShiftMode == ShiftAutomationModes.Automatic)
        {
            var window = EvaluateScheduleWindow(openedAt, cfg.AutoOpenTime, cfg.AutoCloseTime, cfg.Timezone);
            if (window.IsWithinWindow)
            {
                scheduledOpen = window.WindowStartUtc;
                scheduledClose = window.WindowEndUtc;
            }
        }

        var entity = new CashierShift
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BranchId = branchId,
            ShiftCode = shiftCode,
            CashierId = actorId,
            CashierName = effectiveCashier,
            TerminalId = terminalId,
            Status = CashierShiftStatuses.Active,
            OpenTrigger = ShiftTriggerTypes.Manual,
            ScheduledOpenAt = scheduledOpen,
            ScheduledCloseAt = scheduledClose,
            OpeningFloat = Math.Round(request.OpeningFloat, 4, MidpointRounding.AwayFromZero),
            ExpectedCash = Math.Round(request.OpeningFloat, 4, MidpointRounding.AwayFromZero),
            OpenedAt = openedAt,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        _context.CashierShifts.Add(entity);
        _auditLogService.QueueLog(
            action: "SHIFT_OPEN",
            entityName: "cashier_shifts",
            entityId: entity.ShiftCode,
            oldValues: null,
            newValues: new
            {
                entity.ShiftCode,
                entity.CashierName,
                entity.TerminalId,
                entity.OpeningFloat,
                entity.OpenTrigger
            },
            tenantIdOverride: tenantId,
            userIdOverride: actorId,
            usernameOverride: effectiveCashier);

        try
        {
            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            return ApiResponse<ShiftAuditRecordDto>.Fail("ERR_SHIFT_ALREADY_OPEN", "POS");
        }

        return ApiResponse<ShiftAuditRecordDto>.Ok(MapShiftDto(entity, cfg?.Timezone));
    }

    public async Task<ApiResponse<ShiftAuditRecordDto>> CloseShiftManuallyAsync(
        Guid tenantId,
        CloseShiftApiRequest request,
        string? actorName,
        CancellationToken ct = default)
    {
        if (request == null)
        {
            return ApiResponse<ShiftAuditRecordDto>.Fail("ERR_INVALID_PAYLOAD", "POS");
        }

        // The client names the shift it is closing, so a stale screen cannot close a newer shift.
        if (string.IsNullOrWhiteSpace(request.ShiftId))
        {
            return ApiResponse<ShiftAuditRecordDto>.Fail("ERR_INVALID_SHIFT_ID", "POS");
        }

        if (string.IsNullOrWhiteSpace(actorName))
        {
            return ApiResponse<ShiftAuditRecordDto>.Fail("ERR_USER_IDENTITY_REQUIRED", "AUTH");
        }

        await using var tx = await _context.Database.BeginTransactionAsync(ct);

        // FOR UPDATE waits for every sale, expense and collection that holds the shift FOR SHARE
        // to commit, so the totals below include all of them and nothing new can join the shift.
        var reqCode = request.ShiftId.Trim();
        Guid.TryParse(reqCode, out var reqGuid);
        var shift = await _context.CashierShifts
            .FromSqlInterpolated($@"
                SELECT * FROM cashier_shifts
                WHERE tenant_id = {tenantId}
                  AND (shift_code = {reqCode} OR id = {reqGuid})
                FOR UPDATE")
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(ct);

        if (shift == null)
        {
            return ApiResponse<ShiftAuditRecordDto>.Fail("ERR_SHIFT_NOT_FOUND", "POS");
        }

        if (!string.Equals(shift.Status, CashierShiftStatuses.Active, StringComparison.OrdinalIgnoreCase))
        {
            return ApiResponse<ShiftAuditRecordDto>.Fail("ERR_SHIFT_ALREADY_CLOSED", "POS");
        }

        if (request.ActualCash < 0m)
        {
            return ApiResponse<ShiftAuditRecordDto>.Fail("ERR_INVALID_AMOUNT", "TREASURY");
        }

        var cfg = await LoadEffectiveConfigAsync(tenantId, shift.BranchId, asNoTracking: true, ct);
        var financials = await ComputeShiftFinancialsAsync(tenantId, shift, ct);

        var closedAt = DateTimeOffset.UtcNow;

        var zReport = await GenerateNextZReportNumberAsync(tenantId, closedAt, ct);
        var actualCounted = Math.Round(request.ActualCash, 4, MidpointRounding.AwayFromZero);
        var variance = Math.Round(actualCounted - financials.ExpectedCash, 4, MidpointRounding.AwayFromZero);
        var closedBy = actorName.Trim();

        // Fix B6: Cash sales were already posted to the treasury at checkout time.
        // Closing strictly records drawer figures, variance, and Z-Report without double-crediting cash boxes.
        shift.ZReportNumber = zReport;
        shift.CashSales = financials.CashSales;
        shift.CardSales = financials.CardSales;
        shift.ZainCashSales = financials.ZainCashSales;
        shift.QiCardSales = financials.QiCardSales;
        shift.PettyExpenses = financials.PettyExpenses;
        shift.ExpectedCash = financials.ExpectedCash;
        shift.ActualCountedCash = actualCounted;
        shift.Variance = variance;
        shift.Status = CashierShiftStatuses.Closed;
        shift.CloseTrigger = ShiftTriggerTypes.Manual;
        shift.ClosedAt = closedAt;
        shift.ReconciledBy = closedBy;
        shift.ReconciledAt = closedAt;
        shift.ReconciliationNotes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        shift.UpdatedAt = DateTimeOffset.UtcNow;

        _auditLogService.QueueLog(
            action: "SHIFT_CLOSE",
            entityName: "cashier_shifts",
            entityId: shift.ShiftCode,
            oldValues: new
            {
                shift.OpeningFloat,
                Status = CashierShiftStatuses.Active
            },
            newValues: new
            {
                shift.ZReportNumber,
                shift.CashierName,
                shift.CashSales,
                shift.CardSales,
                shift.ExpectedCash,
                ActualCountedCash = actualCounted,
                Variance = variance,
                shift.CloseTrigger
            },
            tenantIdOverride: tenantId,
            usernameOverride: closedBy);

        await _context.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return ApiResponse<ShiftAuditRecordDto>.Ok(MapShiftDto(shift, cfg?.Timezone));
    }

    public async Task<ApiResponse<ShiftAuditRecordDto>> ReconcileAutoClosedShiftAsync(
        Guid tenantId,
        Guid shiftEntityId,
        ReconcileShiftRequest request,
        string? actorName,
        CancellationToken ct = default)
    {
        if (request == null || request.ActualCountedCash < 0m)
        {
            return ApiResponse<ShiftAuditRecordDto>.Fail("ERR_INVALID_AMOUNT", "TREASURY");
        }

        await using var tx = await _context.Database.BeginTransactionAsync(ct);

        var shift = await _context.CashierShifts
            .FromSqlInterpolated($@"
                SELECT * FROM cashier_shifts
                WHERE tenant_id = {tenantId} AND id = {shiftEntityId}
                FOR UPDATE")
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(ct);

        if (shift == null)
        {
            return ApiResponse<ShiftAuditRecordDto>.Fail("ERR_SHIFT_NOT_FOUND", "POS");
        }

        if (!string.Equals(shift.Status, CashierShiftStatuses.AutoClosedPendingAudit, StringComparison.OrdinalIgnoreCase))
        {
            return ApiResponse<ShiftAuditRecordDto>.Fail("ERR_SHIFT_ALREADY_CLOSED", "POS");
        }

        var financials = await ComputeShiftFinancialsAsync(tenantId, shift, ct);
        var actualCounted = Math.Round(request.ActualCountedCash, 4, MidpointRounding.AwayFromZero);
        var variance = Math.Round(actualCounted - financials.ExpectedCash, 4, MidpointRounding.AwayFromZero);
        var reconciledBy = string.IsNullOrWhiteSpace(actorName) ? "Manager" : actorName.Trim();

        shift.CashSales = financials.CashSales;
        shift.CardSales = financials.CardSales;
        shift.ZainCashSales = financials.ZainCashSales;
        shift.QiCardSales = financials.QiCardSales;
        shift.PettyExpenses = financials.PettyExpenses;
        shift.ExpectedCash = financials.ExpectedCash;
        shift.ActualCountedCash = actualCounted;
        shift.Variance = variance;
        shift.Status = CashierShiftStatuses.Closed;
        shift.ReconciledBy = reconciledBy;
        shift.ReconciledAt = DateTimeOffset.UtcNow;
        shift.ReconciliationNotes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        shift.UpdatedAt = DateTimeOffset.UtcNow;

        _auditLogService.QueueLog(
            action: "SHIFT_RECONCILED",
            entityName: "cashier_shifts",
            entityId: shift.ShiftCode,
            oldValues: new
            {
                Status = CashierShiftStatuses.AutoClosedPendingAudit,
                shift.ExpectedCash
            },
            newValues: new
            {
                Status = CashierShiftStatuses.Closed,
                ActualCountedCash = actualCounted,
                Variance = variance,
                ReconciledBy = reconciledBy,
                Notes = shift.ReconciliationNotes
            },
            tenantIdOverride: tenantId,
            usernameOverride: reconciledBy);

        await _context.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var cfg = await LoadEffectiveConfigAsync(tenantId, shift.BranchId, asNoTracking: true, ct);
        return ApiResponse<ShiftAuditRecordDto>.Ok(MapShiftDto(shift, cfg?.Timezone));
    }

    public async Task<ApiResponse<List<ShiftAuditRecordDto>>> GetShiftHistoryAsync(
        Guid tenantId,
        Guid? branchId,
        int page,
        int pageSize,
        CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var cfg = await LoadEffectiveConfigAsync(tenantId, branchId, asNoTracking: true, ct);
        if (cfg?.ShiftMode == ShiftAutomationModes.Automatic)
        {
            await ReconcileScheduleForTenantAsync(tenantId, branchId, ct);
        }

        var query = _context.CashierShifts
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.Status != CashierShiftStatuses.Active);

        if (branchId.HasValue && branchId.Value != Guid.Empty)
        {
            query = query.Where(s => s.BranchId == null || s.BranchId == branchId.Value);
        }

        var items = await query
            .OrderByDescending(s => s.ClosedAt ?? s.OpenedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var dtos = items.Select(s => MapShiftDto(s, cfg?.Timezone)).ToList();
        return ApiResponse<List<ShiftAuditRecordDto>>.Ok(dtos);
    }

    public async Task<ApiResponse<CashierShift>> EnsureActiveShiftForPosCheckoutAsync(
        Guid tenantId,
        Guid? branchId,
        string? actorId,
        string? actorName,
        CancellationToken ct = default)
    {
        var cfg = await LoadEffectiveConfigAsync(tenantId, branchId, asNoTracking: true, ct);

        if (cfg?.ShiftMode == ShiftAutomationModes.Automatic)
        {
            await ReconcileScheduleForTenantAsync(tenantId, branchId, ct, actorId, actorName);
        }

        var activeShift = await LoadActiveShiftAsync(tenantId, branchId, asNoTracking: false, ct);
        if (activeShift != null)
        {
            return ApiResponse<CashierShift>.Ok(activeShift);
        }

        if (cfg?.ShiftMode == ShiftAutomationModes.Automatic)
        {
            var eval = EvaluateScheduleWindow(DateTimeOffset.UtcNow, cfg.AutoOpenTime, cfg.AutoCloseTime, cfg.Timezone);
            if (!eval.IsWithinWindow)
            {
                return ApiResponse<CashierShift>.Fail("ERR_OUTSIDE_SHIFT_HOURS", "POS");
            }
        }

        return ApiResponse<CashierShift>.Fail("ERR_NO_ACTIVE_SHIFT", "POS");
    }

    /// <summary>Finds a shift of the tenant by its code or id, without tracking it.</summary>
    public async Task<CashierShift?> FindShiftAsync(Guid tenantId, string shiftIdOrCode, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(shiftIdOrCode))
        {
            return null;
        }

        var normalized = shiftIdOrCode.Trim();
        Guid.TryParse(normalized, out var parsedGuid);
        return await _context.CashierShifts
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(s =>
                s.TenantId == tenantId &&
                (s.ShiftCode == normalized || (parsedGuid != Guid.Empty && s.Id == parsedGuid)), ct);
    }

    /// <summary>
    /// The shift currently open for the branch, after applying the automatic schedule. Null when none is open.
    /// Unlike the POS checkout, this never fails: a caller that can work without a drawer decides what to do.
    /// </summary>
    public async Task<CashierShift?> FindActiveShiftAsync(Guid tenantId, Guid? branchId, CancellationToken ct = default)
    {
        var cfg = await LoadEffectiveConfigAsync(tenantId, branchId, asNoTracking: true, ct);
        if (cfg?.ShiftMode == ShiftAutomationModes.Automatic)
        {
            await ReconcileScheduleForTenantAsync(tenantId, branchId, ct);
        }

        return await LoadActiveShiftAsync(tenantId, branchId, asNoTracking: true, ct);
    }

    public async Task<ShiftBreakdownSummaryDto> GetShiftSummaryAsync(Guid tenantId, CashierShift shift, CancellationToken ct = default)
    {
        var f = await ComputeShiftFinancialsAsync(tenantId, shift, ct);
        return new ShiftBreakdownSummaryDto
        {
            ShiftId = shift.ShiftCode,
            ShiftEntityId = shift.Id,
            Status = shift.Status,
            OpeningFloat = shift.OpeningFloat,
            CashSales = f.CashSales,
            CardSales = f.CardSales,
            ZainCashSales = f.ZainCashSales,
            QiCardSales = f.QiCardSales,
            InstallmentDownPayments = f.InstallmentDownPayments,
            InstallmentCollections = f.InstallmentCollections,
            PettyExpenses = f.PettyExpenses,
            ExpectedCash = f.ExpectedCash,
            InvoicesCount = f.Invoices.Count,
            ExpensesCount = f.Expenses.Count,
            Invoices = f.Invoices,
            Repairs = f.Repairs,
            InstallmentReceipts = f.InstallmentReceipts,
            Expenses = f.Expenses
        };
    }

    public async Task ProcessAllTenantsDueTransitionsAsync(CancellationToken ct = default)
    {
        var autoConfigs = await _context.ShiftConfigurations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => c.ShiftMode == ShiftAutomationModes.Automatic && c.TenantId != null)
            .Join(
                _context.Tenants.AsNoTracking().Where(t => t.IsActive),
                c => c.TenantId!.Value,
                t => t.Id,
                (c, _) => new { TenantId = c.TenantId!.Value, c.BranchId })
            .ToListAsync(ct);

        foreach (var item in autoConfigs)
        {
            if (ct.IsCancellationRequested) break;
            try
            {
                await ReconcileScheduleForTenantAsync(item.TenantId, item.BranchId, ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "ShiftScheduler transition failed for tenant {TenantId} branch {BranchId}", item.TenantId, item.BranchId);
            }
        }
    }

    private async Task ReconcileScheduleForTenantAsync(
        Guid tenantId,
        Guid? branchId,
        CancellationToken ct,
        string? fallbackActorId = null,
        string? fallbackActorName = null)
    {
        var cfg = await LoadEffectiveConfigAsync(tenantId, branchId, asNoTracking: true, ct);
        if (cfg == null || cfg.ShiftMode != ShiftAutomationModes.Automatic)
        {
            return;
        }

        var nowUtc = DateTimeOffset.UtcNow;
        var eval = EvaluateScheduleWindow(nowUtc, cfg.AutoOpenTime, cfg.AutoCloseTime, cfg.Timezone);

        await using var tx = await _context.Database.BeginTransactionAsync(ct);

        var activeShift = branchId.HasValue
            ? await _context.CashierShifts
                .FromSqlInterpolated($@"
                    SELECT * FROM cashier_shifts
                    WHERE tenant_id = {tenantId} AND status = {CashierShiftStatuses.Active}
                      AND (branch_id IS NULL OR branch_id = {branchId.Value})
                    ORDER BY opened_at DESC
                    LIMIT 1
                    FOR UPDATE")
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(ct)
            : await _context.CashierShifts
                .FromSqlInterpolated($@"
                    SELECT * FROM cashier_shifts
                    WHERE tenant_id = {tenantId} AND status = {CashierShiftStatuses.Active}
                    ORDER BY opened_at DESC
                    LIMIT 1
                    FOR UPDATE")
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(ct);

        // 1. Auto-close expired scheduled shifts cleanly inside the transaction
        if (activeShift != null && activeShift.OpenTrigger == ShiftTriggerTypes.Automatic)
        {
            bool scheduleExpired = (activeShift.ScheduledCloseAt.HasValue && nowUtc >= activeShift.ScheduledCloseAt.Value)
                || (!eval.IsWithinWindow && activeShift.OpenedAt < (eval.WindowStartUtc ?? nowUtc));

            if (scheduleExpired)
            {
                var financials = await ComputeShiftFinancialsAsync(tenantId, activeShift, ct);
                var zReport = await GenerateNextZReportNumberAsync(tenantId, nowUtc, ct);

                activeShift.ZReportNumber = zReport;
                activeShift.CashSales = financials.CashSales;
                activeShift.CardSales = financials.CardSales;
                activeShift.ZainCashSales = financials.ZainCashSales;
                activeShift.QiCardSales = financials.QiCardSales;
                activeShift.PettyExpenses = financials.PettyExpenses;
                activeShift.ExpectedCash = financials.ExpectedCash;
                activeShift.ActualCountedCash = null;
                activeShift.Variance = null;
                activeShift.Status = CashierShiftStatuses.AutoClosedPendingAudit;
                activeShift.CloseTrigger = ShiftTriggerTypes.Automatic;
                activeShift.ClosedAt = nowUtc;
                activeShift.UpdatedAt = nowUtc;

                _auditLogService.QueueLog(
                    action: "SHIFT_AUTO_CLOSED",
                    entityName: "cashier_shifts",
                    entityId: activeShift.ShiftCode,
                    oldValues: new
                    {
                        activeShift.OpeningFloat,
                        Status = CashierShiftStatuses.Active
                    },
                    newValues: new
                    {
                        activeShift.ZReportNumber,
                        Status = CashierShiftStatuses.AutoClosedPendingAudit,
                        activeShift.CashSales,
                        activeShift.CardSales,
                        activeShift.ExpectedCash,
                        CloseTrigger = ShiftTriggerTypes.Automatic
                    },
                    tenantIdOverride: tenantId,
                    userIdOverride: "SYSTEM",
                    usernameOverride: "System Scheduler");

                activeShift = null;
            }
        }

        // 2. If inside schedule window and no active shift is running (and not manually closed in this window), auto-open one
        if (activeShift == null && eval.IsWithinWindow && eval.WindowStartUtc.HasValue && eval.WindowEndUtc.HasValue)
        {
            var windowStartUtc = eval.WindowStartUtc.Value;
            bool manuallyClosedThisWindow = await _context.CashierShifts
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(s =>
                    s.TenantId == tenantId
                    && (branchId == null || s.BranchId == null || s.BranchId == branchId)
                    && s.Status != CashierShiftStatuses.Active
                    && s.CloseTrigger == ShiftTriggerTypes.Manual
                    && s.OpenedAt >= windowStartUtc, ct);

            if (!manuallyClosedThisWindow)
            {
                decimal openingFloat = await ComputeAutoOpeningFloatAsync(tenantId, branchId, cfg, ct);
                var shiftCode = await GenerateNextShiftCodeAsync(tenantId, nowUtc, ct);

                var newShift = new CashierShift
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    BranchId = branchId,
                    ShiftCode = shiftCode,
                    CashierId = fallbackActorId ?? "SYSTEM",
                    CashierName = string.IsNullOrWhiteSpace(fallbackActorName) ? "System Scheduler" : fallbackActorName.Trim(),
                    TerminalId = "POS-AUTO",
                    Status = CashierShiftStatuses.Active,
                    OpenTrigger = ShiftTriggerTypes.Automatic,
                    ScheduledOpenAt = eval.WindowStartUtc,
                    ScheduledCloseAt = eval.WindowEndUtc,
                    OpeningFloat = openingFloat,
                    ExpectedCash = openingFloat,
                    OpenedAt = nowUtc,
                    CreatedAt = nowUtc,
                    UpdatedAt = nowUtc
                };

                _context.CashierShifts.Add(newShift);
                _auditLogService.QueueLog(
                    action: "SHIFT_AUTO_OPENED",
                    entityName: "cashier_shifts",
                    entityId: newShift.ShiftCode,
                    oldValues: null,
                    newValues: new
                    {
                        newShift.ShiftCode,
                        OpeningFloat = openingFloat,
                        Policy = cfg.AutoOpeningBalancePolicy,
                        ScheduledOpenAt = eval.WindowStartUtc,
                        ScheduledCloseAt = eval.WindowEndUtc
                    },
                    tenantIdOverride: tenantId,
                    userIdOverride: "SYSTEM",
                    usernameOverride: "System Scheduler");
            }
        }

        try
        {
            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            // Another concurrent request or node already opened the active shift for this window; safe to ignore.
            await tx.RollbackAsync(ct);
        }
    }

    private async Task<decimal> ComputeAutoOpeningFloatAsync(
        Guid tenantId,
        Guid? branchId,
        ShiftConfiguration cfg,
        CancellationToken ct)
    {
        switch (cfg.AutoOpeningBalancePolicy)
        {
            case ShiftOpeningBalancePolicies.Zero:
                return 0m;

            case ShiftOpeningBalancePolicies.FixedFloat:
                return Math.Max(0m, Math.Round(cfg.FixedOpeningAmount, 4, MidpointRounding.AwayFromZero));

            case ShiftOpeningBalancePolicies.CarryOverExpected:
            default:
                var previousShift = await _context.CashierShifts
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(s =>
                        s.TenantId == tenantId
                        && (branchId == null || s.BranchId == null || s.BranchId == branchId)
                        && s.Status != CashierShiftStatuses.Active)
                    .OrderByDescending(s => s.ClosedAt ?? s.OpenedAt)
                    .FirstOrDefaultAsync(ct);

                if (previousShift == null) return 0m;
                var carry = previousShift.ActualCountedCash ?? previousShift.ExpectedCash;
                return Math.Max(0m, Math.Round(carry, 4, MidpointRounding.AwayFromZero));
        }
    }

    private async Task<CashierShift?> LoadActiveShiftAsync(
        Guid tenantId,
        Guid? branchId,
        bool asNoTracking,
        CancellationToken ct)
    {
        var query = _context.CashierShifts
            .IgnoreQueryFilters()
            .Where(s => s.TenantId == tenantId && s.Status == CashierShiftStatuses.Active);

        if (branchId.HasValue && branchId.Value != Guid.Empty)
        {
            query = query.Where(s => s.BranchId == null || s.BranchId == branchId.Value);
        }

        if (asNoTracking)
        {
            query = query.AsNoTracking();
        }

        return await query
            .OrderByDescending(s => s.OpenedAt)
            .FirstOrDefaultAsync(ct);
    }

    /// <summary>
    /// The shift's drawer figures and the documents behind them. The summary screen, the manual close,
    /// the automatic close and the reconcile all use this one computation, so they cannot disagree.
    /// </summary>
    private sealed record ShiftFinancials(
        decimal CashSales,
        decimal CardSales,
        decimal ZainCashSales,
        decimal QiCardSales,
        decimal InstallmentDownPayments,
        decimal InstallmentCollections,
        decimal PettyExpenses,
        decimal ExpectedCash,
        List<ShiftInvoiceMovementDto> Invoices,
        List<ShiftRepairMovementDto> Repairs,
        List<ShiftInstallmentReceiptDto> InstallmentReceipts,
        List<ShiftCashExpenseMovementDto> Expenses);

    private async Task<ShiftFinancials> ComputeShiftFinancialsAsync(
        Guid tenantId,
        CashierShift shift,
        CancellationToken ct)
    {
        var shiftCode = shift.ShiftCode;
        var shiftGuidStr = shift.Id.ToString();

        var invoices = await _context.SalesInvoices
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(i => i.TenantId == tenantId && (i.ShiftId == shiftCode || i.ShiftId == shiftGuidStr) && i.PaymentStatus == "PAID")
            .OrderByDescending(i => i.CreatedAt)
            .Select(i => new ShiftInvoiceMovementDto
            {
                Id = i.Id,
                InvoiceNumber = i.InvoiceNumber,
                CreatedAt = i.CreatedAt,
                PaymentMethod = i.PaymentMethod,
                PaymentStatus = i.PaymentStatus,
                DispenseMode = i.DispenseMode,
                TotalAmount = i.TotalAmount,
                CashierName = i.CashierName ?? i.CashierId,
                ItemsCount = i.Items.Sum(it => it.Quantity)
            })
            .ToListAsync(ct);

        var repairs = await _context.RepairTickets
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.TenantId == tenantId
                        && t.Status == RepairTicketStatuses.Delivered
                        && t.PaymentStatus == RepairPaymentStatuses.Paid
                        && (t.ShiftId == shiftCode || t.ShiftId == shiftGuidStr))
            .OrderByDescending(t => t.DeliveredAtUtc)
            .Select(t => new ShiftRepairMovementDto
            {
                Id = t.Id,
                TicketNumber = t.TicketNumber,
                DeliveredAt = t.DeliveredAtUtc,
                PaymentMethod = t.PaymentMethod ?? SalePaymentMethods.Cash,
                TotalAmount = t.TotalAmount
            })
            .ToListAsync(ct);

        // Down payments: cash taken at the counter for the shift's installment sales.
        // A cancelled sale drops out, exactly like a voided cash sale drops out of CashSales.
        var downPayments = await (
                from c in _context.InstallmentContracts.IgnoreQueryFilters().AsNoTracking()
                join i in _context.SalesInvoices.IgnoreQueryFilters().AsNoTracking() on c.InvoiceId equals i.Id
                where c.TenantId == tenantId
                      && i.TenantId == tenantId
                      && (i.ShiftId == shiftCode || i.ShiftId == shiftGuidStr)
                      && i.PaymentStatus != "VOID"
                      && c.Status != InstallmentContractStatus.Cancelled
                      && c.DownPayment > 0m
                select new ShiftInstallmentReceiptDto
                {
                    Kind = ShiftInstallmentReceiptKinds.DownPayment,
                    ReferenceNumber = i.InvoiceNumber,
                    PartyName = c.CustomerName,
                    Amount = c.DownPayment,
                    CreatedAt = new DateTimeOffset(i.CreatedAt, TimeSpan.Zero)
                })
            .ToListAsync(ct);

        // Collections: cash installment payments whose receipt row records this shift's drawer.
        var collections = await _context.TreasuryTransactions
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.TenantId == tenantId && t.CashierShiftId == shift.Id && t.TransactionType == "RECEIPT")
            .Select(t => new ShiftInstallmentReceiptDto
            {
                Kind = ShiftInstallmentReceiptKinds.Collection,
                ReferenceNumber = t.ReferenceNumber ?? string.Empty,
                PartyName = t.PartyName,
                Amount = t.Amount,
                CreatedAt = t.CreatedAt
            })
            .ToListAsync(ct);

        var expenses = await _context.CashExpenses
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == tenantId && (e.ShiftId == shiftCode || e.ShiftId == shiftGuidStr))
            .OrderByDescending(e => e.CreatedAt)
            .Select(e => new ShiftCashExpenseMovementDto
            {
                Id = e.Id,
                CreatedAt = e.CreatedAt,
                CategoryName = e.CategoryName,
                Amount = e.Amount,
                Currency = e.Currency,
                Notes = e.Notes,
                CreatedBy = e.CreatedBy
            })
            .ToListAsync(ct);

        decimal cashSales = 0m;
        decimal cardSales = 0m;
        decimal zainCashSales = 0m;
        decimal qiCardSales = 0m;

        void AddByMethod(string? paymentMethod, decimal amount)
        {
            switch ((paymentMethod ?? SalePaymentMethods.Cash).Trim().ToUpperInvariant())
            {
                case "CASH":
                    cashSales += amount;
                    break;
                case "CARD":
                case "CREDIT_CARD":
                    cardSales += amount;
                    break;
                case "ZAIN_CASH":
                    zainCashSales += amount;
                    break;
                case "QI_CARD":
                    qiCardSales += amount;
                    break;
            }
        }

        foreach (var inv in invoices) AddByMethod(inv.PaymentMethod, inv.TotalAmount);
        foreach (var rep in repairs) AddByMethod(rep.PaymentMethod, rep.TotalAmount);

        var installmentDownPayments = downPayments.Sum(d => d.Amount);
        var installmentCollections = collections.Sum(c => c.Amount);
        var pettyExpenses = expenses.Sum(e => e.Amount);

        var expectedCash = Math.Round(
            shift.OpeningFloat + cashSales + installmentDownPayments + installmentCollections - pettyExpenses,
            4, MidpointRounding.AwayFromZero);

        var receipts = downPayments.Concat(collections).OrderByDescending(r => r.CreatedAt).ToList();
        return new ShiftFinancials(
            cashSales, cardSales, zainCashSales, qiCardSales,
            installmentDownPayments, installmentCollections, pettyExpenses, expectedCash,
            invoices, repairs, receipts, expenses);
    }

    private async Task<string> GenerateNextShiftCodeAsync(Guid tenantId, DateTimeOffset timestampUtc, CancellationToken ct)
    {
        var dayStamp = timestampUtc.UtcDateTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var prefix = $"SH-{dayStamp}-";
        var existingCount = await _context.CashierShifts
            .IgnoreQueryFilters()
            .CountAsync(s => s.TenantId == tenantId && s.ShiftCode.StartsWith(prefix), ct);

        for (int attempt = 1; attempt <= 50; attempt++)
        {
            var candidate = $"{prefix}{existingCount + attempt:D4}";
            var exists = await _context.CashierShifts
                .IgnoreQueryFilters()
                .AnyAsync(s => s.TenantId == tenantId && s.ShiftCode == candidate, ct);
            if (!exists) return candidate;
        }

        return $"{prefix}{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
    }

    private async Task<string> GenerateNextZReportNumberAsync(Guid tenantId, DateTimeOffset timestampUtc, CancellationToken ct)
    {
        var dayStamp = timestampUtc.UtcDateTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var prefix = $"Z-{dayStamp}-";
        var existingCount = await _context.CashierShifts
            .IgnoreQueryFilters()
            .CountAsync(s => s.TenantId == tenantId && s.ZReportNumber != null && s.ZReportNumber.StartsWith(prefix), ct);

        return $"{prefix}{existingCount + 1:D4}";
    }

    private static bool IsUniqueViolation(DbUpdateException ex)
    {
        return ex.InnerException is PostgresException pg && pg.SqlState == "23505";
    }
}

public class ShiftSchedulerBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ShiftSchedulerBackgroundService> _logger;

    public ShiftSchedulerBackgroundService(
        IServiceScopeFactory scopeFactory,
        ILogger<ShiftSchedulerBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var automation = scope.ServiceProvider.GetRequiredService<IShiftAutomationService>();
                await automation.ProcessAllTenantsDueTransitionsAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "ShiftSchedulerBackgroundService tick encountered an error.");
            }

            await Task.Delay(TimeSpan.FromSeconds(60), stoppingToken);
        }
    }
}
