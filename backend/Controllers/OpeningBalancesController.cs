using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;

namespace ERP.Warehouse.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/inventory/opening-balances")]
[HasPermission(Permissions.Inventory.OpeningBalanceManage)]
public class OpeningBalancesController : ControllerBase
{
    private readonly IOpeningBalanceService _openingBalanceService;
    private readonly ITenantProvider _tenantProvider;

    public OpeningBalancesController(
        IOpeningBalanceService openingBalanceService,
        ITenantProvider tenantProvider)
    {
        _openingBalanceService = openingBalanceService;
        _tenantProvider = tenantProvider;
    }

    private (bool Allowed, Guid? TenantId, Guid? ActorUserId, string ActorName) ResolveAuthorizedContext()
    {
        var roleClaim = User.FindFirst(ClaimTypes.Role)?.Value ?? User.FindFirst("role")?.Value;
        if (!IsRoleEligibleForOpeningBalance(roleClaim, User.FindAll("permissions").Select(c => c.Value)
                .Concat(User.FindAll("permission").Select(c => c.Value))))
        {
            return (false, null, null, string.Empty);
        }

        var tenantClaim = User.FindFirst("tenant_id")?.Value;
        Guid? tenantId = Guid.TryParse(tenantClaim, out var parsedTenant)
            ? parsedTenant
            : _tenantProvider.CurrentTenantId;

        var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? User.FindFirst("sub")?.Value;
        Guid? actorUserId = Guid.TryParse(userIdClaim, out var parsedUser) ? parsedUser : null;
        var actorName = User.Identity?.Name ?? User.FindFirst("username")?.Value ?? "System";

        return (true, tenantId, actorUserId, actorName);
    }

    /// <summary>
    /// Enforces Owner/Admin-only restriction for Opening Balance operations.
    /// Storekeeper, Cashier, Sales, and BranchManager are unconditionally denied even if misconfigured;
    /// Accountant is permitted only if explicitly granted Permissions.Inventory.OpeningBalanceManage.
    /// </summary>
    public static bool IsRoleEligibleForOpeningBalance(string? roleName, IEnumerable<string> permissions)
    {
        var role = (roleName ?? string.Empty).Trim().ToLowerInvariant();
        if (role is "superadmin" or "platformsuperadmin" or "owner" or "admin")
        {
            return true;
        }

        if (role is "storekeeper" or "cashier" or "sales" or "branchmanager")
        {
            return false;
        }

        if (role == "accountant")
        {
            return permissions.Any(p => string.Equals(p, Permissions.Inventory.OpeningBalanceManage, StringComparison.OrdinalIgnoreCase));
        }

        return false;
    }

    private IActionResult ForbiddenResponse() => StatusCode(StatusCodes.Status403Forbidden, new
    {
        success = false,
        errorCode = "ERR_FORBIDDEN_PERMISSION_DENIED",
        domain = "SECURITY"
    });

