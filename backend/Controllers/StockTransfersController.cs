using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.Warehouse.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/stock-transfers")]
[Route("api/v1/stock-transfers")]
public sealed class StockTransfersController : ControllerBase
{
    private readonly IStockTransferService _transferService;

    public StockTransfersController(IStockTransferService transferService)
    {
        _transferService = transferService;
    }

    [HttpGet]
    [HasPermission(Permissions.Inventory.TransfersManage)]
    public async Task<IActionResult> GetTransfers(
        [FromQuery] string? status = null,
        [FromQuery] Guid? branchId = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
    {
        var result = await _transferService.GetTransfersAsync(status, branchId, page, pageSize, ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [HasPermission(Permissions.Inventory.TransfersManage)]
    public async Task<IActionResult> DispatchTransfer(
        [FromBody] CreateStockTransferRequestDto request,
        CancellationToken ct = default)
    {
        var result = await _transferService.DispatchTransferAsync(request, ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/receive")]
    [HasPermission(Permissions.Inventory.TransfersManage)]
    public async Task<IActionResult> ReceiveTransfer(
        Guid id,
        CancellationToken ct = default)
    {
        var result = await _transferService.ReceiveTransferAsync(id, ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/cancel")]
    [HasPermission(Permissions.Inventory.TransfersManage)]
    public async Task<IActionResult> CancelTransfer(
        Guid id,
        [FromBody] CancelStockTransferRequestDto? request = null,
        CancellationToken ct = default)
    {
        var result = await _transferService.CancelTransferAsync(id, request?.Reason, ct);
        return ToActionResult(result);
    }

    private IActionResult ToActionResult<T>(TransferServiceResult<T> result)
    {
        if (result.Success)
        {
            return StatusCode(result.HttpStatusCode, ApiResponse<T>.Ok(result.Data!));
        }

        return StatusCode(result.HttpStatusCode, new
        {
            success = false,
            errorCode = result.ErrorCode ?? "ERR_UNKNOWN",
            domain = result.Domain ?? "INVENTORY",
            metadata = result.Metadata
        });
    }
}
