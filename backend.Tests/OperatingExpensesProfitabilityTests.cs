using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging.Abstractions;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Controllers;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;
using Xunit;

namespace ERP.Warehouse.Tests;

public class OperatingExpensesProfitabilityTests
{
    private static AuthorizationFilterContext CreateAuthFilterContext(ClaimsPrincipal user)
    {
        var httpContext = new DefaultHttpContext { User = user };
        var actionContext = new ActionContext(httpContext, new RouteData(), new ActionDescriptor());
        return new AuthorizationFilterContext(actionContext, new List<IFilterMetadata>());
    }

    private static ClaimsPrincipal CreatePrincipal(string role, IEnumerable<string> permissions)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
            new("tenant_id", Guid.NewGuid().ToString()),
            new(ClaimTypes.Role, role)
        };
        foreach (var perm in permissions)
        {
            claims.Add(new Claim("permissions", perm));
        }
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer"));
    }

    [Fact]
    public void ProfitabilityAndExpensesControllers_EnforceAuthorizeAndExpectedPermissions()
    {
        var profType = typeof(ProfitabilityController);
        Assert.NotNull(profType.GetCustomAttribute<AuthorizeAttribute>());

        foreach (var methodName in new[] { nameof(ProfitabilityController.GetProfitability), nameof(ProfitabilityController.SimulateWhatIf), nameof(ProfitabilityController.GetInsights) })
        {
            var method = profType.GetMethod(methodName);
            Assert.NotNull(method);
            var perm = method!.GetCustomAttribute<HasPermissionAttribute>();
            Assert.NotNull(perm);
            Assert.Equal(Permissions.Reports.FinancialReports, perm!.Permission);
        }

        var expType = typeof(ExpensesController);
        Assert.NotNull(expType.GetCustomAttribute<AuthorizeAttribute>());
        Assert.Equal(
            Permissions.Treasury.ExpensesCreate,
            expType.GetMethod(nameof(ExpensesController.SeedDefaultCategories))!.GetCustomAttribute<HasPermissionAttribute>()!.Permission);
        Assert.Equal(
            Permissions.Treasury.ExpensesView,
            expType.GetMethod(nameof(ExpensesController.GetBudgets))!.GetCustomAttribute<HasPermissionAttribute>()!.Permission);
        Assert.Equal(
            Permissions.Treasury.ExpensesEdit,
            expType.GetMethod(nameof(ExpensesController.UpsertBudget))!.GetCustomAttribute<HasPermissionAttribute>()!.Permission);
    }

    [Theory]
    [InlineData(UserRole.Cashier, false)]
    [InlineData(UserRole.Storekeeper, false)]
    [InlineData(UserRole.Accountant, true)]
    [InlineData(UserRole.SuperAdmin, true)]
    public async Task FinancialReportsPermissionFilter_BlocksCashierAndStorekeeper(UserRole role, bool expectedAllowed)
    {
        var defaults = Permissions.GetDefaultsByRoleName(role.ToString());
        var filter = new PermissionAuthorizationFilter(Permissions.Reports.FinancialReports);
        var context = CreateAuthFilterContext(CreatePrincipal(role.ToString(), defaults));

        await filter.OnAuthorizationAsync(context);

        if (expectedAllowed)
        {
            Assert.Null(context.Result);
        }
        else
        {
            var obj = Assert.IsType<ObjectResult>(context.Result);
            Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
        }
    }

    [Fact]
    public async Task VoidVoucher_NonAdminPrincipal_Returns403Forbidden()
    {
        var controller = new ExpensesController(null!, NullLogger<ExpensesController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = CreatePrincipal("Cashier", new[] { Permissions.Treasury.ExpensesView })
                }
            }
        };

        var result = await controller.VoidVoucher(Guid.NewGuid(), new VoidExpenseVoucherRequest("Wrong amount"), null);
        var objResult = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, objResult.StatusCode);
        var payload = Assert.IsType<ApiResponse<ExpenseVoucherDto>>(objResult.Value);
        Assert.False(payload.Success);
        Assert.Equal("ERR_FORBIDDEN_ACTION", payload.ErrorCode);
    }

    [Fact]
    public void DefaultMahruqatCatalog_ContainsAll15StandardCategoriesAcrossGroups()
    {
        var items = ExpenseDefaultCategoryCatalog.Items;
        Assert.Equal(15, items.Count);
        Assert.Equal(15, items.Select(x => x.Code).Distinct(StringComparer.OrdinalIgnoreCase).Count());

        Assert.Contains(items, x => x.Code == "RENT" && x.GroupType == ExpenseGroupTypes.Fixed);
        Assert.Contains(items, x => x.Code == "SALARIES" && x.GroupType == ExpenseGroupTypes.Fixed);
        Assert.Contains(items, x => x.Code == "PACKAGING_SUPPLIES" && x.GroupType == ExpenseGroupTypes.Variable);
        Assert.Contains(items, x => x.Code == "PAID_ADS_MARKETING" && x.GroupType == ExpenseGroupTypes.Marketing);
        Assert.Contains(items, x => x.Code == "EXPIRY_DAMAGE_LOSS" && x.GroupType == ExpenseGroupTypes.HiddenLoss);
        Assert.Contains(items, x => x.Code == "SHRINKAGE_VARIANCE" && x.GroupType == ExpenseGroupTypes.HiddenLoss);
        Assert.Contains(items, x => x.Code == "BAD_DEBTS" && x.GroupType == ExpenseGroupTypes.HiddenLoss);
        Assert.Contains(items, x => x.Code == "EQUIPMENT_DEPRECIATION" && x.GroupType == ExpenseGroupTypes.HiddenLoss);
    }

    [Fact]
    public void ValidateAllocationMath_MultiBranchSplitsMustSumExactlyTo100AndVoucherTotal()
    {
        var branchA = Guid.NewGuid();
        var branchB = Guid.NewGuid();

        var valid = ExpenseService.ValidateAllocationMath(
            1000.0000m,
            new List<ExpenseAllocationInputDto>
            {
                new(branchA, null, 60m),
                new(branchB, null, 40m)
            });

        Assert.True(valid.Success);
        Assert.Null(valid.ErrorCode);
        Assert.Equal(2, valid.Items.Count);
        Assert.Equal(600m, valid.Items[0].Amount);
        Assert.Equal(400m, valid.Items[1].Amount);

        var mismatchedSum = ExpenseService.ValidateAllocationMath(
            1000m,
            new List<ExpenseAllocationInputDto>
            {
                new(branchA, null, 55m),
                new(branchB, null, 30m)
            });

        Assert.False(mismatchedSum.Success);
        Assert.Equal("ERR_EXPENSE_INVALID_ALLOCATION", mismatchedSum.ErrorCode);

        var duplicateBranches = ExpenseService.ValidateAllocationMath(
            1000m,
            new List<ExpenseAllocationInputDto>
            {
                new(branchA, 500m, 50m),
                new(branchA, 500m, 50m)
            });

        Assert.False(duplicateBranches.Success);
        Assert.Equal("ERR_EXPENSE_INVALID_ALLOCATION", duplicateBranches.ErrorCode);
    }

    [Fact]
    public void NormalizeAndValidateVoucherDate_RejectsLockedPeriodAndFarFuture()
    {
        var lockedBefore = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
        ExpenseService.NormalizeAndValidateVoucherDate(
            new DateTime(2026, 10, 15, 0, 0, 0, DateTimeKind.Utc),
            out var lockedErr,
            lockedBefore);
        Assert.Equal("ERR_EXPENSE_LOCKED_PERIOD", lockedErr);

        ExpenseService.NormalizeAndValidateVoucherDate(
            DateTime.UtcNow.AddDays(10),
            out var futureErr,
            null);
        Assert.Equal("ERR_EXPENSE_LOCKED_PERIOD", futureErr);

        var validDate = new DateTime(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc);
        var normalized = ExpenseService.NormalizeAndValidateVoucherDate(validDate, out var okErr, lockedBefore);
        Assert.Null(okErr);
        Assert.Equal(DateTimeKind.Utc, normalized.Kind);
    }

    [Fact]
    public void ComputeMetrics_PreservesNegativeNetProfitAndSplitsBranchAllocationsAndBreakEven()
    {
        var branchA = Guid.NewGuid();
        var branchB = Guid.NewGuid();
        var rentCatId = Guid.NewGuid();
        var adsCatId = Guid.NewGuid();

        var startUtc = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
        var endUtc = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc); // 30 days

        var slices = new List<ProfitabilityEngineService.ExpenseSliceInput>
        {
            new(Guid.NewGuid(), rentCatId, "RENT", "Rent", ExpenseGroupTypes.Fixed, branchA, true, 600000m),
            new(Guid.NewGuid(), rentCatId, "RENT", "Rent", ExpenseGroupTypes.Fixed, branchB, true, 400000m),
            new(Guid.NewGuid(), adsCatId, "PAID_ADS_MARKETING", "Paid Ads", ExpenseGroupTypes.Marketing, branchA, false, 200000m)
        };

        var branchNames = new Dictionary<Guid, string>
        {
            [branchA] = "Baghdad Main",
            [branchB] = "Basra Branch"
        };

        var report = ProfitabilityEngineService.ComputeMetrics(
            startUtc,
            endUtc,
            null,
            grossSales: 4000000m,
            netSalesExclTax: 3600000m,
            collectedSales: 3000000m,
            creditAndInstallmentSales: 600000m,
            totalReturnsDeducted: 400000m,
            totalCogs: 2600000m,
            expenseSlices: slices,
            quickCashExpensesAmount: 50000m,
            quickByBranch: new Dictionary<Guid, decimal> { [branchB] = 50000m },
            unlinkedExpiryLoss: 150000m,
            unlinkedShrinkageLoss: 50000m,
            unlinkedDamageLoss: 0m,
            totalTreasuryLiquidity: 2500000m,
            branchNames: branchNames,
            budgetStatuses: new List<ExpenseBudgetStatusDto>());

        // Gross profit = 3,600,000 - 2,600,000 = 1,000,000
        Assert.Equal(1000000m, report.GrossProfit);
        Assert.Equal(1000000m, report.FixedExpenses);
        Assert.Equal(50000m, report.VariableExpenses);
        Assert.Equal(200000m, report.MarketingExpenses);
        Assert.Equal(1250000m, report.TotalOperatingExpenses);
        Assert.Equal(200000m, report.TotalUnlinkedLosses);

        // TrueNetProfit = 1,000,000 - 1,250,000 - 200,000 = -450,000 (NO Math.Max clamping!)
        Assert.Equal(-450000m, report.TrueNetProfit);
        Assert.True(report.TrueNetProfit < 0m);

        // Contribution Margin = (1,000,000 - (50,000 + 200,000 + 200,000)) / 3,600,000 = 550,000 / 3,600,000
        Assert.NotNull(report.BreakEvenRevenueTarget);
        Assert.True(report.BreakEvenRevenueTarget!.Value > 3600000m);
        Assert.False(report.IsBreakEvenReached);

        // Total burn = 1,450,000 / 30 days = 48,333.3333
        Assert.Equal(Math.Round(1450000m / 30m, 4, MidpointRounding.AwayFromZero), report.DailyBurnRate);
        Assert.Equal(2, report.BranchBreakdown.Count);
        Assert.Equal(800000m, report.BranchBreakdown.Single(b => b.BranchId == branchA).TotalAmount);
        Assert.Equal(450000m, report.BranchBreakdown.Single(b => b.BranchId == branchB).TotalAmount);
    }

    [Fact]
    public void ComputeMetrics_ReturnsNullBreakEvenTarget_WhenContributionMarginIsNonPositive()
    {
        var report = ProfitabilityEngineService.ComputeMetrics(
            new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
            null,
            grossSales: 500m,
            netSalesExclTax: 500m,
            collectedSales: 500m,
            creditAndInstallmentSales: 0m,
            totalReturnsDeducted: 0m,
            totalCogs: 600m, // Negative gross margin
            expenseSlices: new List<ProfitabilityEngineService.ExpenseSliceInput>(),
            quickCashExpensesAmount: 0m,
            quickByBranch: new Dictionary<Guid, decimal>(),
            unlinkedExpiryLoss: 0m,
            unlinkedShrinkageLoss: 0m,
            unlinkedDamageLoss: 0m,
            totalTreasuryLiquidity: 0m,
            branchNames: new Dictionary<Guid, string>(),
            budgetStatuses: new List<ExpenseBudgetStatusDto>());

        Assert.Null(report.BreakEvenRevenueTarget);
        Assert.Equal(-100m, report.TrueNetProfit);
    }

    [Fact]
    public void ComputeWhatIf_CalculatesAccurateProfitDeltaWithoutMutatingBaseline()
    {
        var baseline = ProfitabilityEngineService.ComputeMetrics(
            new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
            null,
            grossSales: 10000m,
            netSalesExclTax: 10000m,
            collectedSales: 10000m,
            creditAndInstallmentSales: 0m,
            totalReturnsDeducted: 0m,
            totalCogs: 7000m, // 30% gross margin, GrossProfit = 3000
            expenseSlices: new List<ProfitabilityEngineService.ExpenseSliceInput>
            {
                new(Guid.NewGuid(), Guid.NewGuid(), "RENT", "Rent", ExpenseGroupTypes.Fixed, null, false, 1500m),
                new(Guid.NewGuid(), Guid.NewGuid(), "PACKAGING_SUPPLIES", "Packaging", ExpenseGroupTypes.Variable, null, false, 500m)
            },
            quickCashExpensesAmount: 0m,
            quickByBranch: new Dictionary<Guid, decimal>(),
            unlinkedExpiryLoss: 0m,
            unlinkedShrinkageLoss: 0m,
            unlinkedDamageLoss: 0m,
            totalTreasuryLiquidity: 5000m,
            branchNames: new Dictionary<Guid, string>(),
            budgetStatuses: new List<ExpenseBudgetStatusDto>());

        Assert.Equal(1000m, baseline.TrueNetProfit); // 3000 - 2000

        var sim = ProfitabilityEngineService.ComputeWhatIf(
            baseline,
            new ProfitabilitySimulationRequest(
                SalesGrowthDeltaPercent: 20m,     // NetSales -> 12000
                MarginDeltaPercent: 0m,           // 30% => GrossProfit -> 3600
                FixedOverheadDelta: -200m,        // Fixed -> 1300
                VariableRatioDeltaPercent: 0m));  // Var stays 5% of 12000 = 600

        Assert.Equal(12000m, sim.SimulatedNetSales);
        Assert.Equal(3600m, sim.SimulatedGrossProfit);
        Assert.Equal(1300m, sim.SimulatedFixedExpenses);
        Assert.Equal(600m, sim.SimulatedVariableAndMarketing);
        Assert.Equal(1700m, sim.SimulatedTrueNetProfit); // 3600 - 1300 - 600
        Assert.Equal(700m, sim.SimulatedNetProfitDelta);
        Assert.Equal(1000m, baseline.TrueNetProfit); // Baseline remains immutable
    }

    [Fact]
    public void BuildDeterministicInsights_EmitsBudgetAndSpikeAndUnlinkedLossSignals()
    {
        var previous = ProfitabilityEngineService.ComputeMetrics(
            new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc),
            null,
            grossSales: 5000m,
            netSalesExclTax: 5000m,
            collectedSales: 5000m,
            creditAndInstallmentSales: 0m,
            totalReturnsDeducted: 0m,
            totalCogs: 3000m,
            expenseSlices: new List<ProfitabilityEngineService.ExpenseSliceInput>
            {
                new(Guid.NewGuid(), Guid.NewGuid(), "RENT", "Rent", ExpenseGroupTypes.Fixed, null, false, 1000m)
            },
            quickCashExpensesAmount: 0m,
            quickByBranch: new Dictionary<Guid, decimal>(),
            unlinkedExpiryLoss: 0m,
            unlinkedShrinkageLoss: 0m,
            unlinkedDamageLoss: 0m,
            totalTreasuryLiquidity: 0m,
            branchNames: new Dictionary<Guid, string>(),
            budgetStatuses: new List<ExpenseBudgetStatusDto>());

        var budgets = new List<ExpenseBudgetStatusDto>
        {
            new(Guid.NewGuid(), "PAID_ADS_MARKETING", "Paid Ads", ExpenseGroupTypes.Marketing, null, null, 500m, 80m, 650m, 130m, false, true)
        };

        var current = ProfitabilityEngineService.ComputeMetrics(
            new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
            null,
            grossSales: 5000m,
            netSalesExclTax: 5000m,
            collectedSales: 5000m,
            creditAndInstallmentSales: 0m,
            totalReturnsDeducted: 0m,
            totalCogs: 3000m,
            expenseSlices: new List<ProfitabilityEngineService.ExpenseSliceInput>
            {
                new(Guid.NewGuid(), Guid.NewGuid(), "RENT", "Rent", ExpenseGroupTypes.Fixed, null, false, 2000m)
            },
            quickCashExpensesAmount: 0m,
            quickByBranch: new Dictionary<Guid, decimal>(),
            unlinkedExpiryLoss: 300m,
            unlinkedShrinkageLoss: 0m,
            unlinkedDamageLoss: 0m,
            totalTreasuryLiquidity: 0m,
            branchNames: new Dictionary<Guid, string>(),
            budgetStatuses: budgets);

        var insights = ProfitabilityEngineService.BuildDeterministicInsights(current, previous);

        Assert.Contains(insights, i => i.Code == "INSIGHT_BUDGET_EXCEEDED" && i.Severity == "CRITICAL");
        Assert.Contains(insights, i => i.Code == "INSIGHT_BURN_SPIKE");
        Assert.Contains(insights, i => i.Code == "INSIGHT_UNLINKED_LOSS");
    }

    [Fact]
    public void CacheKeys_StrictlyIsolateDifferentTenants()
    {
        var tenant1 = Guid.NewGuid();
        var tenant2 = Guid.NewGuid();
        var start = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
        var end = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

        var ver1 = ProfitabilityEngineService.GetVersionKey(tenant1);
        var ver2 = ProfitabilityEngineService.GetVersionKey(tenant2);
        var key1 = ProfitabilityEngineService.BuildSummaryCacheKey(tenant1, 1, "all", start, end);
        var key2 = ProfitabilityEngineService.BuildSummaryCacheKey(tenant2, 1, "all", start, end);

        Assert.NotEqual(ver1, ver2);
        Assert.NotEqual(key1, key2);
        Assert.Contains(tenant1.ToString("N"), key1);
        Assert.Contains(tenant2.ToString("N"), key2);
    }

    [Theory]
    [InlineData("Monthly", 1000, null, 1000)]
    [InlineData("Weekly", 300, null, 1200)]
    [InlineData("Yearly", 1200, null, 100)]
    [InlineData("CustomDays", 500, 15, 1000)]
    public void ComputeProjectedMonthlyAmount_UsesExactDecimalBurnMath(
        string frequency,
        decimal amount,
        int? intervalDays,
        decimal expectedMonthly)
    {
        var actual = RecurringExpenseService.ComputeProjectedMonthlyAmount(amount, frequency, intervalDays);
        Assert.Equal(expectedMonthly, actual);
    }

    [Fact]
    public void AdvanceCycle_MonthlyRespectsDayOfMonthAndShorterMonthEnds()
    {
        var rule = new RecurringExpense
        {
            Frequency = RecurringExpenseFrequency.Monthly,
            DayOfMonth = 31
        };

        var jan31 = new DateTimeOffset(2027, 1, 31, 0, 0, 0, TimeSpan.Zero);
        var feb = RecurringExpenseService.AdvanceCycle(rule, jan31);
        Assert.Equal(new DateTimeOffset(2027, 2, 28, 0, 0, 0, TimeSpan.Zero), feb);

        // Next month restores DayOfMonth = 31 instead of getting stuck at 28
        var mar = RecurringExpenseService.AdvanceCycle(rule, feb);
        Assert.Equal(new DateTimeOffset(2027, 3, 31, 0, 0, 0, TimeSpan.Zero), mar);

        var apr = RecurringExpenseService.AdvanceCycle(rule, mar);
        Assert.Equal(new DateTimeOffset(2027, 4, 30, 0, 0, 0, TimeSpan.Zero), apr);

        // Leap year February 2028
        var jan31Leap = new DateTimeOffset(2028, 1, 31, 0, 0, 0, TimeSpan.Zero);
        var febLeap = RecurringExpenseService.AdvanceCycle(rule, jan31Leap);
        Assert.Equal(new DateTimeOffset(2028, 2, 29, 0, 0, 0, TimeSpan.Zero), febLeap);
    }

    [Fact]
    public void AdvanceNextCycleAfterManualExecution_AlwaysRenewsStrictlyPastToday()
    {
        var ruleDueToday = new RecurringExpense
        {
            Frequency = RecurringExpenseFrequency.Monthly,
            DayOfMonth = 5,
            NextDueDate = new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero)
        };
        var renewedFromToday = RecurringExpenseService.AdvanceNextCycleAfterManualExecution(
            ruleDueToday,
            new DateTime(2026, 12, 5));
        Assert.Equal(new DateTimeOffset(2027, 1, 5, 0, 0, 0, TimeSpan.Zero), renewedFromToday);

        // Overdue by 1 month when paid manually on 05/12/2026: advances past 05/12/2026 to 05/01/2027
        var ruleOverdue = new RecurringExpense
        {
            Frequency = RecurringExpenseFrequency.Monthly,
            DayOfMonth = 5,
            NextDueDate = new DateTimeOffset(2026, 11, 5, 0, 0, 0, TimeSpan.Zero)
        };
        var renewedFromOverdue = RecurringExpenseService.AdvanceNextCycleAfterManualExecution(
            ruleOverdue,
            new DateTime(2026, 12, 5));
        Assert.Equal(new DateTimeOffset(2027, 1, 5, 0, 0, 0, TimeSpan.Zero), renewedFromOverdue);
    }

    [Fact]
    public void RecurringCacheKeys_IsolateTenantsAndControllerExposesConfirmAndExecute()
    {
        var t1 = Guid.NewGuid();
        var t2 = Guid.NewGuid();
        Assert.NotEqual(
            RecurringExpenseService.GetRecurringAllCacheKey(t1),
            RecurringExpenseService.GetRecurringAllCacheKey(t2));
        Assert.NotEqual(
            RecurringExpenseService.GetRecurringDueCacheKey(t1),
            RecurringExpenseService.GetRecurringDueCacheKey(t2));
        var boxId = Guid.NewGuid();
        Assert.NotEqual(
            RecurringExpenseService.GetTreasuryLockKey(t1, boxId),
            RecurringExpenseService.GetTreasuryLockKey(t2, boxId));

        var confirmMethod = typeof(RecurringExpensesController).GetMethod(nameof(RecurringExpensesController.Confirm));
        Assert.NotNull(confirmMethod);
        var routes = confirmMethod!.GetCustomAttributes<HttpPostAttribute>().Select(a => a.Template).ToArray();
        Assert.Contains("{id:guid}/confirm", routes);
        Assert.Contains("{id:guid}/execute", routes);
        Assert.Equal(
            Permissions.Treasury.ExpensesCreate,
            confirmMethod.GetCustomAttribute<HasPermissionAttribute>()!.Permission);
    }

    [Fact]
    public void GetBaghdadMonthBoundsUtc_AlwaysReturnsUtcAndRespectsBaghdadMonthBoundary()
    {
        var unspecifiedRef = new DateTime(2026, 12, 5, 10, 0, 0, DateTimeKind.Unspecified);
        var (startFromUnspecified, endFromUnspecified) = ProfitabilityEngineService.GetBaghdadMonthBoundsUtc(unspecifiedRef);
        Assert.Equal(DateTimeKind.Utc, startFromUnspecified.Kind);
        Assert.Equal(DateTimeKind.Utc, endFromUnspecified.Kind);
        Assert.Equal(new DateTime(2026, 11, 30, 21, 0, 0, DateTimeKind.Utc), startFromUnspecified);
        Assert.Equal(new DateTime(2026, 12, 31, 21, 0, 0, DateTimeKind.Utc), endFromUnspecified);

        // 2026-11-30 22:00:00Z is already 2026-12-01 01:00:00 in Baghdad (UTC+3)
        var utcRefAtBaghdadRollover = new DateTime(2026, 11, 30, 22, 0, 0, DateTimeKind.Utc);
        var (startAtRollover, endAtRollover) = ProfitabilityEngineService.GetBaghdadMonthBoundsUtc(utcRefAtBaghdadRollover);
        Assert.Equal(DateTimeKind.Utc, startAtRollover.Kind);
        Assert.Equal(DateTimeKind.Utc, endAtRollover.Kind);
        Assert.Equal(new DateTime(2026, 11, 30, 21, 0, 0, DateTimeKind.Utc), startAtRollover);
        Assert.Equal(new DateTime(2026, 12, 31, 21, 0, 0, DateTimeKind.Utc), endAtRollover);
    }
}