    [HttpGet]
    public async Task<IActionResult> GetBatches(
        [FromQuery] Guid? warehouseId = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        CancellationToken ct = default)
    {
        var ctx = ResolveAuthorizedContext();
        if (!ctx.Allowed) return ForbiddenResponse();
        if (!ctx.TenantId.HasValue || ctx.TenantId.Value == Guid.Empty)
        {
            return BadRequest(new { success = false, errorCode = "ERR_TENANT_REQUIRED", domain = "TENANCY" });
        }

        var summary = await _openingBalanceService.GetBatchesAsync(ctx.TenantId.Value, warehouseId, page, pageSize, ct);
        return Ok(new { success = true, data = summary });
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetBatchById(Guid id, CancellationToken ct = default)
    {
        var ctx = ResolveAuthorizedContext();
        if (!ctx.Allowed) return ForbiddenResponse();
        if (!ctx.TenantId.HasValue || ctx.TenantId.Value == Guid.Empty)
        {
            return BadRequest(new { success = false, errorCode = "ERR_TENANT_REQUIRED", domain = "TENANCY" });
        }

        var batch = await _openingBalanceService.GetBatchByIdAsync(ctx.TenantId.Value, id, ct);
        if (batch == null)
        {
            return NotFound(new { success = false, errorCode = "ERR_OPENING_BALANCE_NOT_FOUND", domain = "INVENTORY" });
        }

        return Ok(new { success = true, data = batch });
    }

    [HttpPost]
    public async Task<IActionResult> CreateManualBatch(
        [FromBody] CreateOpeningBalanceBatchRequest request,
        CancellationToken ct = default)
    {
        var ctx = ResolveAuthorizedContext();
        if (!ctx.Allowed) return ForbiddenResponse();
        if (!ctx.TenantId.HasValue || ctx.TenantId.Value == Guid.Empty)
        {
            return BadRequest(new { success = false, errorCode = "ERR_TENANT_REQUIRED", domain = "TENANCY" });
        }

        try
        {
            var created = await _openingBalanceService.CreateManualBatchAsync(
                ctx.TenantId.Value,
                ctx.ActorUserId,
                ctx.ActorName,
                request,
                ct);

            return StatusCode(StatusCodes.Status201Created, new { success = true, data = created });
        }
        catch (OpeningBalanceDomainException ex)
        {
            return StatusCode(ex.HttpStatusCode, new
            {
                success = false,
                errorCode = ex.ErrorCode,
                domain = "INVENTORY",
                details = ex.Details
            });
        }
    }

    [HttpGet("import-template")]
    public IActionResult DownloadImportTemplate([FromQuery] string format = "xlsx")
    {
        var ctx = ResolveAuthorizedContext();
        if (!ctx.Allowed) return ForbiddenResponse();

        if (string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase))
        {
            var csvBytes = _openingBalanceService.GenerateTemplateCsv();
            return File(csvBytes, "text/csv; charset=utf-8", "zilox-opening-balance-template.csv");
        }

        var xlsxBytes = _openingBalanceService.GenerateTemplateXlsx();
        return File(
            xlsxBytes,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            "zilox-opening-balance-template.xlsx");
    }

    [HttpPost("import-excel")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    public async Task<IActionResult> ImportExcel(
        [FromForm] Guid warehouseId,
        [FromForm] IFormFile? file,
        [FromQuery] bool dryRun = false,
        [FromForm] DateTime? effectiveDate = null,
        [FromForm] string? notes = null,
        [FromForm] string? columnMappingJson = null,
        CancellationToken ct = default)
    {
        var ctx = ResolveAuthorizedContext();
        if (!ctx.Allowed) return ForbiddenResponse();
        if (!ctx.TenantId.HasValue || ctx.TenantId.Value == Guid.Empty)
        {
            return BadRequest(new { success = false, errorCode = "ERR_TENANT_REQUIRED", domain = "TENANCY" });
        }

        Dictionary<int, string>? columnOverrides = null;
        if (!string.IsNullOrWhiteSpace(columnMappingJson))
        {
            try
            {
                var parsed = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(columnMappingJson);
                if (parsed != null)
                {
                    columnOverrides = new Dictionary<int, string>();
                    foreach (var kv in parsed)
                    {
                        if (int.TryParse(kv.Key, out var colIdx) && colIdx >= 0 && !string.IsNullOrWhiteSpace(kv.Value))
                        {
                            columnOverrides[colIdx] = kv.Value.Trim();
                        }
                    }
                }
            }
            catch
            {
                return BadRequest(new { success = false, errorCode = "ERR_INVALID_PAYLOAD", domain = "INVENTORY" });
            }
        }

        try
        {
            var result = await _openingBalanceService.ImportExcelAsync(
                ctx.TenantId.Value,
                ctx.ActorUserId,
                ctx.ActorName,
                warehouseId,
                file,
                dryRun,
                effectiveDate,
                notes,
                columnOverrides,
                ct);

            return Ok(new { success = true, data = result });
        }
        catch (OpeningBalanceDomainException ex)
        {
            return StatusCode(ex.HttpStatusCode, new
            {
                success = false,
                errorCode = ex.ErrorCode,
                domain = "INVENTORY",
                details = ex.Details
            });
        }
    }
}
