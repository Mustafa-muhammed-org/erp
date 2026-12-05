using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;

namespace ERP.Warehouse.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/finance/profitability")]
[Route("api/v1/finance/profitability")]
public class ProfitabilityController : ControllerBase
{
    private readonly IProfitabilityEngineService _profitabilityService;
    private readonly ILogger<ProfitabilityController> _logger;

    public ProfitabilityController(
        IProfitabilityEngineService profitabilityService,
        ILogger<ProfitabilityController> logger)
    {
        _profitabilityService = profitabilityService;
        _logger = logger;
    }

    [HttpGet]
    [HasPermission(Permissions.Reports.FinancialReports)]
    public async Task<ActionResult<ApiResponse<ProfitabilityReportDto>>> GetProfitability(
        [FromQuery] DateTime? fromDate = null,
        [FromQuery] DateTime? toDate = null,
        [FromQuery] Guid? branchId = null,
        CancellationToken ct = default)
    {
        try
        {
            var result = await _profitabilityService.GetProfitabilityReportAsync(fromDate, toDate, branchId, ct);
            if (!result.Success)
            {
                return StatusCode(MapErrorStatus(result.ErrorCode), result);
            }
            return Ok(result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load profitability report.");
            return StatusCode(500, ApiResponse<ProfitabilityReportDto>.Fail("ERR_PROFITABILITY_FAILED", "EXPENSES"));
        }
    }

    [HttpPost("simulate")]
    [HasPermission(Permissions.Reports.FinancialReports)]
    public async Task<ActionResult<ApiResponse<ProfitabilitySimulationResultDto>>> SimulateWhatIf(
        [FromBody] ProfitabilitySimulationRequest request,
        CancellationToken ct = default)
    {
        try
        {
            var result = await _profitabilityService.SimulateWhatIfAsync(request, ct);
            if (!result.Success)
            {
                return StatusCode(MapErrorStatus(result.ErrorCode), result);
            }
            return Ok(result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to run profitability what-if simulation.");
            return StatusCode(500, ApiResponse<ProfitabilitySimulationResultDto>.Fail("ERR_PROFITABILITY_FAILED", "EXPENSES"));
        }
    }

    [HttpGet("insights")]
    [HasPermission(Permissions.Reports.FinancialReports)]
    public async Task<ActionResult<ApiResponse<ProfitabilityInsightsResponseDto>>> GetInsights(
        [FromQuery] DateTime? fromDate = null,
        [FromQuery] DateTime? toDate = null,
        [FromQuery] Guid? branchId = null,
        CancellationToken ct = default)
    {
        try
        {
            var result = await _profitabilityService.GetInsightsAsync(fromDate, toDate, branchId, ct);
            if (!result.Success)
            {
                return StatusCode(MapErrorStatus(result.ErrorCode), result);
            }
            return Ok(result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load profitability insights.");
            return StatusCode(500, ApiResponse<ProfitabilityInsightsResponseDto>.Fail("ERR_PROFITABILITY_FAILED", "EXPENSES"));
        }
    }

    private static int MapErrorStatus(string? errorCode) => errorCode switch
    {
        "ERR_BRANCH_ACCESS_DENIED" => StatusCodes.Status403Forbidden,
        "ERR_TENANT_REQUIRED" => StatusCodes.Status401Unauthorized,
        "ERR_BRANCH_REQUIRED" => StatusCodes.Status400BadRequest,
        _ => StatusCodes.Status400BadRequest
    };
}
