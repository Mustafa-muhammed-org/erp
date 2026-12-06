using System.Security.Claims;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.Warehouse.Api.Controllers;

[Authorize(Roles = "SuperAdmin")]
[ApiController]
[Route("api/company")]
[Route("api/v1/company")]
public sealed class TenantResetController : ControllerBase
{
    private readonly ITenantResetService _tenantResetService;

    public TenantResetController(ITenantResetService tenantResetService)
    {
        _tenantResetService = tenantResetService;
    }

    [HttpPost("reset-data")]
    [HasPermission(Permissions.System.SettingsManage)]
    public async Task<ActionResult<ApiResponse<SelectiveTenantResetSummaryDto>>> ResetData(
        [FromBody] SelectiveTenantResetRequestDto? request,
        CancellationToken ct)
    {
        if (string.Equals(User.FindFirst("support_session")?.Value, "true", StringComparison.OrdinalIgnoreCase))
        {
            return StatusCode(403, ApiResponse<SelectiveTenantResetSummaryDto>.Fail("ERR_SUPPORT_SESSION_READ_ONLY", "PRIVACY"));
        }

        if (!Guid.TryParse(User.FindFirst("tenant_id")?.Value, out var tenantId) || tenantId == Guid.Empty)
        {
            return BadRequest(ApiResponse<SelectiveTenantResetSummaryDto>.Fail("ERR_TENANT_REQUIRED", "AUTH"));
        }

        var rawUserId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value
                        ?? User.FindFirst("sub")?.Value
                        ?? User.FindFirst("user_id")?.Value;
        if (!Guid.TryParse(rawUserId, out var callerUserId) || callerUserId == Guid.Empty)
        {
            return Unauthorized(ApiResponse<SelectiveTenantResetSummaryDto>.Fail("ERR_UNAUTHORIZED", "SECURITY"));
        }

        if (request is null)
        {
            return BadRequest(ApiResponse<SelectiveTenantResetSummaryDto>.Fail("ERR_RESET_SELECTION_EMPTY", "SYSTEM"));
        }

        var actorUsername = User.FindFirst(ClaimTypes.Name)?.Value
                            ?? User.FindFirst("username")?.Value
                            ?? callerUserId.ToString();

        try
        {
            var result = await _tenantResetService.ExecuteSelectiveResetAsync(
                tenantId,
                callerUserId,
                actorUsername,
                request,
                ct);

            if (!result.Success)
            {
                return result.ErrorCode switch
                {
                    "ERR_FORBIDDEN_ACTION" => StatusCode(403, result),
                    "ERR_INVALID_PASSWORD" => StatusCode(403, result),
                    "ERR_UNAUTHORIZED" => Unauthorized(result),
                    "ERR_RESET_DEPENDENCY_CONFLICT" => StatusCode(409, result),
                    "ERR_RESET_IMMUTABILITY_BLOCKED" => StatusCode(409, result),
                    "ERR_TENANT_RESET_FAILED" => StatusCode(500, result),
                    _ => BadRequest(result)
                };
            }

            return Ok(result);
        }
        catch (Exception ex)
        {
            var meta = new Dictionary<string, object>
            {
                ["step"] = "controller_dispatch",
                ["sqlState"] = ex.GetType().Name
            };
            return StatusCode(500, ApiResponse<SelectiveTenantResetSummaryDto>.Fail("ERR_TENANT_RESET_FAILED", "SYSTEM", meta));
        }
    }
}
