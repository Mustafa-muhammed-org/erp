using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.Warehouse.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/branches")]
[Route("api/v1/branches")]
public sealed class BranchesController : ControllerBase
{
    private readonly IBranchService _branchService;

    public BranchesController(IBranchService branchService)
    {
        _branchService = branchService;
    }

    [HttpGet]
    public async Task<IActionResult> GetBranches(
        [FromQuery] bool includeInactive = true,
        CancellationToken ct = default)
    {
        var result = await _branchService.GetBranchesAsync(includeInactive, ct);
        return ToActionResult(result);
    }

    [HttpGet("my")]
    public async Task<IActionResult> GetMyBranches(CancellationToken ct = default)
    {
        var result = await _branchService.GetMyBranchesAsync(ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [HasPermission(Permissions.System.SettingsManage)]
    public async Task<IActionResult> CreateBranch(
        [FromBody] UpsertBranchRequestDto request,
        CancellationToken ct = default)
    {
        var result = await _branchService.CreateBranchAsync(request, ct);
        return ToActionResult(result);
    }

    [HttpPut("{id:guid}")]
    [HasPermission(Permissions.System.SettingsManage)]
    public async Task<IActionResult> UpdateBranch(
        Guid id,
        [FromBody] UpsertBranchRequestDto request,
        CancellationToken ct = default)
    {
        var result = await _branchService.UpdateBranchAsync(id, request, ct);
        return ToActionResult(result);
    }

    [HttpPut("{id:guid}/status")]
    [HttpPatch("{id:guid}/status")]
    [HasPermission(Permissions.System.SettingsManage)]
    public async Task<IActionResult> ToggleBranchStatus(
        Guid id,
        [FromBody] ToggleBranchStatusRequestDto? request,
        CancellationToken ct = default)
    {
        var result = await _branchService.ToggleBranchStatusAsync(id, request?.IsActive, ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}/users")]
    [HasPermission(Permissions.System.UsersManage)]
    public async Task<IActionResult> GetBranchUsers(Guid id, CancellationToken ct = default)
    {
        var result = await _branchService.GetBranchUserIdsAsync(id, ct);
        return ToActionResult(result);
    }

    [HttpPut("{id:guid}/users")]
    [HasPermission(Permissions.System.UsersManage)]
    public async Task<IActionResult> SetBranchUsers(
        Guid id,
        [FromBody] SetBranchUsersRequestDto request,
        CancellationToken ct = default)
    {
        var result = await _branchService.SetBranchUsersAsync(id, request?.UserIds ?? new List<Guid>(), ct);
        return ToActionResult(result);
    }

    [HttpPut("{id:guid}/warehouses")]
    [HasPermission(Permissions.System.SettingsManage)]
    public async Task<IActionResult> SetBranchWarehouses(
        Guid id,
        [FromBody] SetBranchWarehousesRequestDto request,
        CancellationToken ct = default)
    {
        var result = await _branchService.SetBranchWarehousesAsync(id, request?.WarehouseIds ?? new List<Guid>(), ct);
        return ToActionResult(result);
    }

    /// <summary>
    /// PUT /api/branches/{id}/payment-accounts
    /// Sets the treasury account that receives card, bank transfer, Zain Cash and Qi Card payments
    /// in this branch. A null value clears it, and sales with that method are then rejected here.
    /// </summary>
    [HttpPut("{id:guid}/payment-accounts")]
    [HasPermission(Permissions.System.SettingsManage)]
    public async Task<IActionResult> SetBranchPaymentAccounts(
        Guid id,
        [FromBody] SetBranchPaymentAccountsRequestDto request,
        CancellationToken ct = default)
    {
        var result = await _branchService.SetBranchPaymentAccountsAsync(id, request, ct);
        return ToActionResult(result);
    }

    private IActionResult ToActionResult<T>(BranchServiceResult<T> result)
    {
        if (result.Success)
        {
            return StatusCode(result.HttpStatusCode, ApiResponse<T>.Ok(result.Data!));
        }

        return StatusCode(result.HttpStatusCode, new
        {
            success = false,
            errorCode = result.ErrorCode ?? "ERR_UNKNOWN",
            domain = result.Domain ?? "BRANCH",
            metadata = result.Metadata
        });
    }
}
