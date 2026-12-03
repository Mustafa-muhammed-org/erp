using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ERP.Warehouse.Api.Models;

namespace ERP.Warehouse.Api.Services.Delivery;

public sealed record ExternalDispatchResult(
    bool Success,
    string TrackingNumber,
    string ExternalOrderId,
    string? MappedRegionCode,
    string? ErrorMessage = null,
    string? RawResponseJson = null);

public sealed record ExternalStatusPollResult(
    bool Success,
    string UnifiedStatus,
    string? ProviderEventId,
    string? Notes,
    string? ErrorMessage = null,
    string? RawResponseJson = null);

public interface IDeliveryProviderAdapter
{
    string ProviderCode { get; }

    Task<ExternalDispatchResult> DispatchOrderAsync(
        DeliveryProvider provider,
        DeliveryShipment shipment,
        CancellationToken ct = default);

    Task<ExternalStatusPollResult> QueryShipmentStatusAsync(
        DeliveryProvider provider,
        DeliveryShipment shipment,
        CancellationToken ct = default);

    string NormalizeExternalStatus(string rawStatus);
}

public sealed class AlWaseetDeliveryProvider : IDeliveryProviderAdapter
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<AlWaseetDeliveryProvider> _logger;

    public string ProviderCode => "AL_WASEET";

    public AlWaseetDeliveryProvider(HttpClient httpClient, ILogger<AlWaseetDeliveryProvider> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<ExternalDispatchResult> DispatchOrderAsync(
        DeliveryProvider provider,
        DeliveryShipment shipment,
        CancellationToken ct = default)
    {
        var regionCode = DeliveryProviderHelpers.ResolveRegionCode(provider.RegionMappingJson, shipment.Governorate, shipment.District);

        if (provider.IsSandbox || string.IsNullOrWhiteSpace(provider.ApiBaseUrl))
        {
            var tracking = $"ALW-{DateTime.UtcNow:yyyyMMdd}-{shipment.ShipmentNumber.Replace("DLV-", "")}";
            var extOrderId = $"EXT-ALW-{shipment.Id.ToString("N")[..10].ToUpperInvariant()}";
            var payload = JsonSerializer.Serialize(new
            {
                sandbox = true,
                provider = ProviderCode,
                trackingNumber = tracking,
                externalOrderId = extOrderId,
                mappedRegion = regionCode,
                codAmount = shipment.CodAmount,
                governorate = shipment.Governorate,
                district = shipment.District
            });
            return new ExternalDispatchResult(true, tracking, extOrderId, regionCode, null, payload);
        }

        try
        {
            var endpoint = provider.ApiBaseUrl.TrimEnd('/') + "/v1/merchant/create-order";
            using var req = new HttpRequestMessage(HttpMethod.Post, endpoint);
            if (!string.IsNullOrWhiteSpace(provider.ApiKeyEncrypted))
            {
                req.Headers.TryAddWithoutValidation("Authorization", $"Bearer {provider.ApiKeyEncrypted}");
            }
            req.Content = JsonContent.Create(new
            {
                merchant_id = provider.MerchantId,
                client_name = shipment.CustomerName,
                client_mobile = shipment.PrimaryPhone,
                client_mobile2 = shipment.SecondaryPhone,
                city_id = regionCode ?? shipment.Governorate,
                region_name = shipment.District ?? shipment.Governorate,
                location = shipment.Address,
                type_name = shipment.SourceOrderReference ?? shipment.ShipmentNumber,
                items_number = Math.Max(1, shipment.Items.Sum(i => i.Quantity)),
                price = shipment.CodAmount,
                merchant_notes = shipment.DeliveryNotes
            });

            using var resp = await _httpClient.SendAsync(req, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                _logger.LogWarning("AlWaseet API dispatch returned {Status}: {Body}", resp.StatusCode, body);
                return new ExternalDispatchResult(false, string.Empty, string.Empty, regionCode, $"HTTP {(int)resp.StatusCode}", body);
            }

            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
            var root = doc.RootElement;
            var tracking = DeliveryProviderHelpers.ReadJsonString(root, "qr_id", "tracking_number", "trackingNumber", "id")
                           ?? $"ALW-{shipment.ShipmentNumber}";
            var orderId = DeliveryProviderHelpers.ReadJsonString(root, "order_id", "id", "qr_id") ?? tracking;
            return new ExternalDispatchResult(true, tracking, orderId, regionCode, null, body);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "AlWaseet HTTP dispatch failed for shipment {ShipmentNumber}", shipment.ShipmentNumber);
            return new ExternalDispatchResult(false, string.Empty, string.Empty, regionCode, ex.Message);
        }
    }

    public async Task<ExternalStatusPollResult> QueryShipmentStatusAsync(
        DeliveryProvider provider,
        DeliveryShipment shipment,
        CancellationToken ct = default)
    {
        if (provider.IsSandbox || string.IsNullOrWhiteSpace(provider.ApiBaseUrl) || string.IsNullOrWhiteSpace(shipment.ExternalTrackingNumber))
        {
            return new ExternalStatusPollResult(true, shipment.Status, null, "Sandbox status sync", null, null);
        }

        try
        {
            var endpoint = provider.ApiBaseUrl.TrimEnd('/') + $"/v1/merchant/order-status?tracking={Uri.EscapeDataString(shipment.ExternalTrackingNumber)}";
            using var req = new HttpRequestMessage(HttpMethod.Get, endpoint);
            if (!string.IsNullOrWhiteSpace(provider.ApiKeyEncrypted))
            {
                req.Headers.TryAddWithoutValidation("Authorization", $"Bearer {provider.ApiKeyEncrypted}");
            }

            using var resp = await _httpClient.SendAsync(req, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                return new ExternalStatusPollResult(false, shipment.Status, null, null, $"HTTP {(int)resp.StatusCode}", body);
            }

            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
            var rawStatus = DeliveryProviderHelpers.ReadJsonString(doc.RootElement, "status", "state", "status_name") ?? shipment.Status;
            var eventId = DeliveryProviderHelpers.ReadJsonString(doc.RootElement, "event_id", "updated_at");
            return new ExternalStatusPollResult(true, NormalizeExternalStatus(rawStatus), eventId, rawStatus, null, body);
        }
        catch (Exception ex)
        {
            return new ExternalStatusPollResult(false, shipment.Status, null, null, ex.Message);
        }
    }

    public string NormalizeExternalStatus(string rawStatus) => DeliveryProviderHelpers.NormalizeUnifiedStatus(rawStatus);
}

