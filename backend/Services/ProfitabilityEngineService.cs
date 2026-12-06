using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;

namespace ERP.Warehouse.Api.Services;

public interface IProfitabilityCacheInvalidator
{
    Task InvalidateTenantCacheAsync(Guid tenantId, CancellationToken ct = default);
}

public interface IProfitabilityEngineService
{
    Task<ApiResponse<ProfitabilityReportDto>> GetProfitabilityReportAsync(
        DateTime? fromDate = null,
        DateTime? toDate = null,
        Guid? branchId = null,
        CancellationToken ct = default);

    Task<ApiResponse<ProfitabilitySimulationResultDto>> SimulateWhatIfAsync(
        ProfitabilitySimulationRequest request,
        CancellationToken ct = default);

    Task<ApiResponse<ProfitabilityInsightsResponseDto>> GetInsightsAsync(
        DateTime? fromDate = null,
        DateTime? toDate = null,
        Guid? branchId = null,
        CancellationToken ct = default);
}

public sealed class ProfitabilityEngineService : IProfitabilityEngineService, IProfitabilityCacheInvalidator
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(5);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly AppDbContext _context;
    private readonly IBranchContextService _branchContext;
    private readonly IConnectionMultiplexer? _redis;
    private readonly ILogger<ProfitabilityEngineService> _logger;

    public ProfitabilityEngineService(
        AppDbContext context,
        IBranchContextService branchContext,
        ILogger<ProfitabilityEngineService> logger,
        IConnectionMultiplexer? redis = null)
    {
        _context = context;
        _branchContext = branchContext;
        _logger = logger;
        _redis = redis;
    }

    public static string GetVersionKey(Guid tenantId) => $"erp:{tenantId:N}:profitability:ver";

    public static string BuildSummaryCacheKey(
        Guid tenantId,
        long version,
        string scopeKey,
        DateTime startUtc,
        DateTime endUtc) =>
        $"erp:{tenantId:N}:profitability:v{version}:{scopeKey}:{startUtc:yyyyMMddHHmm}:{endUtc:yyyyMMddHHmm}";

    public async Task InvalidateTenantCacheAsync(Guid tenantId, CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty || _redis == null || !_redis.IsConnected) return;
        try
        {
            var db = _redis.GetDatabase();
            await db.StringIncrementAsync(GetVersionKey(tenantId));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Non-fatal Redis profitability cache invalidation error for tenant {TenantId}", tenantId);
        }
    }

    public async Task<ApiResponse<ProfitabilityReportDto>> GetProfitabilityReportAsync(
        DateTime? fromDate = null,
        DateTime? toDate = null,
        Guid? branchId = null,
        CancellationToken ct = default)
    {
        var branchAccess = await _branchContext.ResolveBranchContextAsync(
            branchId,
            requireSingleBranch: false,
            ct: ct,
            allowAllBranchesMode: true);

        if (!branchAccess.Success)
        {
            return ApiResponse<ProfitabilityReportDto>.Fail(
                branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                branchAccess.Domain ?? "BRANCH");
        }

        var tenantId = branchAccess.TenantId;
        var (_, periodStartUtc, periodEndExclusiveUtc) =
            PartnersService.ResolveBaghdadPeriodBounds(fromDate.HasValue || toDate.HasValue ? "custom" : "month", fromDate, toDate);

        var scopeKey = branchAccess.EffectiveBranchId.HasValue
            ? branchAccess.EffectiveBranchId.Value.ToString("N")
            : branchAccess.AllBranchesAllowed
                ? "all"
                : string.Join("_", branchAccess.AllowedBranchIds.OrderBy(x => x).Select(x => x.ToString("N")));

        // Attempt tenant-scoped Redis cache lookup
        long cacheVersion = 0;
        if (_redis != null && _redis.IsConnected)
        {
            try
            {
                var db = _redis.GetDatabase();
                var verVal = await db.StringGetAsync(GetVersionKey(tenantId));
                if (verVal.HasValue && long.TryParse(verVal.ToString(), out var parsedVer))
                {
                    cacheVersion = parsedVer;
                }
                var cacheKey = BuildSummaryCacheKey(tenantId, cacheVersion, scopeKey, periodStartUtc, periodEndExclusiveUtc);
                var cached = await db.StringGetAsync(cacheKey);
                if (cached.HasValue)
                {
                    var deserialized = JsonSerializer.Deserialize<ProfitabilityReportDto>(cached.ToString(), JsonOptions);
                    if (deserialized != null)
                    {
                        return ApiResponse<ProfitabilityReportDto>.Ok(deserialized with { CacheHit = true });
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Non-fatal Redis read failure on profitability summary");
            }
        }

        var report = await ComputeDatabaseReportAsync(
            tenantId,
            periodStartUtc,
            periodEndExclusiveUtc,
            branchAccess.EffectiveBranchId,
            branchAccess.AllBranchesAllowed ? null : branchAccess.AllowedBranchIds,
            ct);

        if (_redis != null && _redis.IsConnected)
        {
            try
            {
                var db = _redis.GetDatabase();
                var cacheKey = BuildSummaryCacheKey(tenantId, cacheVersion, scopeKey, periodStartUtc, periodEndExclusiveUtc);
                await db.StringSetAsync(cacheKey, JsonSerializer.Serialize(report, JsonOptions), CacheTtl);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Non-fatal Redis write failure on profitability summary");
            }
        }

        return ApiResponse<ProfitabilityReportDto>.Ok(report);
    }

    public async Task<ApiResponse<ProfitabilitySimulationResultDto>> SimulateWhatIfAsync(
        ProfitabilitySimulationRequest request,
        CancellationToken ct = default)
    {
        var baselineResult = await GetProfitabilityReportAsync(request.FromDate, request.ToDate, request.BranchId, ct);
        if (!baselineResult.Success || baselineResult.Data == null)
        {
            return ApiResponse<ProfitabilitySimulationResultDto>.Fail(
                baselineResult.ErrorCode ?? "ERR_PROFITABILITY_FAILED",
                baselineResult.Domain ?? "EXPENSES");
        }

        var sim = ComputeWhatIf(baselineResult.Data, request);
        return ApiResponse<ProfitabilitySimulationResultDto>.Ok(sim);
    }

    public async Task<ApiResponse<ProfitabilityInsightsResponseDto>> GetInsightsAsync(
        DateTime? fromDate = null,
        DateTime? toDate = null,
        Guid? branchId = null,
        CancellationToken ct = default)
    {
        var currentRes = await GetProfitabilityReportAsync(fromDate, toDate, branchId, ct);
        if (!currentRes.Success || currentRes.Data == null)
        {
            return ApiResponse<ProfitabilityInsightsResponseDto>.Fail(
                currentRes.ErrorCode ?? "ERR_PROFITABILITY_FAILED",
                currentRes.Domain ?? "EXPENSES");
        }

        var current = currentRes.Data;
        var span = current.PeriodEndUtc - current.PeriodStartUtc;
        if (span <= TimeSpan.Zero) span = TimeSpan.FromDays(30);
        var prevStart = current.PeriodStartUtc - span;
        var prevEnd = current.PeriodStartUtc;

        var branchAccess = await _branchContext.ResolveBranchContextAsync(branchId, requireSingleBranch: false, ct: ct, allowAllBranchesMode: true);
        var prevReport = branchAccess.Success
            ? await ComputeDatabaseReportAsync(
                branchAccess.TenantId,
                prevStart,
                prevEnd,
                branchAccess.EffectiveBranchId,
                branchAccess.AllBranchesAllowed ? null : branchAccess.AllowedBranchIds,
                ct)
            : current;

        var insights = BuildDeterministicInsights(current, prevReport);
        return ApiResponse<ProfitabilityInsightsResponseDto>.Ok(new ProfitabilityInsightsResponseDto(
            current.PeriodStartUtc,
            current.PeriodEndUtc,
            current.TrueNetProfit,
            prevReport.TrueNetProfit,
            current.DailyBurnRate,
            current.BreakEvenRevenueTarget,
            insights,
            NarrativeSummary: null,
            UsedAiEnhancement: false
        ));
    }

    private async Task<ProfitabilityReportDto> ComputeDatabaseReportAsync(
        Guid tenantId,
        DateTime periodStartUtc,
        DateTime periodEndExclusiveUtc,
        Guid? effectiveBranchId,
        IReadOnlyList<Guid>? allowedBranchIds,
        CancellationToken ct)
    {
        var invQuery = _context.SalesInvoices
            .Include(i => i.Items)
                .ThenInclude(it => it.Product)
                    .ThenInclude(p => p!.BundleComponents)
                        .ThenInclude(bc => bc.ComponentProduct)
            .AsNoTracking()
            .Where(i => i.TenantId == tenantId
                        && i.Status != "CANCELLED"
                        && i.CreatedAt >= periodStartUtc
                        && i.CreatedAt < periodEndExclusiveUtc);

        if (effectiveBranchId.HasValue)
        {
            invQuery = invQuery.Where(i => i.BranchId == effectiveBranchId.Value);
        }
        else if (allowedBranchIds != null)
        {
            invQuery = invQuery.Where(i => i.BranchId.HasValue && allowedBranchIds.Contains(i.BranchId.Value));
        }

        var invoices = await invQuery.ToListAsync(ct);

        decimal grossSales = 0m;
        decimal totalTax = 0m;
        decimal totalReturnsDeducted = 0m;
        decimal collectedSales = 0m;
        decimal creditAndInstallmentSales = 0m;
        decimal totalCogs = 0m;

        foreach (var inv in invoices)
        {
            grossSales += inv.TotalAmount;
            totalTax += inv.TaxAmount;
            totalReturnsDeducted += inv.ReturnedAmount;

            var netInvGross = inv.TotalAmount - inv.ReturnedAmount;
            if (string.Equals(inv.PaymentStatus, "PAID", StringComparison.OrdinalIgnoreCase))
            {
                collectedSales += netInvGross;
            }
            else
            {
                creditAndInstallmentSales += netInvGross;
            }

            decimal invCogs = 0m;
            foreach (var item in inv.Items)
            {
                decimal unitCost;
                if (item.UnitCostPrice > 0m)
                {
                    unitCost = item.UnitCostPrice;
                }
                else if (item.Product != null && item.Product.IsBundle && item.Product.BundleComponents.Count > 0)
                {
                    unitCost = item.Product.BundleComponents.Sum(bc => (bc.ComponentProduct?.CostPrice ?? 0m) * bc.Quantity);
                }
                else
                {
                    unitCost = item.Product?.CostPrice ?? 0m;
                }
                invCogs += unitCost * item.Quantity;
            }

            // Prorate COGS cleanly if invoice had partial/full returns so GrossProfit reflects net sold goods
            if (inv.TotalAmount > 0m && inv.ReturnedAmount > 0m)
            {
                var retainedRatio = Math.Clamp((inv.TotalAmount - inv.ReturnedAmount) / inv.TotalAmount, 0m, 1m);
                invCogs = Math.Round(invCogs * retainedRatio, 4, MidpointRounding.AwayFromZero);
            }
            totalCogs += invCogs;
        }

        var netSalesExclTax = Math.Round(grossSales - totalTax - totalReturnsDeducted, 4, MidpointRounding.AwayFromZero);
        totalCogs = Math.Round(totalCogs, 4, MidpointRounding.AwayFromZero);

        // Include Delivered Repair Tickets (parts charge + labor - discount, parts COGS without double counting)
        var repairQuery = _context.RepairTickets
            .AsNoTracking()
            .Where(t => t.TenantId == tenantId
                        && t.Status == RepairTicketStatuses.Delivered
                        && t.DeliveredAtUtc.HasValue
                        && t.DeliveredAtUtc.Value >= periodStartUtc
                        && t.DeliveredAtUtc.Value < periodEndExclusiveUtc);

        if (effectiveBranchId.HasValue)
        {
            repairQuery = repairQuery.Where(t => t.BranchId == effectiveBranchId.Value);
        }
        else if (allowedBranchIds != null)
        {
            repairQuery = repairQuery.Where(t => allowedBranchIds.Contains(t.BranchId));
        }

        var deliveredRepairs = await repairQuery
            .Select(t => new { t.TotalAmount, t.PartsTotalCost, t.LaborFee, t.PaymentStatus })
            .ToListAsync(ct);

        decimal repairRevenue = 0m;
        decimal repairPartsCost = 0m;
        decimal repairLaborRevenue = 0m;
        foreach (var rep in deliveredRepairs)
        {
            repairRevenue += rep.TotalAmount;
            repairPartsCost += rep.PartsTotalCost;
            repairLaborRevenue += rep.LaborFee;

            grossSales += rep.TotalAmount;
            netSalesExclTax += rep.TotalAmount;
            totalCogs += rep.PartsTotalCost;
            if (string.Equals(rep.PaymentStatus, RepairPaymentStatuses.Paid, StringComparison.OrdinalIgnoreCase))
            {
                collectedSales += rep.TotalAmount;
            }
            else
            {
                creditAndInstallmentSales += rep.TotalAmount;
            }
        }

        repairRevenue = Math.Round(repairRevenue, 4, MidpointRounding.AwayFromZero);
        repairPartsCost = Math.Round(repairPartsCost, 4, MidpointRounding.AwayFromZero);
        repairLaborRevenue = Math.Round(repairLaborRevenue, 4, MidpointRounding.AwayFromZero);
        netSalesExclTax = Math.Round(netSalesExclTax, 4, MidpointRounding.AwayFromZero);
        totalCogs = Math.Round(totalCogs, 4, MidpointRounding.AwayFromZero);

        // Load branches for readable breakdown
        var branchNames = await _context.Branches
            .AsNoTracking()
            .Where(b => b.TenantId == tenantId)
            .ToDictionaryAsync(b => b.Id, b => b.Name, ct);

        // Load all active cashboxes for fallback branch mapping & liquidity
        var cashBoxes = await _context.CashBoxes
            .AsNoTracking()
            .Where(cb => cb.TenantId == tenantId && cb.IsActive)
            .ToListAsync(ct);

        var cashBoxBranchMap = cashBoxes.ToDictionary(cb => cb.Id, cb => cb.BranchId);

        decimal totalTreasuryLiquidity = cashBoxes
            .Where(cb =>
                (!effectiveBranchId.HasValue || cb.BranchId == effectiveBranchId.Value) &&
                (allowedBranchIds == null || (cb.BranchId.HasValue && allowedBranchIds.Contains(cb.BranchId.Value))))
            .Sum(cb => cb.CurrentBalance);

        // Load all posted/approved ExpenseVouchers in range (excluding DRAFT, REJECTED, CANCELLED, VOIDED, REVERSED, REVERSAL)
        var vouchers = await _context.ExpenseVouchers
            .Include(v => v.ExpenseCategory)
            .Include(v => v.Allocations)
            .AsNoTracking()
            .Where(v => v.TenantId == tenantId
                        && (v.Status == ExpenseVoucherStatuses.Approved || v.Status == ExpenseVoucherStatuses.Posted)
                        && v.VoucherDate >= periodStartUtc
                        && v.VoucherDate < periodEndExclusiveUtc)
            .ToListAsync(ct);

        // Quick Cash Expenses in range
        var quickExpenses = await _context.CashExpenses
            .AsNoTracking()
            .Where(ce => ce.TenantId == tenantId && ce.CreatedAt >= periodStartUtc && ce.CreatedAt < periodEndExclusiveUtc)
            .ToListAsync(ct);

        // Filter expenses cleanly by effectiveBranchId / allowedBranchIds respecting multi-branch allocations
        var scopedVoucherSlices = new List<(ExpenseVoucher Voucher, Guid? SliceBranchId, decimal BaseAmount)>();
        var linkedLossKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var v in vouchers)
        {
            if (!string.IsNullOrWhiteSpace(v.LinkedReferenceType) && v.LinkedReferenceId.HasValue)
            {
                linkedLossKeys.Add($"{v.LinkedReferenceType.Trim().ToUpperInvariant()}:{v.LinkedReferenceId.Value:N}");
            }

            if (v.Allocations.Count > 0)
            {
                var rate = v.ExchangeRate > 0m ? v.ExchangeRate : 1m;
                foreach (var alloc in v.Allocations)
                {
                    if (effectiveBranchId.HasValue && alloc.BranchId != effectiveBranchId.Value) continue;
                    if (!effectiveBranchId.HasValue && allowedBranchIds != null && !allowedBranchIds.Contains(alloc.BranchId)) continue;
                    var sliceBase = Math.Round(alloc.AllocatedAmount * rate, 4, MidpointRounding.AwayFromZero);
                    scopedVoucherSlices.Add((v, alloc.BranchId, sliceBase));
                }
            }
            else
            {
                var voucherBranchId = v.BranchId ?? (v.CashBoxId.HasValue && cashBoxBranchMap.TryGetValue(v.CashBoxId.Value, out var cbBr) ? cbBr : null);
                if (effectiveBranchId.HasValue && voucherBranchId != effectiveBranchId.Value) continue;
                if (!effectiveBranchId.HasValue && allowedBranchIds != null && (!voucherBranchId.HasValue || !allowedBranchIds.Contains(voucherBranchId.Value))) continue;
                scopedVoucherSlices.Add((v, voucherBranchId, v.BaseCurrencyAmount));
            }
        }

        decimal quickCashExpensesAmount = 0m;
        var quickByBranch = new Dictionary<Guid, decimal>();
        foreach (var qe in quickExpenses)
        {
            Guid? qeBranch = qe.CashBoxId.HasValue && cashBoxBranchMap.TryGetValue(qe.CashBoxId.Value, out var br) ? br : null;
            if (effectiveBranchId.HasValue && qeBranch != effectiveBranchId.Value) continue;
            if (!effectiveBranchId.HasValue && allowedBranchIds != null && (!qeBranch.HasValue || !allowedBranchIds.Contains(qeBranch.Value))) continue;
            quickCashExpensesAmount += qe.Amount;
            if (qeBranch.HasValue)
            {
                quickByBranch[qeBranch.Value] = quickByBranch.GetValueOrDefault(qeBranch.Value) + qe.Amount;
            }
        }
        quickCashExpensesAmount = Math.Round(quickCashExpensesAmount, 4, MidpointRounding.AwayFromZero);

        // Unlinked Inventory Write-Offs / Shrinkage / Defective Losses (avoiding double-counting)
        var expiryMovements = await _context.StockMovements
            .Include(sm => sm.Items)
            .AsNoTracking()
            .Where(sm => sm.TenantId == tenantId
                         && sm.ReferenceType == "EXPIRY_LOSS"
                         && sm.MovementDate >= periodStartUtc
                         && sm.MovementDate < periodEndExclusiveUtc)
            .ToListAsync(ct);

        decimal unlinkedExpiryLoss = 0m;
        foreach (var mov in expiryMovements)
        {
            if (effectiveBranchId.HasValue && mov.BranchId != effectiveBranchId.Value) continue;
            if (!effectiveBranchId.HasValue && allowedBranchIds != null && (!mov.BranchId.HasValue || !allowedBranchIds.Contains(mov.BranchId.Value))) continue;
            if (linkedLossKeys.Contains($"EXPIRY_LOSS:{mov.Id:N}")) continue;
            unlinkedExpiryLoss += mov.Items.Sum(i => i.Quantity * i.UnitCost);
        }

        var approvedCounts = await _context.StockCounts
            .Include(sc => sc.Items)
            .AsNoTracking()
            .Where(sc => sc.TenantId == tenantId
                         && sc.Status == StockCountStatuses.Approved
                         && sc.ReviewedAtUtc.HasValue
                         && sc.ReviewedAtUtc.Value >= periodStartUtc
                         && sc.ReviewedAtUtc.Value < periodEndExclusiveUtc)
            .ToListAsync(ct);

        decimal unlinkedShrinkageLoss = 0m;
        foreach (var sc in approvedCounts)
        {
            if (effectiveBranchId.HasValue && sc.BranchId != effectiveBranchId.Value) continue;
            if (!effectiveBranchId.HasValue && allowedBranchIds != null && (!sc.BranchId.HasValue || !allowedBranchIds.Contains(sc.BranchId.Value))) continue;
            if (linkedLossKeys.Contains($"STOCK_COUNT:{sc.Id:N}")) continue;
            unlinkedShrinkageLoss += sc.Items
                .Where(it => it.Variance < 0)
                .Sum(it => Math.Abs(it.Variance) * it.UnitCost);
        }

        var defectiveLosses = await _context.DefectiveItems
            .Include(d => d.Product)
            .Include(d => d.Warehouse)
            .AsNoTracking()
            .Where(d => d.TenantId == tenantId
                        && d.SourceType == DefectiveItemSourceTypes.WarehouseDamage
                        && d.Status != DefectiveItemStatuses.RepairedRestocked
                        && d.CreatedAt >= new DateTimeOffset(periodStartUtc, TimeSpan.Zero)
                        && d.CreatedAt < new DateTimeOffset(periodEndExclusiveUtc, TimeSpan.Zero))
            .ToListAsync(ct);

        decimal unlinkedDamageLoss = 0m;
        foreach (var def in defectiveLosses)
        {
            var defBranch = def.Warehouse?.OwnerBranchId ?? def.Warehouse?.BranchId;
            if (effectiveBranchId.HasValue && defBranch != effectiveBranchId.Value) continue;
            if (!effectiveBranchId.HasValue && allowedBranchIds != null && (!defBranch.HasValue || !allowedBranchIds.Contains(defBranch.Value))) continue;
            if (linkedLossKeys.Contains($"DEFECTIVE_ITEM:{def.Id:N}")) continue;
            unlinkedDamageLoss += def.Quantity * (def.Product?.CostPrice ?? 0m);
        }

        // Load Monthly Budgets for threshold evaluation (current month around periodEndExclusive)
        var budgetService = new ExpenseBudgetEvaluator(_context);
        var budgetStatuses = await budgetService.EvaluateMonthBudgetsAsync(
            tenantId,
            periodStartUtc,
            effectiveBranchId,
            allowedBranchIds,
            branchNames,
            ct);

        return ComputeMetrics(
            periodStartUtc,
            periodEndExclusiveUtc,
            effectiveBranchId,
            grossSales,
            netSalesExclTax,
            collectedSales,
            creditAndInstallmentSales,
            totalReturnsDeducted,
            totalCogs,
            scopedVoucherSlices.Select(s => new ExpenseSliceInput(
                s.Voucher.Id,
                s.Voucher.ExpenseCategoryId,
                s.Voucher.ExpenseCategory?.Code ?? "OTHER",
                s.Voucher.ExpenseCategory?.Name ?? "أخرى",
                ExpenseGroupTypes.Normalize(s.Voucher.ExpenseCategory?.GroupType),
                s.SliceBranchId,
                s.Voucher.Allocations.Count > 0,
                s.BaseAmount)).ToList(),
            quickCashExpensesAmount,
            quickByBranch,
            Math.Round(unlinkedExpiryLoss, 4, MidpointRounding.AwayFromZero),
            Math.Round(unlinkedShrinkageLoss, 4, MidpointRounding.AwayFromZero),
            Math.Round(unlinkedDamageLoss, 4, MidpointRounding.AwayFromZero),
            Math.Round(totalTreasuryLiquidity, 4, MidpointRounding.AwayFromZero),
            branchNames,
            budgetStatuses,
            repairRevenue,
            repairPartsCost,
            repairLaborRevenue);
    }

    public record ExpenseSliceInput(
        Guid ExpenseId,
        Guid? CategoryId,
        string CategoryCode,
        string CategoryName,
        string GroupType,
        Guid? BranchId,
        bool IsAllocated,
        decimal BaseAmount);

    public static ProfitabilityReportDto ComputeMetrics(
        DateTime periodStartUtc,
        DateTime periodEndExclusiveUtc,
        Guid? branchId,
        decimal grossSales,
        decimal netSalesExclTax,
        decimal collectedSales,
        decimal creditAndInstallmentSales,
        decimal totalReturnsDeducted,
        decimal totalCogs,
        IReadOnlyList<ExpenseSliceInput> expenseSlices,
        decimal quickCashExpensesAmount,
        IReadOnlyDictionary<Guid, decimal> quickByBranch,
        decimal unlinkedExpiryLoss,
        decimal unlinkedShrinkageLoss,
        decimal unlinkedDamageLoss,
        decimal totalTreasuryLiquidity,
        IReadOnlyDictionary<Guid, string> branchNames,
        List<ExpenseBudgetStatusDto> budgetStatuses,
        decimal repairRevenue = 0m,
        decimal repairPartsCost = 0m,
        decimal repairLaborRevenue = 0m)
    {
        var grossProfit = Math.Round(netSalesExclTax - totalCogs, 4, MidpointRounding.AwayFromZero);
        var grossMarginPercent = netSalesExclTax > 0m
            ? Math.Round((grossProfit / netSalesExclTax) * 100m, 2, MidpointRounding.AwayFromZero)
            : 0m;

        decimal fixedExpenses = 0m;
        decimal variableExpenses = quickCashExpensesAmount;
        decimal marketingExpenses = 0m;
        decimal hiddenLossExpenses = 0m;

        var groupTotals = new Dictionary<string, (decimal Amount, HashSet<Guid> VoucherIds)>(StringComparer.OrdinalIgnoreCase)
        {
            [ExpenseGroupTypes.Fixed] = (0m, new HashSet<Guid>()),
            [ExpenseGroupTypes.Variable] = (quickCashExpensesAmount, new HashSet<Guid>()),
            [ExpenseGroupTypes.Marketing] = (0m, new HashSet<Guid>()),
            [ExpenseGroupTypes.HiddenLoss] = (0m, new HashSet<Guid>())
        };

        var catTotals = new Dictionary<string, (Guid? CategoryId, string Code, string Name, string GroupType, decimal Amount)>(StringComparer.OrdinalIgnoreCase);
        var branchTotals = new Dictionary<Guid, (decimal Allocated, decimal Direct)>();

        foreach (var slice in expenseSlices)
        {
            var grp = ExpenseGroupTypes.Normalize(slice.GroupType);
            if (grp == ExpenseGroupTypes.Fixed) fixedExpenses += slice.BaseAmount;
            else if (grp == ExpenseGroupTypes.Marketing) marketingExpenses += slice.BaseAmount;
            else if (grp == ExpenseGroupTypes.HiddenLoss) hiddenLossExpenses += slice.BaseAmount;
            else variableExpenses += slice.BaseAmount;

            var prevGrp = groupTotals[grp];
            prevGrp.VoucherIds.Add(slice.ExpenseId);
            groupTotals[grp] = (prevGrp.Amount + slice.BaseAmount, prevGrp.VoucherIds);

            var catKey = slice.CategoryId?.ToString("N") ?? slice.CategoryCode;
            if (catTotals.TryGetValue(catKey, out var existingCat))
            {
                catTotals[catKey] = (existingCat.CategoryId, existingCat.Code, existingCat.Name, existingCat.GroupType, existingCat.Amount + slice.BaseAmount);
            }
            else
            {
                catTotals[catKey] = (slice.CategoryId, slice.CategoryCode, slice.CategoryName, grp, slice.BaseAmount);
            }

            if (slice.BranchId.HasValue)
            {
                var brPrev = branchTotals.GetValueOrDefault(slice.BranchId.Value);
                branchTotals[slice.BranchId.Value] = slice.IsAllocated
                    ? (brPrev.Allocated + slice.BaseAmount, brPrev.Direct)
                    : (brPrev.Allocated, brPrev.Direct + slice.BaseAmount);
            }
        }

        if (quickCashExpensesAmount > 0m)
        {
            const string quickKey = "HOSPITALITY_PETTY_CASH_QUICK";
            catTotals[quickKey] = (null, "HOSPITALITY_PETTY_CASH", "Quick POS Cash Expenses", ExpenseGroupTypes.Variable, quickCashExpensesAmount);
            foreach (var kv in quickByBranch)
            {
                var brPrev = branchTotals.GetValueOrDefault(kv.Key);
                branchTotals[kv.Key] = (brPrev.Allocated, brPrev.Direct + kv.Value);
            }
        }

        fixedExpenses = Math.Round(fixedExpenses, 4, MidpointRounding.AwayFromZero);
        variableExpenses = Math.Round(variableExpenses, 4, MidpointRounding.AwayFromZero);
        marketingExpenses = Math.Round(marketingExpenses, 4, MidpointRounding.AwayFromZero);
        hiddenLossExpenses = Math.Round(hiddenLossExpenses, 4, MidpointRounding.AwayFromZero);

        var totalOperatingExpenses = Math.Round(
            fixedExpenses + variableExpenses + marketingExpenses + hiddenLossExpenses,
            4,
            MidpointRounding.AwayFromZero);

        var totalUnlinkedLosses = Math.Round(
            unlinkedExpiryLoss + unlinkedShrinkageLoss + unlinkedDamageLoss,
            4,
            MidpointRounding.AwayFromZero);

        // Losses are preserved truthfully as negative net profit (never clamped to 0)
        var trueNetProfit = Math.Round(
            grossProfit - totalOperatingExpenses - totalUnlinkedLosses,
            4,
            MidpointRounding.AwayFromZero);

        var netProfitMarginPercent = netSalesExclTax > 0m
            ? Math.Round((trueNetProfit / netSalesExclTax) * 100m, 2, MidpointRounding.AwayFromZero)
            : 0m;

        var periodDays = Math.Max(1, (int)Math.Ceiling((periodEndExclusiveUtc - periodStartUtc).TotalDays));
        var totalOutflowAndLosses = totalOperatingExpenses + totalUnlinkedLosses;
        var dailyBurnRate = Math.Round(totalOutflowAndLosses / periodDays, 4, MidpointRounding.AwayFromZero);
        var monthlyBurnRate = Math.Round(dailyBurnRate * 30m, 4, MidpointRounding.AwayFromZero);

        // Contribution margin after variable + marketing + hidden losses
        var variableAndLossTotal = variableExpenses + marketingExpenses + hiddenLossExpenses + totalUnlinkedLosses;
        var contributionMargin = grossProfit - variableAndLossTotal;
        var contributionMarginRatio = netSalesExclTax > 0m ? contributionMargin / netSalesExclTax : 0m;
        var contributionMarginRatioPercent = Math.Round(contributionMarginRatio * 100m, 2, MidpointRounding.AwayFromZero);

        decimal? breakEvenRevenueTarget = contributionMarginRatio > 0.0001m
            ? Math.Round(fixedExpenses / contributionMarginRatio, 4, MidpointRounding.AwayFromZero)
            : null;

        var breakEvenProgressPercent = breakEvenRevenueTarget.HasValue && breakEvenRevenueTarget.Value > 0m
            ? Math.Round((netSalesExclTax / breakEvenRevenueTarget.Value) * 100m, 2, MidpointRounding.AwayFromZero)
            : (fixedExpenses == 0m && netSalesExclTax > 0m && contributionMargin >= 0m ? 100m : 0m);

        var isBreakEvenReached = breakEvenRevenueTarget.HasValue
            ? netSalesExclTax >= breakEvenRevenueTarget.Value
            : (fixedExpenses == 0m && trueNetProfit >= 0m);

        var totalOutflowDenominator = totalOperatingExpenses > 0m ? totalOperatingExpenses : 1m;

        var groupBreakdown = new[]
        {
            ExpenseGroupTypes.Fixed,
            ExpenseGroupTypes.Variable,
            ExpenseGroupTypes.Marketing,
            ExpenseGroupTypes.HiddenLoss
        }
        .Select(g =>
        {
            var data = groupTotals[g];
            var amt = Math.Round(data.Amount, 4, MidpointRounding.AwayFromZero);
            var share = totalOperatingExpenses > 0m ? Math.Round((amt / totalOutflowDenominator) * 100m, 2, MidpointRounding.AwayFromZero) : 0m;
            return new ProfitabilityGroupBreakdownDto(g, amt, share, data.VoucherIds.Count);
        })
        .ToList();

        var topCategories = catTotals.Values
            .OrderByDescending(c => c.Amount)
            .Take(8)
            .Select(c => new ProfitabilityTopCategoryDto(
                c.CategoryId,
                c.Code,
                c.Name,
                c.GroupType,
                Math.Round(c.Amount, 4, MidpointRounding.AwayFromZero),
                totalOperatingExpenses > 0m ? Math.Round((c.Amount / totalOutflowDenominator) * 100m, 2, MidpointRounding.AwayFromZero) : 0m))
            .ToList();

        var branchBreakdown = branchTotals
            .Select(kv => new ProfitabilityBranchBreakdownDto(
                kv.Key,
                branchNames.TryGetValue(kv.Key, out var name) ? name : kv.Key.ToString()[..8],
                Math.Round(kv.Value.Allocated, 4, MidpointRounding.AwayFromZero),
                Math.Round(kv.Value.Direct, 4, MidpointRounding.AwayFromZero),
                Math.Round(kv.Value.Allocated + kv.Value.Direct, 4, MidpointRounding.AwayFromZero)))
            .OrderByDescending(b => b.TotalAmount)
            .ToList();

        return new ProfitabilityReportDto(
            periodStartUtc,
            periodEndExclusiveUtc,
            periodDays,
            branchId,
            Math.Round(grossSales, 4, MidpointRounding.AwayFromZero),
            netSalesExclTax,
            Math.Round(collectedSales, 4, MidpointRounding.AwayFromZero),
            Math.Round(creditAndInstallmentSales, 4, MidpointRounding.AwayFromZero),
            Math.Round(totalReturnsDeducted, 4, MidpointRounding.AwayFromZero),
            totalCogs,
            grossProfit,
            grossMarginPercent,
            fixedExpenses,
            variableExpenses,
            marketingExpenses,
            hiddenLossExpenses,
            quickCashExpensesAmount,
            totalOperatingExpenses,
            unlinkedExpiryLoss,
            unlinkedShrinkageLoss,
            unlinkedDamageLoss,
            totalUnlinkedLosses,
            trueNetProfit,
            netProfitMarginPercent,
            dailyBurnRate,
            monthlyBurnRate,
            contributionMarginRatioPercent,
            breakEvenRevenueTarget,
            breakEvenProgressPercent,
            isBreakEvenReached,
            totalTreasuryLiquidity,
            false,
            groupBreakdown,
            topCategories,
            branchBreakdown,
            budgetStatuses,
            Math.Round(repairRevenue, 4, MidpointRounding.AwayFromZero),
            Math.Round(repairPartsCost, 4, MidpointRounding.AwayFromZero),
            Math.Round(repairLaborRevenue, 4, MidpointRounding.AwayFromZero));
    }

    public static ProfitabilitySimulationResultDto ComputeWhatIf(
        ProfitabilityReportDto baseline,
        ProfitabilitySimulationRequest request)
    {
        var baselineVarAndLoss = baseline.VariableExpenses + baseline.MarketingExpenses + baseline.HiddenLossExpenses + baseline.TotalUnlinkedLosses;

        var salesMultiplier = 1m + (request.SalesGrowthDeltaPercent / 100m);
        var rawSimSales = Math.Round(baseline.NetSalesExclTax * salesMultiplier, 4, MidpointRounding.AwayFromZero);
        var simSales = rawSimSales < 0m ? 0m : rawSimSales;

        var baselineGrossMarginRatio = baseline.NetSalesExclTax > 0m ? baseline.GrossProfit / baseline.NetSalesExclTax : 0m;
        var simGrossMarginRatio = Math.Clamp(baselineGrossMarginRatio + (request.MarginDeltaPercent / 100m), -1m, 0.99m);
        var simGrossProfit = Math.Round(simSales * simGrossMarginRatio, 4, MidpointRounding.AwayFromZero);
        var simCogs = Math.Round(simSales - simGrossProfit, 4, MidpointRounding.AwayFromZero);

        var rawSimFixed = Math.Round(baseline.FixedExpenses + request.FixedOverheadDelta, 4, MidpointRounding.AwayFromZero);
        var simFixed = rawSimFixed < 0m ? 0m : rawSimFixed;

        var baselineVariableRatio = baseline.NetSalesExclTax > 0m ? baselineVarAndLoss / baseline.NetSalesExclTax : 0m;
        decimal simVarAndMarketing;
        if (baseline.NetSalesExclTax > 0m)
        {
            var rawVarRatio = baselineVariableRatio + (request.VariableRatioDeltaPercent / 100m);
            var simVarRatio = rawVarRatio < 0m ? 0m : rawVarRatio;
            simVarAndMarketing = Math.Round(simSales * simVarRatio, 4, MidpointRounding.AwayFromZero);
        }
        else
        {
            var rawFactor = 1m + (request.VariableRatioDeltaPercent / 100m);
            var ratioFactor = rawFactor < 0m ? 0m : rawFactor;
            simVarAndMarketing = Math.Round(baselineVarAndLoss * ratioFactor, 4, MidpointRounding.AwayFromZero);
        }

        var simTotalExpenses = Math.Round(simFixed + simVarAndMarketing, 4, MidpointRounding.AwayFromZero);
        var simNetProfit = Math.Round(simGrossProfit - simTotalExpenses, 4, MidpointRounding.AwayFromZero);
        var simDelta = Math.Round(simNetProfit - baseline.TrueNetProfit, 4, MidpointRounding.AwayFromZero);

        var simContributionRatio = simSales > 0m ? (simGrossProfit - simVarAndMarketing) / simSales : 0m;
        decimal? simBreakEven = simContributionRatio > 0.0001m
            ? Math.Round(simFixed / simContributionRatio, 4, MidpointRounding.AwayFromZero)
            : null;

        var simDailyBurn = Math.Round(simTotalExpenses / Math.Max(1, baseline.PeriodDays), 4, MidpointRounding.AwayFromZero);
        var simMonthlyBurn = Math.Round(simDailyBurn * 30m, 4, MidpointRounding.AwayFromZero);

        return new ProfitabilitySimulationResultDto(
            baseline.NetSalesExclTax,
            baseline.GrossProfit,
            baseline.FixedExpenses,
            baselineVarAndLoss,
            baseline.TrueNetProfit,
            baseline.BreakEvenRevenueTarget,
            simSales,
            simCogs,
            simGrossProfit,
            Math.Round(simGrossMarginRatio * 100m, 2, MidpointRounding.AwayFromZero),
            simFixed,
            simVarAndMarketing,
            simTotalExpenses,
            simNetProfit,
            simDelta,
            simBreakEven,
            simDailyBurn,
            simMonthlyBurn,
            simNetProfit > 0m);
    }

    public static List<ProfitabilityInsightItemDto> BuildDeterministicInsights(
        ProfitabilityReportDto current,
        ProfitabilityReportDto previous)
    {
        var list = new List<ProfitabilityInsightItemDto>();

        foreach (var b in current.BudgetStatuses.Where(x => x.IsExceeded || x.IsWarning).OrderByDescending(x => x.UtilizationPercent).Take(3))
        {
            list.Add(new ProfitabilityInsightItemDto(
                b.IsExceeded ? "INSIGHT_BUDGET_EXCEEDED" : "INSIGHT_BUDGET_WARNING",
                b.IsExceeded ? "CRITICAL" : "WARNING",
                b.CategoryCode,
                b.BranchName,
                new Dictionary<string, object>
                {
                    ["categoryName"] = b.CategoryName,
                    ["utilizationPercent"] = b.UtilizationPercent,
                    ["spent"] = b.SpentThisMonth,
                    ["limit"] = b.LimitAmount
                }));
        }

        if (previous.DailyBurnRate > 0m && current.DailyBurnRate > previous.DailyBurnRate * 1.20m)
        {
            var spikePct = Math.Round(((current.DailyBurnRate - previous.DailyBurnRate) / previous.DailyBurnRate) * 100m, 1);
            list.Add(new ProfitabilityInsightItemDto(
                "INSIGHT_BURN_SPIKE",
                "WARNING",
                "BURN_RATE",
                null,
                new Dictionary<string, object>
                {
                    ["currentDailyBurn"] = current.DailyBurnRate,
                    ["previousDailyBurn"] = previous.DailyBurnRate,
                    ["spikePercent"] = spikePct
                }));
        }

        if (current.TotalUnlinkedLosses > 0m)
        {
            list.Add(new ProfitabilityInsightItemDto(
                "INSIGHT_UNLINKED_LOSS",
                "WARNING",
                "HIDDEN_LOSS",
                null,
                new Dictionary<string, object>
                {
                    ["unlinkedLosses"] = current.TotalUnlinkedLosses,
                    ["expiryLoss"] = current.UnlinkedExpiryWriteOffLoss,
                    ["shrinkageLoss"] = current.UnlinkedShrinkageLoss
                }));
        }

        if (!current.IsBreakEvenReached && current.BreakEvenRevenueTarget.HasValue && current.BreakEvenRevenueTarget.Value > current.NetSalesExclTax)
        {
            var gap = Math.Round(current.BreakEvenRevenueTarget.Value - current.NetSalesExclTax, 2);
            list.Add(new ProfitabilityInsightItemDto(
                "INSIGHT_BELOW_BREAK_EVEN",
                current.TrueNetProfit < 0m ? "CRITICAL" : "WARNING",
                "BREAK_EVEN",
                null,
                new Dictionary<string, object>
                {
                    ["gapAmount"] = gap,
                    ["targetRevenue"] = current.BreakEvenRevenueTarget.Value,
                    ["progressPercent"] = current.BreakEvenProgressPercent
                }));
        }

        var topDriver = current.TopExpenseCategories.FirstOrDefault();
        if (topDriver != null && topDriver.Amount > 0m)
        {
            list.Add(new ProfitabilityInsightItemDto(
                "INSIGHT_TOP_COST_DRIVER",
                "INFO",
                topDriver.CategoryCode,
                null,
                new Dictionary<string, object>
                {
                    ["categoryName"] = topDriver.CategoryName,
                    ["amount"] = topDriver.Amount,
                    ["sharePercent"] = topDriver.SharePercent
                }));
        }

        return list;
    }

    public static (DateTime MonthStartUtc, DateTime MonthEndExclusiveUtc) GetBaghdadMonthBoundsUtc(DateTime referenceUtc)
    {
        var normalizedUtc = referenceUtc.Kind switch
        {
            DateTimeKind.Utc => referenceUtc,
            DateTimeKind.Local => referenceUtc.ToUniversalTime(),
            _ => DateTime.SpecifyKind(referenceUtc, DateTimeKind.Utc)
        };
        var baghdadNow = normalizedUtc.AddHours(3);
        var monthStartLocalUtcBase = new DateTime(baghdadNow.Year, baghdadNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var monthStartUtc = monthStartLocalUtcBase.AddHours(-3);
        var monthEndExclusiveUtc = monthStartLocalUtcBase.AddMonths(1).AddHours(-3);
        return (monthStartUtc, monthEndExclusiveUtc);
    }
}

internal sealed class ExpenseBudgetEvaluator
{
    private readonly AppDbContext _context;

    public ExpenseBudgetEvaluator(AppDbContext context)
    {
        _context = context;
    }

    public async Task<List<ExpenseBudgetStatusDto>> EvaluateMonthBudgetsAsync(
        Guid tenantId,
        DateTime referenceUtc,
        Guid? effectiveBranchId,
        IReadOnlyList<Guid>? allowedBranchIds,
        IReadOnlyDictionary<Guid, string> branchNames,
        CancellationToken ct = default)
    {
        var (monthStartUtc, monthEndExclusiveUtc) = ProfitabilityEngineService.GetBaghdadMonthBoundsUtc(referenceUtc);

        var budgets = await _context.ExpenseBudgets
            .Include(b => b.Category)
            .AsNoTracking()
            .Where(b => b.TenantId == tenantId && b.PeriodType == "Monthly")
            .ToListAsync(ct);

        var categoriesWithCaps = await _context.ExpenseCategories
            .AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.IsActive && c.MonthlyBudgetCap > 0)
            .ToListAsync(ct);

        var vouchers = await _context.ExpenseVouchers
            .Include(v => v.Allocations)
            .AsNoTracking()
            .Where(v => v.TenantId == tenantId
                        && (v.Status == ExpenseVoucherStatuses.Approved || v.Status == ExpenseVoucherStatuses.Posted)
                        && v.VoucherDate >= monthStartUtc
                        && v.VoucherDate < monthEndExclusiveUtc
                        && v.ExpenseCategoryId.HasValue)
            .ToListAsync(ct);

        decimal CalculateSpent(Guid categoryId, Guid? targetBranchId)
        {
            decimal total = 0m;
            foreach (var v in vouchers)
            {
                if (v.ExpenseCategoryId != categoryId) continue;
                if (v.Allocations.Count > 0)
                {
                    var rate = v.ExchangeRate > 0m ? v.ExchangeRate : 1m;
                    foreach (var alloc in v.Allocations)
                    {
                        if (targetBranchId.HasValue && alloc.BranchId != targetBranchId.Value) continue;
                        if (!targetBranchId.HasValue && allowedBranchIds != null && !allowedBranchIds.Contains(alloc.BranchId)) continue;
                        total += Math.Round(alloc.AllocatedAmount * rate, 4, MidpointRounding.AwayFromZero);
                    }
                }
                else
                {
                    if (targetBranchId.HasValue && v.BranchId != targetBranchId.Value) continue;
                    if (!targetBranchId.HasValue && allowedBranchIds != null && (!v.BranchId.HasValue || !allowedBranchIds.Contains(v.BranchId.Value))) continue;
                    total += v.BaseCurrencyAmount;
                }
            }
            return Math.Round(total, 4, MidpointRounding.AwayFromZero);
        }

        var results = new List<ExpenseBudgetStatusDto>();
        var coveredPairs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var b in budgets)
        {
            if (effectiveBranchId.HasValue && b.BranchId.HasValue && b.BranchId.Value != effectiveBranchId.Value) continue;
            if (b.Category == null) continue;

            var branchScope = b.BranchId ?? effectiveBranchId;
            coveredPairs.Add($"{b.CategoryId:N}:{branchScope?.ToString("N") ?? "all"}");

            var spent = CalculateSpent(b.CategoryId, branchScope);
            var util = b.LimitAmount > 0m ? Math.Round((spent / b.LimitAmount) * 100m, 2, MidpointRounding.AwayFromZero) : 0m;
            var isExceeded = b.LimitAmount > 0m && spent >= b.LimitAmount;
            var isWarning = b.LimitAmount > 0m && !isExceeded && util >= b.WarningThresholdPercent;

            results.Add(new ExpenseBudgetStatusDto(
                b.CategoryId,
                b.Category.Code,
                b.Category.Name,
                ExpenseGroupTypes.Normalize(b.Category.GroupType),
                b.BranchId,
                b.BranchId.HasValue && branchNames.TryGetValue(b.BranchId.Value, out var bn) ? bn : null,
                b.LimitAmount,
                b.WarningThresholdPercent,
                spent,
                util,
                isWarning,
                isExceeded));
        }

        // Fallback evaluation for categories that only set MonthlyBudgetCap on ExpenseCategory
        foreach (var c in categoriesWithCaps)
        {
            var pairKey = $"{c.Id:N}:{effectiveBranchId?.ToString("N") ?? "all"}";
            if (coveredPairs.Contains(pairKey)) continue;

            var spent = CalculateSpent(c.Id, effectiveBranchId);
            var util = Math.Round((spent / c.MonthlyBudgetCap) * 100m, 2, MidpointRounding.AwayFromZero);
            var isExceeded = spent >= c.MonthlyBudgetCap;
            var isWarning = !isExceeded && util >= 80m;

            results.Add(new ExpenseBudgetStatusDto(
                c.Id,
                c.Code,
                c.Name,
                ExpenseGroupTypes.Normalize(c.GroupType),
                effectiveBranchId,
                effectiveBranchId.HasValue && branchNames.TryGetValue(effectiveBranchId.Value, out var bn) ? bn : null,
                c.MonthlyBudgetCap,
                80m,
                spent,
                util,
                isWarning,
                isExceeded));
        }

        return results.OrderByDescending(r => r.UtilizationPercent).ToList();
    }
}
