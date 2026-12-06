using System.ComponentModel.DataAnnotations;

namespace ERP.Warehouse.Api.Models;

public record RepairTicketPartDto(
    Guid Id,
    Guid TicketId,
    Guid WarehouseId,
    string WarehouseName,
    Guid ProductId,
    string ProductName,
    string ProductSku,
    decimal Quantity,
    decimal UnitCost,
    decimal UnitPrice,
    decimal LineCostTotal,
    decimal LinePriceTotal,
    Guid? StockMovementId,
    string Status,
    Guid? ReversalOfPartId,
    string? ReversedBy,
    DateTime? ReversedAtUtc,
    string? ReversalReason,
    string? Notes,
    string CreatedBy,
    DateTime CreatedAtUtc
);

public record RepairTicketDto(
    Guid Id,
    Guid BranchId,
    string BranchName,
    string TicketNumber,
    Guid? CustomerId,
    string CustomerName,
    string? CustomerPhone,
    string DeviceName,
    string? DeviceModel,
    string? SerialNumber,
    string IssueDescription,
    string? DiagnosisNotes,
    string? TechnicianName,
    string Status,
    string Currency,
    decimal EstimatedCost,
    decimal LaborFee,
    decimal PartsTotalCharge,
    decimal PartsTotalCost,
    decimal DiscountAmount,
    decimal TotalAmount,
    string PaymentStatus,
    string? PaymentMethod,
    Guid? CashBoxId,
    string? CashBoxName,
    string? ShiftId,
    Guid? TreasuryTransactionId,
    DateTime ReceivedAtUtc,
    DateTime? ReadyAtUtc,
    DateTime? DeliveredAtUtc,
    DateTime? CancelledAtUtc,
    string? CancelReason,
    string? Notes,
    string CreatedBy,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    List<RepairTicketPartDto> Parts
);

public record RepairTicketListResponse(
    List<RepairTicketDto> Items,
    int TotalCount,
    int Page,
    int PageSize
);

public record RepairWorkshopSummaryDto(
    int OpenCount,
    int ReceivedCount,
    int InProgressCount,
    int AwaitingApprovalCount,
    int ReadyForPickupCount,
    int DeliveredCount,
    int CancelledCount,
    decimal TotalRevenue,
    decimal TotalPartsCost,
    decimal TotalLaborRevenue,
    decimal NetWorkshopMargin
);

public record CreateRepairTicketRequest(
    Guid? BranchId,
    Guid? CustomerId,
    [MaxLength(200)] string? CustomerName,
    [MaxLength(50)] string? CustomerPhone,
    [Required, MaxLength(200)] string DeviceName,
    [MaxLength(150)] string? DeviceModel,
    [MaxLength(150)] string? SerialNumber,
    [Required, MaxLength(1500)] string IssueDescription,
    [MaxLength(1500)] string? DiagnosisNotes = null,
    [MaxLength(150)] string? TechnicianName = null,
    [Range(0, double.MaxValue)] decimal EstimatedCost = 0m,
    [Range(0, double.MaxValue)] decimal LaborFee = 0m,
    [MaxLength(10)] string? Currency = null,
    [MaxLength(1000)] string? Notes = null
);

public record UpdateRepairTicketRequest(
    [MaxLength(1500)] string? DiagnosisNotes,
    [MaxLength(150)] string? TechnicianName,
    [Range(0, double.MaxValue)] decimal? EstimatedCost,
    [Range(0, double.MaxValue)] decimal? LaborFee,
    [Range(0, double.MaxValue)] decimal? DiscountAmount,
    [MaxLength(1000)] string? Notes
);

public record UpdateRepairStatusRequest(
    [Required, MaxLength(30)] string Status,
    [MaxLength(1500)] string? DiagnosisNotes = null,
    [MaxLength(150)] string? TechnicianName = null
);

public record AddRepairPartRequest(
    [Required] Guid WarehouseId,
    [Required] Guid ProductId,
    [Range(1, 1000000)] int Quantity,
    [MaxLength(500)] string? Notes = null
);

public record ReverseRepairPartRequest(
    [Required, MinLength(3), MaxLength(500)] string Reason
);

public record DeliverRepairTicketRequest(
    [Required, MaxLength(40)] string PaymentMethod = "CASH",
    Guid? CashBoxId = null,
    [MaxLength(100)] string? ShiftId = null,
    [Range(0, double.MaxValue)] decimal? LaborFee = null,
    [Range(0, double.MaxValue)] decimal? DiscountAmount = null,
    [MaxLength(1000)] string? Notes = null
);

public record CancelRepairTicketRequest(
    [Required, MinLength(3), MaxLength(500)] string Reason
);
