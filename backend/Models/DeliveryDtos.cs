using System.Text.Json.Serialization;

namespace ERP.Warehouse.Api.Models;

public sealed class CreateDeliveryShipmentItemDto
{
    public Guid? ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? Sku { get; set; }
    public int Quantity { get; set; } = 1;
    public decimal UnitPrice { get; set; }
}

public sealed class CreateDeliveryInfoForInvoiceDto
{
    public string DeliveryMode { get; set; } = DeliveryModes.InternalDriver; // INTERNAL_DRIVER | EXTERNAL_PROVIDER
    public Guid? DriverUserId { get; set; }
    public Guid? ProviderId { get; set; }
    public Guid? ReturnWarehouseId { get; set; }
    public string? CustomerName { get; set; }
    public string PrimaryPhone { get; set; } = string.Empty;
    public string? SecondaryPhone { get; set; }
    public string Governorate { get; set; } = string.Empty;
    public string? District { get; set; }
    public string Address { get; set; } = string.Empty;
    public string? NearestLandmark { get; set; }
    public string? DeliveryNotes { get; set; }
    public decimal DeliveryFee { get; set; } = 0m;
    public string FeeBearer { get; set; } = DeliveryFeeBearers.Customer; // CUSTOMER | FREE | MERCHANT
    public decimal? CodAmountOverride { get; set; }
}

