namespace ERP.Warehouse.Api.Models;

public record ProfitabilityGroupBreakdownDto(
    string GroupType,
    decimal Amount,
    decimal SharePercent,
    int EntryCount
);

public record ProfitabilityTopCategoryDto(
    Guid? CategoryId,
    string CategoryCode,
    string CategoryName,
    string GroupType,
    decimal Amount,
    decimal SharePercent
);

public record ProfitabilityBranchBreakdownDto(
    Guid? BranchId,
    string BranchName,
    decimal AllocatedAmount,
    decimal UnallocatedDirectAmount,
    decimal TotalAmount
);

public record ProfitabilityReportDto(
    DateTime PeriodStartUtc,
    DateTime PeriodEndUtc,
    int PeriodDays,
    Guid? BranchId,
    decimal GrossSales,
    decimal NetSalesExclTax,
    decimal CollectedSales,
    decimal CreditAndInstallmentSales,
    decimal TotalReturnsDeducted,
    decimal TotalCogs,
    decimal GrossProfit,
    decimal GrossMarginPercent,
    decimal FixedExpenses,
    decimal VariableExpenses,
    decimal MarketingExpenses,
    decimal HiddenLossExpenses,
    decimal QuickCashExpenses,
    decimal TotalOperatingExpenses,
    decimal UnlinkedExpiryWriteOffLoss,
    decimal UnlinkedShrinkageLoss,
    decimal UnlinkedDamagedWriteOffLoss,
    decimal TotalUnlinkedLosses,
    decimal TrueNetProfit,
    decimal NetProfitMarginPercent,
    decimal DailyBurnRate,
    decimal MonthlyBurnRate,
    decimal ContributionMarginRatioPercent,
    decimal? BreakEvenRevenueTarget,
    decimal BreakEvenProgressPercent,
    bool IsBreakEvenReached,
    decimal TotalTreasuryLiquidity,
    bool CacheHit,
    List<ProfitabilityGroupBreakdownDto> GroupBreakdown,
    List<ProfitabilityTopCategoryDto> TopExpenseCategories,
    List<ProfitabilityBranchBreakdownDto> BranchBreakdown,
    List<ExpenseBudgetStatusDto> BudgetStatuses,
    decimal RepairRevenue = 0m,
    decimal RepairPartsCost = 0m,
    decimal RepairLaborRevenue = 0m
);

public record ProfitabilitySimulationRequest(
    DateTime? FromDate = null,
    DateTime? ToDate = null,
    Guid? BranchId = null,
    decimal FixedOverheadDelta = 0m,
    decimal VariableRatioDeltaPercent = 0m,
    decimal MarginDeltaPercent = 0m,
    decimal SalesGrowthDeltaPercent = 0m
);

public record ProfitabilitySimulationResultDto(
    decimal BaselineNetSales,
    decimal BaselineGrossProfit,
    decimal BaselineFixedExpenses,
    decimal BaselineVariableAndMarketing,
    decimal BaselineTrueNetProfit,
    decimal? BaselineBreakEvenRevenue,
    decimal SimulatedNetSales,
    decimal SimulatedCogs,
    decimal SimulatedGrossProfit,
    decimal SimulatedGrossMarginPercent,
    decimal SimulatedFixedExpenses,
    decimal SimulatedVariableAndMarketing,
    decimal SimulatedTotalExpenses,
    decimal SimulatedTrueNetProfit,
    decimal SimulatedNetProfitDelta,
    decimal? SimulatedBreakEvenRevenue,
    decimal SimulatedDailyBurnRate,
    decimal SimulatedMonthlyBurnRate,
    bool IsProfitable
);

public record ProfitabilityInsightItemDto(
    string Code,
    string Severity, // INFO, WARNING, CRITICAL
    string CategoryCode,
    string? BranchName,
    Dictionary<string, object> Metrics
);

public record ProfitabilityInsightsResponseDto(
    DateTime PeriodStartUtc,
    DateTime PeriodEndUtc,
    decimal CurrentTrueNetProfit,
    decimal PreviousTrueNetProfit,
    decimal DailyBurnRate,
    decimal? BreakEvenRevenueTarget,
    List<ProfitabilityInsightItemDto> Insights,
    string? NarrativeSummary = null,
    bool UsedAiEnhancement = false
);
