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
[Route("api/inventory/batches")]
[Route("api/v1/inventory/batches")]
public class InventoryBatchesController : ControllerBase
{
    private readonly IInventoryBatchService _batchService;
    private readonly IBranchContextService _branchContext;
    private readonly ILogger<InventoryBatchesController> _logger;

    public InventoryBatchesController(
        IInventoryBatchService batchService,
        IBranchContextService branchContext,
        ILogger<InventoryBatchesController> logger)
    {
        _batchService = batchService;
        _branchContext = branchContext;
        _logger = logger;
    }

    private string CurrentActorName
    {
        get
        {
            var fullName = User.FindFirst("full_name")?.Value?.Trim();
            if (!string.IsNullOrWhiteSpace(fullName)) return fullName;
            return User.FindFirst(ClaimTypes.Name)?.Value
                ?? User.FindFirst("username")?.Value
                ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value
                ?? "System";
        }
    }

    [HttpGet]
    [HasPermission(Permissions.Inventory.BatchesView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<InventoryBatchDto>>>> GetBatches(
        [FromQuery] Guid? branchId = null,
        [FromQuery] Guid? warehouseId = null,
        [FromQuery] Guid? productId = null,
        [FromQuery] string? alertLevel = null,
        [FromQuery] string? status = null,
        [FromQuery] string? search = null,
        [FromQuery] bool includeDepleted = false,
        [FromQuery] int limit = 250,
        CancellationToken ct = default)
    {
        var branchAccess = await _branchContext.ResolveBranchContextAsync(branchId, requireSingleBranch: false, ct, allowAllBranchesMode: true);
        if (!branchAccess.Success)
        {
            return StatusCode(branchAccess.HttpStatusCode,
                ApiResponse<IReadOnlyList<InventoryBatchDto>>.Fail(
                    branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                    branchAccess.Domain ?? "BRANCH"));
        }

        var scope = await _branchContext.ResolveAccessibleWarehousesAsync(
            branchAccess.TenantId,
            branchAccess.EffectiveBranchId,
            applyUserWarehouseRestriction: true,
            ct: ct);

        if (warehouseId.HasValue && warehouseId.Value != Guid.Empty && !scope.AccessibleWarehouseIds.Contains(warehouseId.Value))
        {
            return StatusCode(StatusCodes.Status403Forbidden,
                ApiResponse<IReadOnlyList<InventoryBatchDto>>.Fail("ERR_WAREHOUSE_ACCESS_DENIED", "INVENTORY"));
        }

        var batches = await _batchService.GetBatchesAsync(
            branchAccess.TenantId,
            warehouseId,
            productId,
            alertLevel,
            status,
            search,
            includeDepleted,
            limit,
            ct);

        if (!warehouseId.HasValue && !branchAccess.AllBranchesAllowed)
        {
            batches = batches.Where(b => scope.AccessibleWarehouseIds.Contains(b.WarehouseId)).ToList();
        }

        return Ok(ApiResponse<IReadOnlyList<InventoryBatchDto>>.Ok(batches));
    }

    [HttpGet("pos-product/{productId:guid}")]
    [HasPermission(Permissions.Inventory.BatchesView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<InventoryBatchDto>>>> GetProductBatchesForPos(
        Guid productId,
        [FromQuery] Guid warehouseId,
        CancellationToken ct = default)
    {
        if (warehouseId == Guid.Empty)
        {
            return BadRequest(ApiResponse<IReadOnlyList<InventoryBatchDto>>.Fail("INVALID_WAREHOUSE", "INVENTORY"));
        }

        var branchAccess = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: false, ct: ct, allowAllBranchesMode: true);
        if (!branchAccess.Success)
        {
            return StatusCode(branchAccess.HttpStatusCode,
                ApiResponse<IReadOnlyList<InventoryBatchDto>>.Fail(
                    branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                    branchAccess.Domain ?? "BRANCH"));
        }

        var scope = await _branchContext.ResolveAccessibleWarehousesAsync(branchAccess.TenantId, branchAccess.EffectiveBranchId, ct: ct);
        if (!scope.AccessibleWarehouseIds.Contains(warehouseId))
        {
            return StatusCode(StatusCodes.Status403Forbidden,
                ApiResponse<IReadOnlyList<InventoryBatchDto>>.Fail("ERR_WAREHOUSE_ACCESS_DENIED", "INVENTORY"));
        }

        var batches = await _batchService.GetProductBatchesForPosAsync(branchAccess.TenantId, warehouseId, productId, ct);
        return Ok(ApiResponse<IReadOnlyList<InventoryBatchDto>>.Ok(batches));
    }

    [HttpGet("lookup")]
    [HasPermission(Permissions.Inventory.BatchesView)]
    public async Task<ActionResult<ApiResponse<InventoryBatchDto>>> LookupByCode(
        [FromQuery] Guid warehouseId,
        [FromQuery] string code,
        CancellationToken ct = default)
    {
        if (warehouseId == Guid.Empty || string.IsNullOrWhiteSpace(code))
        {
            return BadRequest(ApiResponse<InventoryBatchDto>.Fail("ERR_INVALID_PAYLOAD", "INVENTORY"));
        }

        var branchAccess = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: false, ct: ct, allowAllBranchesMode: true);
        if (!branchAccess.Success)
        {
            return StatusCode(branchAccess.HttpStatusCode,
                ApiResponse<InventoryBatchDto>.Fail(
                    branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                    branchAccess.Domain ?? "BRANCH"));
        }

        var batch = await _batchService.LookupBatchByCodeAsync(branchAccess.TenantId, warehouseId, code, ct);
        if (batch == null)
        {
            return NotFound(ApiResponse<InventoryBatchDto>.Fail("ERR_BATCH_NOT_FOUND", "INVENTORY"));
        }

        return Ok(ApiResponse<InventoryBatchDto>.Ok(batch));
    }

    [HttpGet("radar-summary")]
    [HasPermission(Permissions.Inventory.BatchesView)]
    public async Task<ActionResult<ApiResponse<ExpiryRadarSummaryDto>>> GetRadarSummary(
        [FromQuery] Guid? branchId = null,
        [FromQuery] Guid? warehouseId = null,
        [FromQuery] bool refresh = false,
        CancellationToken ct = default)
    {
        var branchAccess = await _branchContext.ResolveBranchContextAsync(branchId, requireSingleBranch: false, ct, allowAllBranchesMode: true);
        if (!branchAccess.Success)
        {
            return StatusCode(branchAccess.HttpStatusCode,
                ApiResponse<ExpiryRadarSummaryDto>.Fail(
                    branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                    branchAccess.Domain ?? "BRANCH"));
        }

        var summary = await _batchService.GetRadarSummaryAsync(branchAccess.TenantId, warehouseId, refresh, ct);
        return Ok(ApiResponse<ExpiryRadarSummaryDto>.Ok(summary));
    }

    [HttpPost("scan")]
    [HasPermission(Permissions.Inventory.BatchesManage)]
    public async Task<ActionResult<ApiResponse<BatchScanResultDto>>> TriggerScan(CancellationToken ct = default)
    {
        var branchAccess = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: false, ct: ct, allowAllBranchesMode: true);
        if (!branchAccess.Success)
        {
            return StatusCode(branchAccess.HttpStatusCode,
                ApiResponse<BatchScanResultDto>.Fail(
                    branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                    branchAccess.Domain ?? "BRANCH"));
        }

        var result = await _batchService.ScanTenantBatchesAsync(branchAccess.TenantId, ct);
        return Ok(ApiResponse<BatchScanResultDto>.Ok(result));
    }

    [HttpPost("{id:guid}/dispose")]
    [HasPermission(Permissions.Inventory.BatchesManage)]
    public async Task<ActionResult<ApiResponse<InventoryBatchDto>>> DisposeExpiredBatch(
        Guid id,
        [FromBody] DisposeExpiredBatchRequest? request,
        CancellationToken ct = default)
    {
        var branchAccess = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: false, ct: ct, allowAllBranchesMode: true);
        if (!branchAccess.Success)
        {
            return StatusCode(branchAccess.HttpStatusCode,
                ApiResponse<InventoryBatchDto>.Fail(
                    branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                    branchAccess.Domain ?? "BRANCH"));
        }

        try
        {
            var result = await _batchService.DisposeExpiredBatchAsync(
                branchAccess.TenantId,
                id,
                request ?? new DisposeExpiredBatchRequest(),
                CurrentActorName,
                ct);
            return Ok(ApiResponse<InventoryBatchDto>.Ok(result));
        }
        catch (BatchOperationException ex)
        {
            return StatusCode(ex.StatusCode, ApiResponse<InventoryBatchDto>.Fail(ex.ErrorCode, ex.Domain, ex.Metadata));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to dispose expired batch {BatchId}", id);
            return StatusCode(500, ApiResponse<InventoryBatchDto>.Fail("ERR_BATCH_DISPOSE_FAILED", "INVENTORY"));
        }
    }

