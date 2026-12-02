using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;

namespace ERP.Warehouse.Api.Controllers;

[Authorize]
[RequiresPlanFeature(PlanFeatureKeys.LoyaltyPoints)]
[ApiController]
[Route("api/loyalty")]
[Route("api/v1/loyalty")]
public class LoyaltyController : ControllerBase
{
    private readonly ILoyaltyService _loyaltyService;
    private readonly ILogger<LoyaltyController> _logger;

    public LoyaltyController(ILoyaltyService loyaltyService, ILogger<LoyaltyController> logger)
    {
        _loyaltyService = loyaltyService;
        _logger = logger;
    }

    private string CurrentActorName =>
        User.FindFirst(ClaimTypes.Name)?.Value
        ?? User.FindFirst("username")?.Value
        ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value
        ?? "System";

    [HttpGet("settings")]
    public async Task<ActionResult<LoyaltySettingsDto>> GetSettings(CancellationToken ct)
    {
        var settings = await _loyaltyService.GetSettingsAsync(ct);
        return Ok(settings);
    }

    [HasPermission(Permissions.System.SettingsManage)]
    [HttpPut("settings")]
    public async Task<ActionResult<LoyaltySettingsDto>> UpdateSettings(
        [FromBody] UpdateLoyaltySettingsRequestDto request,
        CancellationToken ct)
    {
        try
        {
            var updated = await _loyaltyService.UpdateSettingsAsync(request, CurrentActorName, ct);
            return Ok(updated);
        }
        catch (ApplicationException ex) when (ex.Message.Contains("ERR_INVALID_LOYALTY_CONFIG"))
        {
            return BadRequest(new { errorCode = "ERR_INVALID_LOYALTY_CONFIG" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to update loyalty settings");
            return StatusCode(500, new { errorCode = "ERR_LOYALTY_SETTINGS_UPDATE_FAILED" });
        }
    }

    [HasPermission(Permissions.System.SettingsManage)]
    [HttpPut("settings/toggle")]
    public async Task<ActionResult<ApiResponse<LoyaltySettingsDto>>> ToggleSettings(
        [FromBody] ToggleLoyaltySettingsRequestDto request,
        CancellationToken ct)
    {
        try
        {
            var updated = await _loyaltyService.ToggleSettingsAsync(request, CurrentActorName, ct);
            return Ok(ApiResponse<LoyaltySettingsDto>.Ok(updated));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to toggle loyalty settings");
            return StatusCode(500, ApiResponse<LoyaltySettingsDto>.Fail("ERR_LOYALTY_SETTINGS_UPDATE_FAILED", "LOYALTY"));
        }
    }

    [HttpGet("transactions")]
    public async Task<ActionResult<IEnumerable<LoyaltyTransactionDto>>> GetTransactions(
        [FromQuery] Guid? customerId,
        [FromQuery] int limit = 100,
        CancellationToken ct = default)
    {
        var items = await _loyaltyService.GetTransactionsAsync(customerId, limit, ct);
        return Ok(items);
    }

    [HttpGet("customers/{customerId:guid}")]
    public async Task<ActionResult<CustomerLoyaltySummaryDto>> GetCustomerSummary(
        [FromRoute] Guid customerId,
        CancellationToken ct)
    {
        var summary = await _loyaltyService.GetCustomerLoyaltySummaryAsync(customerId, ct);
        if (summary == null)
        {
            return NotFound(new { errorCode = "ERR_CUSTOMER_NOT_FOUND" });
        }
        return Ok(summary);
    }

    [HttpPost("adjust")]
    public async Task<ActionResult<LoyaltyTransactionDto>> AdjustPoints(
        [FromBody] LoyaltyManualAdjustmentDto request,
        CancellationToken ct)
    {
        try
        {
            var tx = await _loyaltyService.AdjustPointsManuallyAsync(request, CurrentActorName, ct);
            return Ok(tx);
        }
        catch (ApplicationException ex)
        {
            var errorCode = ex.Message.Contains("ERR_LOYALTY_WALKIN_NOT_ALLOWED")
                ? "ERR_LOYALTY_WALKIN_NOT_ALLOWED"
                : ex.Message.Contains("ERR_CUSTOMER_NOT_FOUND")
                ? "ERR_CUSTOMER_NOT_FOUND"
                : "ERR_LOYALTY_ADJUSTMENT_FAILED";
            return BadRequest(new { errorCode });
        }
    }

    [HttpPost("customers/{customerId:guid}/reset-pin")]
    public async Task<IActionResult> ResetCustomerPin(
        [FromRoute] Guid customerId,
        [FromBody] ResetCustomerLoyaltyPinRequestDto? request,
        CancellationToken ct)
    {
        try
        {
            await _loyaltyService.ResetCustomerLoyaltyPinAsync(customerId, request?.TemporaryPin, CurrentActorName, ct);
            return Ok(new { success = true });
        }
        catch (ApplicationException ex)
        {
            var code = ex.Message.Contains("ERR_INVALID_PIN_FORMAT") ? "ERR_INVALID_PIN_FORMAT"
                : ex.Message.Contains("ERR_LOYALTY_WALKIN_NOT_ALLOWED") ? "ERR_LOYALTY_WALKIN_NOT_ALLOWED"
                : ex.Message.Contains("ERR_CUSTOMER_NOT_FOUND") ? "ERR_CUSTOMER_NOT_FOUND"
                : "ERR_LOYALTY_PIN_RESET_FAILED";
            return BadRequest(new { errorCode = code });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to reset loyalty PIN for customer {CustomerId}", customerId);
            return StatusCode(500, new { errorCode = "ERR_LOYALTY_PIN_RESET_FAILED" });
        }
    }

    [HttpPost("notifications/send")]
    public async Task<IActionResult> SendNotification(
        [FromBody] SendLoyaltyNotificationRequestDto request,
        CancellationToken ct)
    {
        try
        {
            var sent = await _loyaltyService.SendLoyaltyNotificationAsync(request, CurrentActorName, ct);
            return Ok(new { success = true, data = sent });
        }
        catch (ApplicationException ex)
        {
            if (ex.Message.Contains("ERR_LOYALTY_SYSTEM_DISABLED"))
            {
                return StatusCode(403, new { errorCode = "ERR_LOYALTY_SYSTEM_DISABLED" });
            }
            var code = ex.Message.Contains("ERR_CUSTOMER_NOT_FOUND")
                ? "ERR_CUSTOMER_NOT_FOUND"
                : "ERR_INVALID_NOTIFICATION_PAYLOAD";
            return BadRequest(new { errorCode = code });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send loyalty notification");
            return StatusCode(500, new { errorCode = "ERR_LOYALTY_NOTIFICATION_SEND_FAILED" });
        }
    }

    [HttpGet("customers/recipients")]
    public async Task<ActionResult<ApiResponse<List<LoyaltyRecipientDto>>>> GetRecipients(CancellationToken ct)
    {
        var recipients = await _loyaltyService.GetLoyaltyRecipientsAsync(ct);
        return Ok(ApiResponse<List<LoyaltyRecipientDto>>.Ok(recipients));
    }

    [HttpPost("campaigns/send")]
    public async Task<ActionResult<ApiResponse<SendLoyaltyCampaignResultDto>>> SendCampaign(
        [FromBody] SendLoyaltyCampaignRequestDto request,
        CancellationToken ct)
    {
        try
        {
            var result = await _loyaltyService.SendLoyaltyCampaignAsync(request, CurrentActorName, ct);
            return Ok(ApiResponse<SendLoyaltyCampaignResultDto>.Ok(result));
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, ApiResponse<SendLoyaltyCampaignResultDto>.Fail(ex.Message, "LOYALTY"));
        }
        catch (ApplicationException ex)
        {
            if (ex.Message.Contains("ERR_LOYALTY_SYSTEM_DISABLED"))
            {
                return StatusCode(403, ApiResponse<SendLoyaltyCampaignResultDto>.Fail("ERR_LOYALTY_SYSTEM_DISABLED", "LOYALTY"));
            }
            var code = ex.Message.Contains("ERR_NO_RECIPIENTS_SELECTED")
                ? "ERR_NO_RECIPIENTS_SELECTED"
                : "ERR_INVALID_NOTIFICATION_PAYLOAD";
            return BadRequest(ApiResponse<SendLoyaltyCampaignResultDto>.Fail(code, "LOYALTY"));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send loyalty campaign");
            return StatusCode(500, ApiResponse<SendLoyaltyCampaignResultDto>.Fail("ERR_LOYALTY_NOTIFICATION_SEND_FAILED", "LOYALTY"));
        }
    }
}
