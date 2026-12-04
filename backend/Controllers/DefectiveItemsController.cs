using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;

namespace ERP.Warehouse.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/defective-items")]
[Route("api/v1/defective-items")]
public class DefectiveItemsController : ControllerBase
{
    private readonly IDefectiveItemsService _defectiveItemsService;

    public DefectiveItemsController(IDefectiveItemsService defectiveItemsService)
    {
        _defectiveItemsService = defectiveItemsService;
    }

    private string CurrentActorName =>
        User.FindFirst(ClaimTypes.Name)?.Value
        ?? User.FindFirst("username")?.Value
        ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value
        ?? "System";

    [HttpGet]
    [HasPermission(Permissions.Inventory.ItemsView)]
    public async Task<ActionResult<ApiResponse<List<DefectiveItemDto>>>> GetDefectiveItems(
        [FromQuery] string? status = null,
        [FromQuery] int limit = 200,
        CancellationToken ct = default)
    {
        var items = await _defectiveItemsService.GetDefectiveItemsAsync(status, limit, ct);
        return Ok(ApiResponse<List<DefectiveItemDto>>.Ok(items));
    }

    [HttpPost]
    [HasPermission(Permissions.Inventory.ItemsEdit)]
    public async Task<ActionResult<ApiResponse<DefectiveItemDto>>> CreateDefectiveItem(
        [FromBody] CreateDefectiveItemRequest request,
        CancellationToken ct = default)
    {
        var result = await _defectiveItemsService.CreateDefectiveItemAsync(request, CurrentActorName, ct);
        if (!result.Success)
        {
            return StatusCode(result.StatusCode, ApiResponse<DefectiveItemDto>.Fail(result.ErrorCode ?? "ERR_DEFECTIVE_CREATE_FAILED", "INVENTORY", result.Metadata));
        }
        return Ok(ApiResponse<DefectiveItemDto>.Ok(result.Data!));
    }

    [HttpPut("{id:guid}/status")]
    [HasPermission(Permissions.Inventory.ItemsEdit)]
    public async Task<ActionResult<ApiResponse<DefectiveItemDto>>> UpdateStatus(
        [FromRoute] Guid id,
        [FromBody] UpdateDefectiveItemStatusRequest request,
        CancellationToken ct = default)
    {
        var result = await _defectiveItemsService.UpdateStatusAsync(id, request, CurrentActorName, ct);
        if (!result.Success)
        {
            return StatusCode(result.StatusCode, ApiResponse<DefectiveItemDto>.Fail(result.ErrorCode ?? "ERR_DEFECTIVE_UPDATE_FAILED", "INVENTORY", result.Metadata));
        }
        return Ok(ApiResponse<DefectiveItemDto>.Ok(result.Data!));
    }
}