    [HttpPost("{id:guid}/return-to-supplier")]
    [HasPermission(Permissions.Inventory.BatchesManage)]
    public async Task<ActionResult<ApiResponse<object>>> ReturnBatchToSupplier(
        Guid id,
        [FromBody] ReturnBatchToSupplierRequest? request,
        CancellationToken ct = default)
    {
        var branchAccess = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: false, ct: ct, allowAllBranchesMode: true);
        if (!branchAccess.Success)
        {
            return StatusCode(branchAccess.HttpStatusCode,
                ApiResponse<object>.Fail(
                    branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                    branchAccess.Domain ?? "BRANCH"));
        }

        try
        {
            var result = await _batchService.ReturnBatchToSupplierAsync(
                branchAccess.TenantId,
                id,
                request ?? new ReturnBatchToSupplierRequest(),
                CurrentActorName,
                ct);
            return Ok(ApiResponse<object>.Ok(result));
        }
        catch (BatchOperationException ex)
        {
            return StatusCode(ex.StatusCode, ApiResponse<object>.Fail(ex.ErrorCode, ex.Domain, ex.Metadata));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to return batch {BatchId} to supplier", id);
            return StatusCode(500, ApiResponse<object>.Fail("ERR_BATCH_SUPPLIER_RETURN_FAILED", "PURCHASES"));
        }
    }

    [HttpPost("{id:guid}/clearance-promo")]
    [HasPermission(Permissions.Inventory.BatchesManage)]
    public async Task<ActionResult<ApiResponse<InventoryBatchDto>>> CreateExpiryClearancePromo(
        Guid id,
        [FromBody] CreateExpiryClearancePromoRequest request,
        CancellationToken ct = default)
    {
        if (request == null)
        {
            return BadRequest(ApiResponse<InventoryBatchDto>.Fail("ERR_INVALID_PAYLOAD", "INVENTORY"));
        }

        var branchAccess = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: false, ct: ct, allowAllBranchesMode: true);
        if (!branchAccess.Success)
        {
            return StatusCode(branchAccess.HttpStatusCode,
                ApiResponse<InventoryBatchDto>.Fail(
                    branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                    branchAccess.Domain ?? "BRANCH"));
        }

        try
        {
            var result = await _batchService.CreateExpiryClearancePromoAsync(
                branchAccess.TenantId,
                id,
                request,
                CurrentActorName,
                ct);
            return Ok(ApiResponse<InventoryBatchDto>.Ok(result));
        }
        catch (BatchOperationException ex)
        {
            return StatusCode(ex.StatusCode, ApiResponse<InventoryBatchDto>.Fail(ex.ErrorCode, ex.Domain, ex.Metadata));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create clearance promo for batch {BatchId}", id);
            return StatusCode(500, ApiResponse<InventoryBatchDto>.Fail("ERR_CLEARANCE_PROMO_FAILED", "INVENTORY"));
        }
    }

    [HttpPost("{id:guid}/quarantine")]
    [HasPermission(Permissions.Inventory.BatchesManage)]
    public async Task<ActionResult<ApiResponse<InventoryBatchDto>>> SetQuarantine(
        Guid id,
        [FromBody] QuarantineBatchRequest? request,
        CancellationToken ct = default)
    {
        var branchAccess = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: false, ct: ct, allowAllBranchesMode: true);
        if (!branchAccess.Success)
        {
            return StatusCode(branchAccess.HttpStatusCode,
                ApiResponse<InventoryBatchDto>.Fail(
                    branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                    branchAccess.Domain ?? "BRANCH"));
        }

        try
        {
            var result = await _batchService.SetBatchQuarantineAsync(
                branchAccess.TenantId,
                id,
                request ?? new QuarantineBatchRequest(),
                CurrentActorName,
                ct);
            return Ok(ApiResponse<InventoryBatchDto>.Ok(result));
        }
        catch (BatchOperationException ex)
        {
            return StatusCode(ex.StatusCode, ApiResponse<InventoryBatchDto>.Fail(ex.ErrorCode, ex.Domain, ex.Metadata));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to update quarantine status for batch {BatchId}", id);
            return StatusCode(500, ApiResponse<InventoryBatchDto>.Fail("ERR_BATCH_QUARANTINE_FAILED", "INVENTORY"));
        }
    }
}
