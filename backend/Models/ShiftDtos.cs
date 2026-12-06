namespace ERP.Warehouse.Api.Models;

/// <summary>
/// Opens a shift. The cashier is the authenticated user and the time is the server's;
/// neither is accepted from the client.
/// </summary>
public class OpenShiftApiRequest
{
    public string TerminalId { get; set; } = string.Empty;
    public decimal OpeningFloat { get; set; }
    public string? CurrencyCode { get; set; }
    public Guid? BranchId { get; set; }
}

/// <summary>
/// Closes the given active shift. Every total, the Z-report number, the closing time and the
/// closing user are computed by the server; the client sends only the cash it counted.
/// </summary>
public class CloseShiftApiRequest
{
    public string ShiftId { get; set; } = string.Empty;
    public decimal ActualCash { get; set; }
    public string? Notes { get; set; }
}

public sealed record ReconcileShiftRequest(
    decimal ActualCountedCash,
    string? Notes
);

public sealed record UpdateShiftConfigurationRequest(
    string ShiftMode,
    string AutoOpenTime,
    string AutoCloseTime,
    string AutoOpeningBalancePolicy,
    decimal FixedOpeningAmount,
    bool AllowManualOverride,
    Guid? BranchId = null,
    string? Timezone = null
);

public class ShiftConfigurationDto
{
    public Guid? Id { get; set; }
    public Guid? BranchId { get; set; }
    public string ShiftMode { get; set; } = ShiftAutomationModes.Manual;
    public string AutoOpenTime { get; set; } = "09:00";
    public string AutoCloseTime { get; set; } = "23:30";
    public string AutoOpeningBalancePolicy { get; set; } = ShiftOpeningBalancePolicies.CarryOverExpected;
    public decimal FixedOpeningAmount { get; set; } = 0m;
    public bool AllowManualOverride { get; set; } = true;
    public string Timezone { get; set; } = "Asia/Baghdad";
    public bool CrossesMidnight { get; set; }
    public bool IsWithinScheduledWindow { get; set; }
    public DateTimeOffset? CurrentWindowOpenAt { get; set; }
    public DateTimeOffset? CurrentWindowCloseAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
}

public class ActiveShiftStatusDto
{
    public ShiftConfigurationDto Configuration { get; set; } = new();
    public ShiftAuditRecordDto? ActiveShift { get; set; }
    public bool CanProcessPosCheckout { get; set; }
    public string? BlockReasonCode { get; set; }
}

public class ShiftInvoiceMovementDto
{
    public Guid Id { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public string PaymentMethod { get; set; } = "CASH";
    public string PaymentStatus { get; set; } = "PAID";
    public string DispenseMode { get; set; } = "IN_STORE";
    public decimal TotalAmount { get; set; }
    public string CashierName { get; set; } = string.Empty;
    public int ItemsCount { get; set; }
}

public class ShiftCashExpenseMovementDto
{
    public Guid Id { get; set; }
    public DateTime CreatedAt { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "IQD";
    public string? Notes { get; set; }
    public string? CreatedBy { get; set; }
}

public class ShiftRepairMovementDto
{
    public Guid Id { get; set; }
    public string TicketNumber { get; set; } = string.Empty;
    public DateTime? DeliveredAt { get; set; }
    public string PaymentMethod { get; set; } = "CASH";
    public decimal TotalAmount { get; set; }
}

public static class ShiftInstallmentReceiptKinds
{
    public const string DownPayment = "DOWN_PAYMENT";
    public const string Collection = "COLLECTION";
}

/// <summary>Cash received into the drawer for an installment sale: a down payment or a later collection.</summary>
public class ShiftInstallmentReceiptDto
{
    public string Kind { get; set; } = ShiftInstallmentReceiptKinds.Collection;
    public string ReferenceNumber { get; set; } = string.Empty;
    public string? PartyName { get; set; }
    public decimal Amount { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// The shift's drawer figures, computed from its documents by the same code that closes the shift:
/// ExpectedCash = OpeningFloat + CashSales + InstallmentDownPayments + InstallmentCollections - PettyExpenses.
/// </summary>
public class ShiftBreakdownSummaryDto
{
    public string ShiftId { get; set; } = string.Empty;
    public Guid ShiftEntityId { get; set; }
    public string Status { get; set; } = CashierShiftStatuses.Active;
    public decimal OpeningFloat { get; set; }
    public decimal CashSales { get; set; }
    public decimal CardSales { get; set; }
    public decimal ZainCashSales { get; set; }
    public decimal QiCardSales { get; set; }
    public decimal InstallmentDownPayments { get; set; }
    public decimal InstallmentCollections { get; set; }
    public decimal PettyExpenses { get; set; }
    public decimal ExpectedCash { get; set; }
    public int InvoicesCount { get; set; }
    public int ExpensesCount { get; set; }
    public List<ShiftInvoiceMovementDto> Invoices { get; set; } = new();
    public List<ShiftRepairMovementDto> Repairs { get; set; } = new();
    public List<ShiftInstallmentReceiptDto> InstallmentReceipts { get; set; } = new();
    public List<ShiftCashExpenseMovementDto> Expenses { get; set; } = new();
}

public class ShiftAuditRecordDto
{
    public string Id { get; set; } = string.Empty;
    public Guid? ShiftEntityId { get; set; }
    public string ZReportNumber { get; set; } = string.Empty;
    public string CashierName { get; set; } = string.Empty;
    public string TerminalId { get; set; } = string.Empty;
    public DateTime OpenedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public string StartTime { get; set; } = string.Empty;
    public string EndTime { get; set; } = string.Empty;
    public string Duration { get; set; } = string.Empty;
    public decimal OpeningFloat { get; set; }
    public decimal CashSales { get; set; }
    public decimal CardSales { get; set; }
    public decimal ZainCashSales { get; set; }
    public decimal QiCardSales { get; set; }
    public decimal PettyExpenses { get; set; }
    public decimal ExpectedCash { get; set; }
    public decimal ActualCash { get; set; }
    public decimal? ActualCountedCash { get; set; }
    public decimal Difference { get; set; }
    public decimal? Variance { get; set; }
    public string Status { get; set; } = CashierShiftStatuses.Closed;
    public string OpenTrigger { get; set; } = ShiftTriggerTypes.Manual;
    public string? CloseTrigger { get; set; }
    public DateTimeOffset? ScheduledOpenAt { get; set; }
    public DateTimeOffset? ScheduledCloseAt { get; set; }
    public string? ReconciledBy { get; set; }
    public DateTimeOffset? ReconciledAt { get; set; }
    public string? ReconciliationNotes { get; set; }
}
