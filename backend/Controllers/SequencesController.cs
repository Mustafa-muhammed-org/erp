using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.Warehouse.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/sequences")]
[Route("api/v1/sequences")]
public class SequencesController : ControllerBase
{
    private readonly ITenantSequenceGenerator _sequenceGenerator;

    public SequencesController(ITenantSequenceGenerator sequenceGenerator)
    {
        _sequenceGenerator = sequenceGenerator;
    }

    [HttpGet("preview")]
    public async Task<ActionResult<ApiResponse<Dictionary<string, string>>>> GetNextCodePreviews(
        CancellationToken ct)
    {
        var rawTenant = User.FindFirst("tenant_id")?.Value
            ?? User.FindFirst("TenantId")?.Value;

        if (!Guid.TryParse(rawTenant, out var tenantId) || tenantId == Guid.Empty)
        {
            return Unauthorized(ApiResponse<Dictionary<string, string>>.Fail("ERR_TENANT_REQUIRED", "COMMON"));
        }

        var previews = await _sequenceGenerator.PeekAllNextCodesAsync(tenantId, ct);
        return Ok(ApiResponse<Dictionary<string, string>>.Ok(previews));
    }
}
