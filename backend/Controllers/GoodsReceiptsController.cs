using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;

namespace ERP.Warehouse.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/goods-receipts")]
[Route("api/v1/goods-receipts")]
public sealed class GoodsReceiptsController : ControllerBase
{
    private readonly IGoodsReceiptService _goodsReceiptService;
    private readonly ILogger<GoodsReceiptsController> _logger;

    public GoodsReceiptsController(
        IGoodsReceiptService goodsReceiptService,
        ILogger<GoodsReceiptsController> logger)
    {
        _goodsReceiptService = goodsReceiptService;
        _logger = logger;
    }

    [HttpGet]
    [HasPermission(Permissions.Inventory.ReceivingManage)]
    public async Task<IActionResult> GetGoodsReceipts(
        [FromQuery] Guid? warehouseId = null,
        [FromQuery] string? status = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
    {
        var result = await _goodsReceiptService.GetGoodsReceiptsAsync(warehouseId, status, page, pageSize, ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [HasPermission(Permissions.Purchases.OrdersManage)]
    public async Task<IActionResult> CreateGoodsReceipt(
        [FromBody] CreateGoodsReceiptRequest request,
        CancellationToken ct = default)
    {
        var result = await _goodsReceiptService.CreateGoodsReceiptAsync(request, ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/confirm")]
    [HasPermission(Permissions.Inventory.ReceivingManage)]
    public async Task<IActionResult> ConfirmGoodsReceipt(
        [FromRoute] Guid id,
        [FromBody] ConfirmGoodsReceiptRequest request,
        CancellationToken ct = default)
    {
        try
        {
            var result = await _goodsReceiptService.ConfirmGoodsReceiptAsync(id, request, ct);
            return ToActionResult(result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to confirm goods receipt {ReceiptId}", id);
            return StatusCode(StatusCodes.Status500InternalServerError,
                ApiResponse<object>.Fail("ERR_GOODS_RECEIPT_CONFIRM_FAILED", "INVENTORY"));
        }
    }

    private IActionResult ToActionResult<T>(GoodsReceiptServiceResult<T> result)
    {
        if (result.Success && result.Data != null)
        {
            return StatusCode(result.HttpStatusCode, ApiResponse<T>.Ok(result.Data, result.Metadata));
        }

        return StatusCode(
            result.HttpStatusCode,
            ApiResponse<T>.Fail(result.ErrorCode ?? "ERR_UNKNOWN", result.Domain ?? "INVENTORY", result.Metadata));
    }
}
