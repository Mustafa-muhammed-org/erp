namespace ERP.Warehouse.Api.Models;

public class UpsertPartnerRequestDto
{
    public string Name { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public decimal CapitalAmount { get; set; } = 0m;
    public decimal ProfitSharePercent { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
}

public class RecordPartnerTransactionRequestDto
{
    public string TransactionType { get; set; } = PartnerTransactionTypes.Withdrawal;
    public decimal Amount { get; set; }
    public string? Notes { get; set; }
    public string? ShiftId { get; set; }
    public bool DeductFromTreasury { get; set; } = true;
    /// <summary>The cash box the money leaves or enters. Required when DeductFromTreasury is true.</summary>
    public Guid? CashBoxId { get; set; }
}

public class PartnerItemSummaryDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public decimal CapitalAmount { get; set; }
    public decimal ProfitSharePercent { get; set; }
    public bool IsActive { get; set; }
    public string? Notes { get; set; }
    public decimal EarnedProfit { get; set; }
    public decimal TotalWithdrawals { get; set; }
    public decimal NetPayableBalance { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public class PartnersSummaryResponseDto
{
    public string Period { get; set; } = "month";
    public DateTime? PeriodStart { get; set; }
    public DateTime PeriodEnd { get; set; }
    public decimal TotalRevenue { get; set; }
    public decimal TotalCogs { get; set; }
    public decimal TotalExpenses { get; set; }
    public decimal TotalNetProfit { get; set; }
    public decimal AllocatedSharePercent { get; set; }
    public decimal UnallocatedSharePercent { get; set; }
    public List<PartnerItemSummaryDto> Partners { get; set; } = new();
}

public class PartnerTransactionDto
{
    public Guid Id { get; set; }
    public Guid PartnerId { get; set; }
    public string PartnerName { get; set; } = string.Empty;
    public string TransactionType { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string? Notes { get; set; }
    public Guid? ShiftId { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public class PaginatedPartnerTransactionsDto
{
    public List<PartnerTransactionDto> Items { get; set; } = new();
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
}

public class DashboardSummaryDto
{
    public string Period { get; set; } = "today";
    public bool CanViewProfits { get; set; }
    public decimal TotalRevenue { get; set; }
    public decimal TotalExpenses { get; set; }
    public decimal NetProfit { get; set; }
    public int InvoicesCount { get; set; }
    public decimal TreasuryCashBalance { get; set; }
    public decimal TreasuryBankBalance { get; set; }
    public decimal TreasuryTotalBalance { get; set; }
    public decimal InventoryValuation { get; set; }
    public int LowStockCount { get; set; }
    public decimal ReceivablesTotalBalance { get; set; }
    public int ReceivablesCustomersCount { get; set; }
    public int OverdueInstallmentsCount { get; set; }
    public decimal OverdueInstallmentsAmount { get; set; }
    public decimal TotalInstallmentsRemaining { get; set; }
    public PartnersSummaryResponseDto? PartnersSummary { get; set; }
    public int DueRecurringExpensesCount { get; set; }
    public List<RecurringExpenseDto> DueRecurringExpenses { get; set; } = new();
}

public class BranchComparisonRowDto
{
    public Guid BranchId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? City { get; set; }
    public bool IsMainBranch { get; set; }
    public int InvoicesCount { get; set; }
    public decimal TotalRevenue { get; set; }
    public decimal NetProfit { get; set; }
    public decimal TreasuryCashBalance { get; set; }
    public decimal TreasuryBankBalance { get; set; }
    public decimal TreasuryTotalBalance { get; set; }
    public int OpenShiftsCount { get; set; }
    public int WarehousesCount { get; set; }
}

public class BranchesComparisonResponseDto
{
    public string Period { get; set; } = "month";
    public bool CanViewProfits { get; set; }
    public decimal ConsolidatedRevenue { get; set; }
    public decimal ConsolidatedNetProfit { get; set; }
    public int ConsolidatedInvoicesCount { get; set; }
    public decimal ConsolidatedTreasuryBalance { get; set; }
    public List<BranchComparisonRowDto> Branches { get; set; } = new();
}
