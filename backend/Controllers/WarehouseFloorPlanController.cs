using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;

namespace ERP.Warehouse.Api.Controllers;

[Authorize]
[RequiresPlanFeature(PlanFeatureKeys.ShelvesOrganizer)]
[ApiController]
[Route("api/warehouses")]
[Route("api/v1/warehouses")]
public class WarehouseFloorPlanController : ControllerBase
{
    private readonly IWarehouseFloorPlanService _floorPlanService;

    public WarehouseFloorPlanController(IWarehouseFloorPlanService floorPlanService)
    {
        _floorPlanService = floorPlanService;
    }

    [HttpGet("{warehouseIdOrCode}/floor-plan")]
    [HasPermission(Permissions.Inventory.ItemsView)]
    public async Task<ActionResult<ApiResponse<WarehouseFloorPlanDto>>> GetFloorPlan(
        string warehouseIdOrCode,
        CancellationToken ct = default)
    {
        var result = await _floorPlanService.GetFloorPlanAsync(warehouseIdOrCode, ct);
        return MapResult(result);
    }

    [HttpPut("{warehouseIdOrCode}/floor-plan")]
    [HasPermission(Permissions.Inventory.WarehousesManage)]
    public async Task<ActionResult<ApiResponse<WarehouseFloorPlanDto>>> SaveFloorPlan(
        string warehouseIdOrCode,
        [FromBody] SaveFloorPlanRequest? request,
        CancellationToken ct = default)
    {
        var result = await _floorPlanService.SaveFloorPlanAsync(warehouseIdOrCode, request, ct);
        return MapResult(result);
    }

    [HttpGet("elements/{elementId:guid}/levels")]
    [HasPermission(Permissions.Inventory.ItemsView)]
    public async Task<ActionResult<ApiResponse<ElementLevelsDetailDto>>> GetElementLevels(
        Guid elementId,
        CancellationToken ct = default)
    {
        var result = await _floorPlanService.GetElementLevelsAsync(elementId, ct);
        return MapResult(result);
    }

    [HttpPost("elements/move-stock")]
    [HasPermission(Permissions.Inventory.WarehousesManage)]
    public async Task<ActionResult<ApiResponse<MoveFloorBinStockResultDto>>> MoveStock(
        [FromBody] MoveFloorBinStockRequest? request,
        CancellationToken ct = default)
    {
        var result = await _floorPlanService.MoveStockAsync(request, ct);
        return MapResult(result);
    }

    private ActionResult<ApiResponse<T>> MapResult<T>(ApiResponse<T> result)
    {
        if (result.Success)
        {
            return Ok(result);
        }

        return result.ErrorCode switch
        {
            "ERR_TENANT_REQUIRED" => Unauthorized(result),
            "ERR_WAREHOUSE_ACCESS_DENIED" => StatusCode(StatusCodes.Status403Forbidden, result),
            "ERR_WAREHOUSE_NOT_FOUND" or "ERR_ELEMENT_NOT_FOUND" => NotFound(result),
            "ERR_LAYOUT_COLLISION" or "ERR_RACK_NOT_EMPTY" or "ERR_RACK_LEVEL_NOT_EMPTY" or "ERR_ELEMENT_CODE_ALREADY_EXISTS" or "ERR_DIMENSIONS_BELOW_ELEMENTS" or "ERR_SHELF_NOT_EMPTY" => Conflict(result),
            "ERR_INSUFFICIENT_UNASSIGNED_STOCK" or "ERR_INSUFFICIENT_BIN_STOCK" => UnprocessableEntity(result),
            "ERR_FLOOR_PLAN_SAVE_FAILED" or "ERR_FLOOR_BIN_MOVE_FAILED" => StatusCode(500, result),
            _ => BadRequest(result)
        };
    }
}
