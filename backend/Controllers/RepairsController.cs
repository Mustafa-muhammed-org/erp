using System.Security.Claims;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.Warehouse.Api.Controllers;

[Authorize]
[ApiController]
[RequiresPlanFeature(PlanFeatureKeys.MaintenanceWorkshop)]
[Route("api/repairs")]
[Route("api/v1/repairs")]
public class RepairsController : ControllerBase
{
    private const string Domain = "REPAIRS";
    private readonly IRepairService _repairService;
    private readonly ILogger<RepairsController> _logger;

    public RepairsController(IRepairService repairService, ILogger<RepairsController> logger)
    {
        _repairService = repairService;
        _logger = logger;
    }

    private string CurrentActor =>
        User.FindFirst(ClaimTypes.Name)?.Value
        ?? User.FindFirst("username")?.Value
        ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value
        ?? "System";

    [HttpGet("tickets")]
    [HasPermission(Permissions.Repairs.View)]
    public async Task<ActionResult<ApiResponse<RepairTicketListResponse>>> GetTickets(
        [FromQuery] string? status = null,
        [FromQuery] Guid? branchId = null,
        [FromQuery] string? search = null,
        [FromQuery] DateTime? fromDate = null,
        [FromQuery] DateTime? toDate = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        CancellationToken ct = default)
    {
        try
        {
            var result = await _repairService.GetTicketsAsync(status, branchId, search, fromDate, toDate, page, pageSize, ct);
            return result.Success ? Ok(result) : StatusCode(MapErrorStatus(result.ErrorCode), result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to list repair tickets.");
            return StatusCode(500, ApiResponse<RepairTicketListResponse>.Fail("ERR_REPAIR_SERVER_ERROR", Domain));
        }
    }

    [HttpGet("tickets/{id:guid}")]
    [HasPermission(Permissions.Repairs.View)]
    public async Task<ActionResult<ApiResponse<RepairTicketDto>>> GetTicketById(Guid id, CancellationToken ct = default)
    {
        try
        {
            var result = await _repairService.GetTicketByIdAsync(id, ct);
            return result.Success ? Ok(result) : StatusCode(MapErrorStatus(result.ErrorCode), result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get repair ticket {TicketId}.", id);
            return StatusCode(500, ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_SERVER_ERROR", Domain));
        }
    }

    [HttpGet("summary")]
    [HasPermission(Permissions.Repairs.View)]
    public async Task<ActionResult<ApiResponse<RepairWorkshopSummaryDto>>> GetSummary(
        [FromQuery] Guid? branchId = null,
        [FromQuery] DateTime? fromDate = null,
        [FromQuery] DateTime? toDate = null,
        CancellationToken ct = default)
    {
        try
        {
            var result = await _repairService.GetSummaryAsync(branchId, fromDate, toDate, ct);
            return result.Success ? Ok(result) : StatusCode(MapErrorStatus(result.ErrorCode), result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get repair summary.");
            return StatusCode(500, ApiResponse<RepairWorkshopSummaryDto>.Fail("ERR_REPAIR_SERVER_ERROR", Domain));
        }
    }

    [HttpPost("tickets")]
    [HasPermission(Permissions.Repairs.Create)]
    public async Task<ActionResult<ApiResponse<RepairTicketDto>>> CreateTicket(
        [FromBody] CreateRepairTicketRequest request,
        CancellationToken ct = default)
    {
        try
        {
            var result = await _repairService.CreateTicketAsync(request, CurrentActor, ct);
            if (!result.Success)
            {
                return StatusCode(MapErrorStatus(result.ErrorCode), result);
            }
            return CreatedAtAction(nameof(GetTicketById), new { id = result.Data!.Id }, result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create repair ticket.");
            return StatusCode(500, ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_SERVER_ERROR", Domain));
        }
    }

    [HttpPut("tickets/{id:guid}")]
    [HasPermission(Permissions.Repairs.Manage)]
    public async Task<ActionResult<ApiResponse<RepairTicketDto>>> UpdateTicket(
        Guid id,
        [FromBody] UpdateRepairTicketRequest request,
        CancellationToken ct = default)
    {
        try
        {
            var result = await _repairService.UpdateTicketAsync(id, request, CurrentActor, ct);
            return result.Success ? Ok(result) : StatusCode(MapErrorStatus(result.ErrorCode), result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to update repair ticket {TicketId}.", id);
            return StatusCode(500, ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_SERVER_ERROR", Domain));
        }
    }

    [HttpPost("tickets/{id:guid}/status")]
    [HasPermission(Permissions.Repairs.Manage)]
    public async Task<ActionResult<ApiResponse<RepairTicketDto>>> UpdateStatus(
        Guid id,
        [FromBody] UpdateRepairStatusRequest request,
        CancellationToken ct = default)
    {
        try
        {
            var result = await _repairService.UpdateStatusAsync(id, request, CurrentActor, ct);
            return result.Success ? Ok(result) : StatusCode(MapErrorStatus(result.ErrorCode), result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to change status for repair ticket {TicketId}.", id);
            return StatusCode(500, ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_SERVER_ERROR", Domain));
        }
    }

    [HttpPost("tickets/{id:guid}/parts")]
    [HasPermission(Permissions.Repairs.Manage)]
    public async Task<ActionResult<ApiResponse<RepairTicketDto>>> AddPart(
        Guid id,
        [FromBody] AddRepairPartRequest request,
        CancellationToken ct = default)
    {
        try
        {
            var result = await _repairService.AddPartAsync(id, request, CurrentActor, ct);
            return result.Success ? Ok(result) : StatusCode(MapErrorStatus(result.ErrorCode), result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to add part to repair ticket {TicketId}.", id);
            return StatusCode(500, ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_SERVER_ERROR", Domain));
        }
    }

    [HttpPost("tickets/{id:guid}/parts/{partId:guid}/reverse")]
    [HasPermission(Permissions.Repairs.Manage)]
    public async Task<ActionResult<ApiResponse<RepairTicketDto>>> ReversePart(
        Guid id,
        Guid partId,
        [FromBody] ReverseRepairPartRequest request,
        CancellationToken ct = default)
    {
        try
        {
            var result = await _repairService.ReversePartAsync(id, partId, request, CurrentActor, ct);
            return result.Success ? Ok(result) : StatusCode(MapErrorStatus(result.ErrorCode), result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to reverse part {PartId} on repair ticket {TicketId}.", partId, id);
            return StatusCode(500, ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_SERVER_ERROR", Domain));
        }
    }

    [HttpPost("tickets/{id:guid}/deliver")]
    [HasPermission(Permissions.Repairs.Deliver)]
    public async Task<ActionResult<ApiResponse<RepairTicketDto>>> DeliverAndPay(
        Guid id,
        [FromBody] DeliverRepairTicketRequest request,
        CancellationToken ct = default)
    {
        try
        {
            var result = await _repairService.DeliverAndPayAsync(id, request, CurrentActor, ct);
            return result.Success ? Ok(result) : StatusCode(MapErrorStatus(result.ErrorCode), result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to deliver repair ticket {TicketId}.", id);
            return StatusCode(500, ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_SERVER_ERROR", Domain));
        }
    }

    [HttpPost("tickets/{id:guid}/cancel")]
    [HasPermission(Permissions.Repairs.Cancel)]
    public async Task<ActionResult<ApiResponse<RepairTicketDto>>> CancelTicket(
        Guid id,
        [FromBody] CancelRepairTicketRequest request,
        CancellationToken ct = default)
    {
        try
        {
            var result = await _repairService.CancelTicketAsync(id, request, CurrentActor, ct);
            return result.Success ? Ok(result) : StatusCode(MapErrorStatus(result.ErrorCode), result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to cancel repair ticket {TicketId}.", id);
            return StatusCode(500, ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_SERVER_ERROR", Domain));
        }
    }

    private static int MapErrorStatus(string? errorCode) => errorCode switch
    {
        "ERR_TENANT_REQUIRED" => StatusCodes.Status401Unauthorized,
        "ERR_BRANCH_ACCESS_DENIED" or "ERR_WAREHOUSE_ACCESS_DENIED" => StatusCodes.Status403Forbidden,
        "ERR_REPAIR_NOT_FOUND" or "ERR_REPAIR_PART_NOT_FOUND" or "ERR_PRODUCT_NOT_FOUND" or "ERR_CUSTOMER_NOT_FOUND" => StatusCodes.Status404NotFound,
        "ERR_CONCURRENCY_LOCK_TIMEOUT" or "ERR_REPAIR_ALREADY_DELIVERED" or "ERR_REPAIR_PART_ALREADY_REVERSED" or "ERR_REPAIR_CANCELLED" => StatusCodes.Status409Conflict,
        "ERR_INSUFFICIENT_STOCK" or "ERR_CREDIT_LIMIT_EXCEEDED" or "ERR_REPAIR_DRAWER_CLOSED" or "ERR_REPAIR_FINALIZED" or "ERR_REPAIR_INVALID_TRANSITION" => StatusCodes.Status422UnprocessableEntity,
        _ => StatusCodes.Status400BadRequest
    };
}
