using System.ComponentModel.DataAnnotations;

namespace ERP.Warehouse.Api.Models;

public record ExpenseCategoryDto(
    Guid Id,
    string Code,
    string Name,
    decimal MonthlyBudgetCap,
    string? Description,
    bool IsActive,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    string GroupType = "Variable",
    bool IsDefault = false
);

public record CreateExpenseCategoryRequest(
    [MaxLength(150)] string Name,
    decimal? MonthlyBudgetCap = null,
    string? Description = null,
    string? GroupType = null,
    [MaxLength(50)] string? Code = null
);

public record UpdateExpenseCategoryRequest(
    [MaxLength(150)] string Name,
    decimal? MonthlyBudgetCap = null,
    string? Description = null,
    bool IsActive = true,
    string? GroupType = null
);

public record ExpenseAllocationInputDto(
    Guid BranchId,
    decimal? AllocatedAmount = null,
    decimal? AllocationPercentage = null
);

public record ExpenseAllocationDto(
    Guid Id,
    Guid BranchId,
    string BranchName,
    decimal AllocatedAmount,
    decimal AllocationPercentage
);

public record ExpenseBudgetStatusDto(
    Guid CategoryId,
    string CategoryCode,
    string CategoryName,
    string GroupType,
    Guid? BranchId,
    string? BranchName,
    decimal LimitAmount,
    decimal WarningThresholdPercent,
    decimal SpentThisMonth,
    decimal UtilizationPercent,
    bool IsWarning,
    bool IsExceeded
);

public record UpsertExpenseBudgetRequest(
    Guid CategoryId,
    Guid? BranchId = null,
    [MaxLength(20)] string PeriodType = "Monthly",
    decimal LimitAmount = 0m,
    decimal WarningThresholdPercent = 80m
);

public record ExpenseVoucherDto(
    Guid Id,
    string VoucherNumber,
    DateTime VoucherDate,
    Guid? ExpenseCategoryId,
    string CategoryName,
    Guid? CashBoxId,
    string? CashBoxName,
    decimal Amount,
    string Currency,
    decimal ExchangeRate,
    decimal BaseCurrencyAmount,
    string PaymentMethod,
    string? BeneficiaryName,
    string Status,
    string? ApprovedBy,
    DateTime? ApprovedAt,
    string? Notes,
    string? ReceiptReference,
    string? CreatedBy,
    DateTime CreatedAt,
    DateTime? VoidedAt = null,
    string? VoidedByUserId = null,
    string? VoidReason = null,
    string GroupType = "Variable",
    string CategoryCode = "",
    Guid? BranchId = null,
    string PaymentSource = "CashDrawer",
    string? ShiftId = null,
    Guid? ReversalOfExpenseId = null,
    string? LinkedReferenceType = null,
    Guid? LinkedReferenceId = null,
    List<ExpenseAllocationDto>? Allocations = null,
    ExpenseBudgetStatusDto? BudgetAlert = null
);

public record CreateExpenseVoucherRequest(
    Guid? ExpenseCategoryId,
    Guid? CashBoxId,
    [Range(0.0001, double.MaxValue)] decimal Amount,
    string Currency = "IQD",
    decimal ExchangeRate = 1.0000m,
    string PaymentMethod = "CASH",
    string? BeneficiaryName = null,
    string? Notes = null,
    string? ReceiptReference = null,
    bool AutoApprove = false,
    Guid? BranchId = null,
    DateTime? ExpenseDate = null,
    string? PaymentSource = null,
    string? ShiftId = null,
    string? LinkedReferenceType = null,
    Guid? LinkedReferenceId = null,
    List<ExpenseAllocationInputDto>? Allocations = null
);

public record UpdateExpenseVoucherRequest(
    Guid? ExpenseCategoryId,
    Guid? CashBoxId,
    [Range(0.0001, double.MaxValue)] decimal Amount,
    string Currency,
    decimal ExchangeRate,
    string PaymentMethod,
    string? BeneficiaryName,
    string? Notes,
    string? ReceiptReference,
    Guid? BranchId = null,
    DateTime? ExpenseDate = null,
    string? PaymentSource = null,
    string? ShiftId = null,
    List<ExpenseAllocationInputDto>? Allocations = null
);

public record ApproveExpenseVoucherRequest(
    Guid? CashBoxId,
    string? Notes,
    string? PaymentSource = null,
    string? ShiftId = null
);

public record VoidExpenseVoucherRequest(
    string? Reason
);

public record ExpensesSummaryDto(
    decimal TotalOperationalExpenses,
    decimal ApprovedExpensesMonth,
    decimal PendingExpensesCount,
    List<CategoryExpenseSummaryDto> ByCategory,
    List<ExpenseGroupSummaryDto>? ByGroup = null,
    List<ExpenseBudgetStatusDto>? BudgetAlerts = null
);

public record CategoryExpenseSummaryDto(
    string CategoryCode,
    string CategoryName,
    decimal TotalAmount,
    int VouchersCount,
    string GroupType = "Variable"
);

public record ExpenseGroupSummaryDto(
    string GroupType,
    decimal TotalAmount,
    int VouchersCount
);