public sealed class CreateDeliveryShipmentRequestDto
{
    public Guid? SalesInvoiceId { get; set; }
    public Guid? WarehouseId { get; set; }
    public Guid? ReturnWarehouseId { get; set; }
    public string SourceChannel { get; set; } = DeliveryChannels.Invoice; // POS | INVOICE | ONLINE_STORE
    public string? SourceOrderReference { get; set; }
    public string DeliveryMode { get; set; } = DeliveryModes.InternalDriver;
    public Guid? DriverUserId { get; set; }
    public Guid? ProviderId { get; set; }
    public Guid? CustomerId { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public string PrimaryPhone { get; set; } = string.Empty;
    public string? SecondaryPhone { get; set; }
    public string Governorate { get; set; } = string.Empty;
    public string? District { get; set; }
    public string Address { get; set; } = string.Empty;
    public string? NearestLandmark { get; set; }
    public string? DeliveryNotes { get; set; }
    public string? Currency { get; set; }
    public decimal DeliveryFee { get; set; } = 0m;
    public string FeeBearer { get; set; } = DeliveryFeeBearers.Customer;
    public decimal CodAmount { get; set; } = 0m;
    public List<CreateDeliveryShipmentItemDto> Items { get; set; } = new();
}

public sealed class AssignDeliveryRequestDto
{
    public string DeliveryMode { get; set; } = DeliveryModes.InternalDriver;
    public Guid? DriverUserId { get; set; }
    public Guid? ProviderId { get; set; }
    public bool AutoDispatch { get; set; } = true;
    public string? Notes { get; set; }
}

public sealed class UpdateDeliveryStatusRequestDto
{
    public string Status { get; set; } = string.Empty;
    public string? Reason { get; set; }
    public string? Notes { get; set; }
    public decimal? CollectedAmount { get; set; }
    public Guid? ReturnWarehouseId { get; set; }
}

public sealed class SettleDriverCodRequestDto
{
    public Guid? DriverUserId { get; set; }
    public Guid? ProviderId { get; set; }
    public Guid CashBoxId { get; set; }
    public decimal DeliveryFeeDeducted { get; set; } = 0m;
    public string? Notes { get; set; }
    public List<Guid> ShipmentIds { get; set; } = new();
}

public sealed class UpsertDeliveryProviderRequestDto
{
    public Guid? Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string ProviderType { get; set; } = "EXTERNAL";
    public string? ApiBaseUrl { get; set; }
    public string? ApiKey { get; set; }
    public string? MerchantId { get; set; }
    public string? WebhookSecret { get; set; }
    public Dictionary<string, string>? RegionMapping { get; set; }
    public decimal DefaultFee { get; set; } = 0m;
    public bool IsSandbox { get; set; } = true;
    public bool IsActive { get; set; } = true;
}

public sealed class DeliveryWebhookPayloadDto
{
    public string? EventId { get; set; }
    public string? TrackingNumber { get; set; }
    public string? ExternalOrderId { get; set; }
    public string? ShipmentNumber { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? Reason { get; set; }
    public string? Notes { get; set; }
    public decimal? CollectedAmount { get; set; }
}

public sealed class DeliveryShipmentItemDto
{
    public Guid Id { get; set; }
    public Guid? ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? Sku { get; set; }
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal LineTotal { get; set; }
}

public sealed class DeliveryStatusLogDto
{
    public Guid Id { get; set; }
    public string? PreviousStatus { get; set; }
    public string NewStatus { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public string ActorName { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class DeliveryShipmentDto
{
    public Guid Id { get; set; }
    public string ShipmentNumber { get; set; } = string.Empty;
    public Guid? BranchId { get; set; }
    public Guid WarehouseId { get; set; }
    public string? WarehouseName { get; set; }
    public Guid? ReturnWarehouseId { get; set; }
    public Guid? SalesInvoiceId { get; set; }
    public string? InvoiceNumber { get; set; }
    public string SourceChannel { get; set; } = string.Empty;
    public string? SourceOrderReference { get; set; }
    public string DeliveryMode { get; set; } = string.Empty;
    public Guid? DriverUserId { get; set; }
    public string? DriverName { get; set; }
    public Guid? ProviderId { get; set; }
    public string? ProviderCode { get; set; }
    public string? ProviderName { get; set; }
    public string? ExternalTrackingNumber { get; set; }
    public string? ExternalOrderId { get; set; }
    public Guid? CustomerId { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public string PrimaryPhone { get; set; } = string.Empty;
    public string? SecondaryPhone { get; set; }
    public string Governorate { get; set; } = string.Empty;
    public string? District { get; set; }
    public string Address { get; set; } = string.Empty;
    public string? NearestLandmark { get; set; }
    public string? DeliveryNotes { get; set; }
    public string Currency { get; set; } = "IQD";
    public decimal ItemsSubtotal { get; set; }
    public decimal DeliveryFee { get; set; }
    public string FeeBearer { get; set; } = string.Empty;
    public decimal CodAmount { get; set; }
    public decimal CodCollectedAmount { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? PostponedReason { get; set; }
    public string? ReturnReason { get; set; }
    public bool StockReturned { get; set; }
    public Guid? ReturnStockMovementId { get; set; }
    public DateTime? StockReturnedAtUtc { get; set; }
    public bool CodSettled { get; set; }
    public Guid? CodSettlementId { get; set; }
    public DateTime? CodSettledAtUtc { get; set; }
    public DateTime? DispatchedAtUtc { get; set; }
    public DateTime? DeliveredAtUtc { get; set; }
    public DateTime? ReturnedAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public List<DeliveryShipmentItemDto> Items { get; set; } = new();
    public List<DeliveryStatusLogDto> StatusLogs { get; set; } = new();
}

public sealed class DriverSummaryDto
{
    public Guid UserId { get; set; }
    public string Username { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public int ActiveShipmentsCount { get; set; }
    public int UnsettledCount { get; set; }
    public decimal UnsettledCodAmount { get; set; }
}

public sealed class DeliveryProviderDto
{
    public Guid Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string ProviderType { get; set; } = string.Empty;
    public string? ApiBaseUrl { get; set; }
    public string? MerchantId { get; set; }
    public bool HasApiKey { get; set; }
    public bool HasWebhookSecret { get; set; }
    public Dictionary<string, string> RegionMapping { get; set; } = new();
    public decimal DefaultFee { get; set; }
    public bool IsSandbox { get; set; }
    public bool IsActive { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}

public sealed class DriverCodSettlementDto
{
    public Guid Id { get; set; }
    public string SettlementNumber { get; set; } = string.Empty;
    public Guid? DriverUserId { get; set; }
    public string? DriverName { get; set; }
    public Guid? ProviderId { get; set; }
    public string? ProviderName { get; set; }
    public Guid CashBoxId { get; set; }
    public string? CashBoxName { get; set; }
    public string Currency { get; set; } = "IQD";
    public int ShipmentsCount { get; set; }
    public decimal GrossCodAmount { get; set; }
    public decimal DeliveryFeeDeducted { get; set; }
    public decimal NetSettledAmount { get; set; }
    public string SettledByName { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public DateTime SettledAtUtc { get; set; }
}

public sealed class DeliveryOverviewResponseDto
{
    public bool IsDriverView { get; set; }
    public int PendingCount { get; set; }
    public int DispatchedCount { get; set; }
    public int DeliveredCollectedCount { get; set; }
    public int PostponedCount { get; set; }
    public int ReturnedCount { get; set; }
    public decimal PendingCodTotal { get; set; }
    public decimal UnsettledDriverCodTotal { get; set; }
    public List<DeliveryShipmentDto> Shipments { get; set; } = new();
}
