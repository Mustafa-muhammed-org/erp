using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;

namespace ERP.Warehouse.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/v1/delivery")]
[Route("api/delivery")]
public class DeliveryController : ControllerBase
{
    private readonly IDeliveryService _deliveryService;
    private readonly ILogger<DeliveryController> _logger;

    public DeliveryController(IDeliveryService deliveryService, ILogger<DeliveryController> logger)
    {
        _deliveryService = deliveryService;
        _logger = logger;
    }

    private Guid CurrentUserId =>
        Guid.TryParse(
            User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? User.FindFirst("sub")?.Value,
            out var id)
            ? id
            : Guid.Empty;

    private string CurrentActorName =>
        User.FindFirst("full_name")?.Value
        ?? User.FindFirst(ClaimTypes.Name)?.Value
        ?? User.FindFirst("username")?.Value
        ?? "System";

    private bool HasPermissionOrSuperAdmin(string permissionCode)
    {
        var role = User.FindFirst(ClaimTypes.Role)?.Value ?? User.FindFirst("role")?.Value;
        if (string.Equals(role, nameof(UserRole.SuperAdmin), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(role, nameof(UserRole.PlatformSuperAdmin), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return User.FindAll("permissions")
            .Concat(User.FindAll("permission"))
            .Any(c => string.Equals(c.Value, permissionCode, StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(c.Value, "*", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(c.Value, "all", StringComparison.OrdinalIgnoreCase));
    }

    [HttpGet("shipments")]
    [HasPermission(Permissions.Delivery.OrdersViewAssigned)]
    public async Task<ActionResult<ApiResponse<DeliveryOverviewResponseDto>>> GetShipments(
        [FromQuery] string? status = null,
        [FromQuery] string? deliveryMode = null,
        [FromQuery] Guid? driverUserId = null,
        [FromQuery] string? search = null,
        CancellationToken ct = default)
    {
        var canViewAll = HasPermissionOrSuperAdmin(Permissions.Delivery.OrdersViewAll);
        var result = await _deliveryService.GetOverviewAsync(
            CurrentUserId,
            canViewAll,
            status,
            deliveryMode,
            driverUserId,
            search,
            ct);

        return ToActionResult(result, "DELIVERY");
    }

    [HttpGet("shipments/{id:guid}")]
    [HasPermission(Permissions.Delivery.OrdersViewAssigned)]
    public async Task<ActionResult<ApiResponse<DeliveryShipmentDto>>> GetShipmentById(Guid id, CancellationToken ct = default)
    {
        var canViewAll = HasPermissionOrSuperAdmin(Permissions.Delivery.OrdersViewAll);
        var result = await _deliveryService.GetShipmentByIdAsync(id, CurrentUserId, canViewAll, ct);
        return ToActionResult(result, "DELIVERY");
    }

    [HttpPost("shipments")]
    [HasPermission(Permissions.Delivery.OrdersAssign)]
    public async Task<ActionResult<ApiResponse<DeliveryShipmentDto>>> CreateShipment(
        [FromBody] CreateDeliveryShipmentRequestDto request,
        CancellationToken ct = default)
    {
        var result = await _deliveryService.CreateShipmentAsync(request, CurrentUserId, CurrentActorName, ct);
        return ToActionResult(result, "DELIVERY");
    }

    [HttpPost("shipments/{id:guid}/assign")]
    [HasPermission(Permissions.Delivery.OrdersAssign)]
    public async Task<ActionResult<ApiResponse<DeliveryShipmentDto>>> AssignShipment(
        Guid id,
        [FromBody] AssignDeliveryRequestDto request,
        CancellationToken ct = default)
    {
        var result = await _deliveryService.AssignShipmentAsync(id, request, CurrentUserId, CurrentActorName, ct);
        return ToActionResult(result, "DELIVERY");
    }

    [HttpPost("shipments/{id:guid}/status")]
    [HasPermission(Permissions.Delivery.OrdersUpdateStatus)]
    public async Task<ActionResult<ApiResponse<DeliveryShipmentDto>>> UpdateStatus(
        Guid id,
        [FromBody] UpdateDeliveryStatusRequestDto request,
        CancellationToken ct = default)
    {
        var isDriverRole = User.IsInRole(nameof(UserRole.Driver));
        var canViewAll = HasPermissionOrSuperAdmin(Permissions.Delivery.OrdersViewAll);
        var canReturnStock = HasPermissionOrSuperAdmin(Permissions.Delivery.StockReturn);

        var source = isDriverRole && !canViewAll
            ? DeliveryStatusSources.Driver
            : DeliveryStatusSources.Staff;

        var result = await _deliveryService.UpdateStatusAsync(
            id,
            request,
            CurrentUserId,
            CurrentActorName,
            canViewAll,
            canReturnStock || isDriverRole,
            source,
            ct: ct);

        return ToActionResult(result, "DELIVERY");
    }

    [HttpGet("drivers")]
    [HasPermission(Permissions.Delivery.OrdersAssign)]
    public async Task<ActionResult<ApiResponse<List<DriverSummaryDto>>>> GetDrivers(CancellationToken ct = default)
    {
        var result = await _deliveryService.GetDriversSummaryAsync(ct);
        return ToActionResult(result, "DELIVERY");
    }

    [HttpGet("settlements")]
    [HasPermission(Permissions.Delivery.CodSettle)]
    public async Task<ActionResult<ApiResponse<List<DriverCodSettlementDto>>>> GetSettlements(
        [FromQuery] Guid? driverUserId = null,
        CancellationToken ct = default)
    {
        var result = await _deliveryService.GetSettlementsAsync(driverUserId, ct);
        return ToActionResult(result, "DELIVERY");
    }

    [HttpPost("settlements")]
    [HasPermission(Permissions.Delivery.CodSettle)]
    public async Task<ActionResult<ApiResponse<DriverCodSettlementDto>>> SettleDriverCod(
        [FromBody] SettleDriverCodRequestDto request,
        CancellationToken ct = default)
    {
        var result = await _deliveryService.SettleDriverCodAsync(request, CurrentUserId, CurrentActorName, ct);
        return ToActionResult(result, "DELIVERY");
    }

    [HttpGet("providers")]
    [HasPermission(Permissions.Delivery.OrdersAssign)]
    public async Task<ActionResult<ApiResponse<List<DeliveryProviderDto>>>> GetProviders(CancellationToken ct = default)
    {
        var result = await _deliveryService.GetProvidersAsync(ct);
        return ToActionResult(result, "DELIVERY");
    }

    [HttpPost("providers")]
    [HttpPut("providers")]
    [HasPermission(Permissions.Delivery.ProvidersManage)]
    public async Task<ActionResult<ApiResponse<DeliveryProviderDto>>> UpsertProvider(
        [FromBody] UpsertDeliveryProviderRequestDto request,
        CancellationToken ct = default)
    {
        var result = await _deliveryService.UpsertProviderAsync(request, ct);
        return ToActionResult(result, "DELIVERY");
    }

    [AllowAnonymous]
    [HttpPost("webhooks/{providerCode}")]
    public async Task<ActionResult<ApiResponse<DeliveryShipmentDto>>> ReceiveProviderWebhook(
        string providerCode,
        CancellationToken ct = default)
    {
        string rawBody;
        using (var reader = new StreamReader(Request.Body, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true))
        {
            rawBody = await reader.ReadToEndAsync(ct);
        }

        DeliveryWebhookPayloadDto? payload;
        try
        {
            payload = string.IsNullOrWhiteSpace(rawBody)
                ? null
                : JsonSerializer.Deserialize<DeliveryWebhookPayloadDto>(rawBody, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Malformed webhook payload for provider {ProviderCode}", providerCode);
            return BadRequest(ApiResponse<DeliveryShipmentDto>.Fail("ERR_WEBHOOK_INVALID_PAYLOAD", "DELIVERY"));
        }

        if (payload == null)
        {
            return BadRequest(ApiResponse<DeliveryShipmentDto>.Fail("ERR_WEBHOOK_INVALID_PAYLOAD", "DELIVERY"));
        }

        var secretHeader = Request.Headers["X-Webhook-Secret"].FirstOrDefault()
                           ?? Request.Headers["X-Delivery-Secret"].FirstOrDefault();

        var result = await _deliveryService.ProcessWebhookAsync(providerCode, payload, secretHeader, rawBody, ct);
        return ToActionResult(result, "DELIVERY");
    }

    private ActionResult<ApiResponse<T>> ToActionResult<T>(DeliveryOperationResult<T> result, string domain)
    {
        if (result.Success && result.Data != null)
        {
            return StatusCode(result.StatusCode, ApiResponse<T>.Ok(result.Data));
        }

        return StatusCode(
            result.StatusCode,
            ApiResponse<T>.Fail(result.ErrorCode ?? "ERR_DELIVERY_FAILED", domain));
    }
}