public sealed class PrimeDeliveryProvider : IDeliveryProviderAdapter
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<PrimeDeliveryProvider> _logger;

    public string ProviderCode => "PRIME";

    public PrimeDeliveryProvider(HttpClient httpClient, ILogger<PrimeDeliveryProvider> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<ExternalDispatchResult> DispatchOrderAsync(
        DeliveryProvider provider,
        DeliveryShipment shipment,
        CancellationToken ct = default)
    {
        var regionCode = DeliveryProviderHelpers.ResolveRegionCode(provider.RegionMappingJson, shipment.Governorate, shipment.District);

        if (provider.IsSandbox || string.IsNullOrWhiteSpace(provider.ApiBaseUrl))
        {
            var tracking = $"PRM-{DateTime.UtcNow:yyyyMMdd}-{shipment.ShipmentNumber.Replace("DLV-", "")}";
            var extOrderId = $"EXT-PRM-{shipment.Id.ToString("N")[..10].ToUpperInvariant()}";
            var payload = JsonSerializer.Serialize(new
            {
                sandbox = true,
                provider = ProviderCode,
                waybill = tracking,
                orderRef = extOrderId,
                mappedRegion = regionCode,
                codAmount = shipment.CodAmount
            });
            return new ExternalDispatchResult(true, tracking, extOrderId, regionCode, null, payload);
        }

        try
        {
            var endpoint = provider.ApiBaseUrl.TrimEnd('/') + "/api/orders";
            using var req = new HttpRequestMessage(HttpMethod.Post, endpoint);
            if (!string.IsNullOrWhiteSpace(provider.ApiKeyEncrypted))
            {
                req.Headers.TryAddWithoutValidation("X-API-Key", provider.ApiKeyEncrypted);
            }
            req.Content = JsonContent.Create(new
            {
                merchantCode = provider.MerchantId,
                recipientName = shipment.CustomerName,
                phone = shipment.PrimaryPhone,
                secondaryPhone = shipment.SecondaryPhone,
                governorate = regionCode ?? shipment.Governorate,
                area = shipment.District,
                addressDetails = shipment.Address,
                landmark = shipment.NearestLandmark,
                referenceNo = shipment.ShipmentNumber,
                cod = shipment.CodAmount,
                notes = shipment.DeliveryNotes
            });

            using var resp = await _httpClient.SendAsync(req, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                _logger.LogWarning("Prime API dispatch returned {Status}: {Body}", resp.StatusCode, body);
                return new ExternalDispatchResult(false, string.Empty, string.Empty, regionCode, $"HTTP {(int)resp.StatusCode}", body);
            }

            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
            var root = doc.RootElement;
            var tracking = DeliveryProviderHelpers.ReadJsonString(root, "waybill", "tracking_number", "trackingNumber", "code")
                           ?? $"PRM-{shipment.ShipmentNumber}";
            var orderId = DeliveryProviderHelpers.ReadJsonString(root, "orderId", "id", "waybill") ?? tracking;
            return new ExternalDispatchResult(true, tracking, orderId, regionCode, null, body);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Prime HTTP dispatch failed for shipment {ShipmentNumber}", shipment.ShipmentNumber);
            return new ExternalDispatchResult(false, string.Empty, string.Empty, regionCode, ex.Message);
        }
    }

    public async Task<ExternalStatusPollResult> QueryShipmentStatusAsync(
        DeliveryProvider provider,
        DeliveryShipment shipment,
        CancellationToken ct = default)
    {
        if (provider.IsSandbox || string.IsNullOrWhiteSpace(provider.ApiBaseUrl) || string.IsNullOrWhiteSpace(shipment.ExternalTrackingNumber))
        {
            return new ExternalStatusPollResult(true, shipment.Status, null, "Sandbox status sync", null, null);
        }

        try
        {
            var endpoint = provider.ApiBaseUrl.TrimEnd('/') + $"/api/orders/{Uri.EscapeDataString(shipment.ExternalTrackingNumber)}";
            using var req = new HttpRequestMessage(HttpMethod.Get, endpoint);
            if (!string.IsNullOrWhiteSpace(provider.ApiKeyEncrypted))
            {
                req.Headers.TryAddWithoutValidation("X-API-Key", provider.ApiKeyEncrypted);
            }

            using var resp = await _httpClient.SendAsync(req, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                return new ExternalStatusPollResult(false, shipment.Status, null, null, $"HTTP {(int)resp.StatusCode}", body);
            }

            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
            var rawStatus = DeliveryProviderHelpers.ReadJsonString(doc.RootElement, "status", "deliveryStatus") ?? shipment.Status;
            var eventId = DeliveryProviderHelpers.ReadJsonString(doc.RootElement, "eventId", "updatedAt");
            return new ExternalStatusPollResult(true, NormalizeExternalStatus(rawStatus), eventId, rawStatus, null, body);
        }
        catch (Exception ex)
        {
            return new ExternalStatusPollResult(false, shipment.Status, null, null, ex.Message);
        }
    }

    public string NormalizeExternalStatus(string rawStatus) => DeliveryProviderHelpers.NormalizeUnifiedStatus(rawStatus);
}

