using ERP.Warehouse.Api.Hubs;
using Microsoft.AspNetCore.SignalR;

namespace ERP.Warehouse.Api.Services;

public static class RealtimeEventTypes
{
    public const string InventoryUpdated = "INVENTORY_UPDATED";
    public const string InvoiceOrTreasuryUpdated = "INVOICE_OR_TREASURY_UPDATED";
    public const string LoyaltyUpdated = "LOYALTY_UPDATED";
    public const string EntitlementsUpdated = "ENTITLEMENTS_UPDATED";
    public const string PrepOrderCreated = "PREP_ORDER_CREATED";
    public const string PrepOrderUpdated = "PREP_ORDER_UPDATED";
    public const string PrepOrderCancelled = "PREP_ORDER_CANCELLED";
    public const string PrepOrderPrepared = "PREP_ORDER_PREPARED";
    public const string PrepOrderHandedOver = "PREP_ORDER_HANDED_OVER";
    public const string ReturnArrived = "RETURN_ARRIVED";
    public const string ExpiryAlertTriggered = "EXPIRY_ALERT_TRIGGERED";
}

public sealed record RealtimeEventPayload(
    string EventType,
    string? EntityId,
    DateTimeOffset Timestamp,
    Guid? WarehouseId = null,
    string? ReferenceNumber = null,
    int? ItemCount = null,
    string? Reason = null);

public interface IRealtimeEventPublisher
{
    Task PublishTenantEventAsync(
        Guid tenantId,
        string eventType,
        string? entityId = null,
        CancellationToken ct = default);

    Task PublishWarehouseAlertAsync(
        Guid tenantId,
        string eventType,
        Guid? warehouseId,
        string? entityId = null,
        string? referenceNumber = null,
        int? itemCount = null,
        string? reason = null,
        CancellationToken ct = default);

    Task PublishBranchInventoryUpdatedAsync(
        Guid tenantId,
        Guid fromBranchId,
        Guid toBranchId,
        string? entityId = null,
        CancellationToken ct = default);

    Task PublishLoyaltyStoreEventAsync(
        Guid tenantId,
        string? entityId = null,
        CancellationToken ct = default);

    Task PublishLoyaltyCustomerEventAsync(
        Guid tenantId,
        Guid customerId,
        string? entityId = null,
        CancellationToken ct = default);
}

public sealed class RealtimeEventPublisher : IRealtimeEventPublisher
{
    private readonly IHubContext<ZiloXHub> _ziloxHub;
    private readonly IHubContext<LoyaltyPublicHub> _loyaltyHub;
    private readonly ILogger<RealtimeEventPublisher> _logger;

    public RealtimeEventPublisher(
        IHubContext<ZiloXHub> ziloxHub,
        IHubContext<LoyaltyPublicHub> loyaltyHub,
        ILogger<RealtimeEventPublisher> logger)
    {
        _ziloxHub = ziloxHub;
        _loyaltyHub = loyaltyHub;
        _logger = logger;
    }

    public async Task PublishTenantEventAsync(
        Guid tenantId,
        string eventType,
        string? entityId = null,
        CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty || string.IsNullOrWhiteSpace(eventType))
        {
            return;
        }

        var payload = new RealtimeEventPayload(eventType, entityId, DateTimeOffset.UtcNow);
        try
        {
            await _ziloxHub.Clients
                .Group(ZiloXHub.TenantGroup(tenantId))
                .SendAsync(ZiloXHub.ClientEventMethod, payload, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "SignalR publish failed for tenant {TenantId} event {EventType}", tenantId, eventType);
        }
    }

    public async Task PublishWarehouseAlertAsync(
        Guid tenantId,
        string eventType,
        Guid? warehouseId,
        string? entityId = null,
        string? referenceNumber = null,
        int? itemCount = null,
        string? reason = null,
        CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty || string.IsNullOrWhiteSpace(eventType))
        {
            return;
        }

        var payload = new RealtimeEventPayload(
            eventType,
            entityId,
            DateTimeOffset.UtcNow,
            warehouseId,
            referenceNumber,
            itemCount,
            reason);
        try
        {
            await _ziloxHub.Clients
                .Group(ZiloXHub.TenantGroup(tenantId))
                .SendAsync(ZiloXHub.ClientEventMethod, payload, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "SignalR warehouse alert failed for tenant {TenantId} event {EventType}", tenantId, eventType);
        }
    }

    public async Task PublishBranchInventoryUpdatedAsync(
        Guid tenantId,
        Guid fromBranchId,
        Guid toBranchId,
        string? entityId = null,
        CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty) return;

        var groupNames = new[] { fromBranchId, toBranchId }
            .Where(id => id != Guid.Empty)
            .Distinct()
            .Select(id => ZiloXHub.BranchGroup(tenantId, id))
            .ToList();

        if (groupNames.Count == 0)
        {
            await PublishTenantEventAsync(tenantId, RealtimeEventTypes.InventoryUpdated, entityId, ct);
            return;
        }

        var payload = new RealtimeEventPayload(RealtimeEventTypes.InventoryUpdated, entityId, DateTimeOffset.UtcNow);
        try
        {
            await _ziloxHub.Clients
                .Groups(groupNames)
                .SendAsync(ZiloXHub.ClientEventMethod, payload, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "SignalR branch inventory publish failed for tenant {TenantId}", tenantId);
        }
    }

    public async Task PublishLoyaltyStoreEventAsync(
        Guid tenantId,
        string? entityId = null,
        CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty) return;

        var payload = new RealtimeEventPayload(RealtimeEventTypes.LoyaltyUpdated, entityId, DateTimeOffset.UtcNow);
        try
        {
            await _loyaltyHub.Clients
                .Group(LoyaltyPublicHub.StoreGroup(tenantId))
                .SendAsync(LoyaltyPublicHub.ClientEventMethod, payload, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "SignalR loyalty-store publish failed for tenant {TenantId}", tenantId);
        }
    }

    public async Task PublishLoyaltyCustomerEventAsync(
        Guid tenantId,
        Guid customerId,
        string? entityId = null,
        CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty || customerId == Guid.Empty) return;

        var payload = new RealtimeEventPayload(RealtimeEventTypes.LoyaltyUpdated, entityId, DateTimeOffset.UtcNow);
        try
        {
            await _loyaltyHub.Clients
                .Group(LoyaltyPublicHub.CustomerGroup(tenantId, customerId))
                .SendAsync(LoyaltyPublicHub.ClientEventMethod, payload, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "SignalR loyalty-customer publish failed for tenant {TenantId} customer {CustomerId}", tenantId, customerId);
        }
    }
}