public static class DeliveryProviderHelpers
{
    public static string HashSecret(string secret)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(secret));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    public static bool VerifySecretConstantTime(string providedSecret, string storedSha256Hex)
    {
        if (string.IsNullOrWhiteSpace(providedSecret) || string.IsNullOrWhiteSpace(storedSha256Hex))
        {
            return false;
        }
        var computed = HashSecret(providedSecret.Trim());
        var a = Encoding.UTF8.GetBytes(computed);
        var b = Encoding.UTF8.GetBytes(storedSha256Hex.Trim().ToLowerInvariant());
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    public static string? ResolveRegionCode(string regionMappingJson, string governorate, string? district)
    {
        if (string.IsNullOrWhiteSpace(regionMappingJson)) return governorate;
        try
        {
            var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(regionMappingJson);
            if (dict == null || dict.Count == 0) return governorate;

            if (!string.IsNullOrWhiteSpace(district) && dict.TryGetValue(district.Trim(), out var dCode))
            {
                return dCode;
            }
            if (!string.IsNullOrWhiteSpace(governorate) && dict.TryGetValue(governorate.Trim(), out var gCode))
            {
                return gCode;
            }
            return governorate;
        }
        catch
        {
            return governorate;
        }
    }

    public static string? ReadJsonString(JsonElement element, params string[] candidateNames)
    {
        if (element.ValueKind != JsonValueKind.Object) return null;
        foreach (var name in candidateNames)
        {
            if (element.TryGetProperty(name, out var prop))
            {
                if (prop.ValueKind == JsonValueKind.String) return prop.GetString();
                if (prop.ValueKind == JsonValueKind.Number) return prop.GetRawText();
            }
        }
        return null;
    }

    public static string NormalizeUnifiedStatus(string? rawStatus)
    {
        var norm = (rawStatus ?? string.Empty).Trim().ToLowerInvariant();
        return norm switch
        {
            "pending" or "pending_preparation" or "new" or "created" or "ready" => DeliveryStatuses.PendingPreparation,
            "dispatched" or "in_transit" or "out_for_delivery" or "shipped" or "picked_up" or "on_the_way" => DeliveryStatuses.Dispatched,
            "delivered" or "delivered_collected" or "completed" or "collected" or "تم التسليم" => DeliveryStatuses.DeliveredCollected,
            "postponed" or "rescheduled" or "delayed" or "hold" or "مؤجل" => DeliveryStatuses.Postponed,
            "returned" or "return_to_sender" or "cancelled" or "canceled" or "rejected" or "راجع" or "راجع للمخزن" => DeliveryStatuses.Returned,
            _ => string.Empty
        };
    }
}

public interface IDeliveryProviderAdapterFactory
{
    IDeliveryProviderAdapter Resolve(string providerCode);
}

public sealed class DeliveryProviderAdapterFactory : IDeliveryProviderAdapterFactory
{
    private readonly AlWaseetDeliveryProvider _alWaseet;
    private readonly PrimeDeliveryProvider _prime;

    public DeliveryProviderAdapterFactory(
        AlWaseetDeliveryProvider alWaseet,
        PrimeDeliveryProvider prime)
    {
        _alWaseet = alWaseet;
        _prime = prime;
    }

    public IDeliveryProviderAdapter Resolve(string providerCode)
    {
        var norm = (providerCode ?? string.Empty).Trim().ToUpperInvariant();
        return norm switch
        {
            "PRIME" => _prime,
            "AL_WASEET" or "ALWASEET" or _ => _alWaseet
        };
    }
}
