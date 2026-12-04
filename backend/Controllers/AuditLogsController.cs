using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;

namespace ERP.Warehouse.Api.Controllers;

public sealed record AuditLogItemDto(
    Guid Id,
    Guid? TenantId,
    string UserId,
    string UserName,
    string ActionType,
    string EntityName,
    string EntityId,
    string? OldValuesJson,
    string? NewValuesJson,
    string? IpAddress,
    DateTimeOffset CreatedAt,
    string? EntityDisplayCode = null,
    string? EmployeeFullName = null,
    string? EmployeeEmail = null,
    string? EmployeeRole = null
);

public sealed record AuditLogPageDto(
    List<AuditLogItemDto> Items,
    int TotalCount,
    int Page,
    int PageSize,
    int TotalPages,
    List<string> AvailableUsers,
    List<string> AvailableActionTypes
);

[Authorize]
[RequiresPlanFeature(PlanFeatureKeys.AuditLog)]
[ApiController]
[Route("api/audit-logs")]
[Route("api/v1/audit-logs")]
public class AuditLogsController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly ITenantProvider _tenantProvider;

    public AuditLogsController(AppDbContext context, ITenantProvider tenantProvider)
    {
        _context = context;
        _tenantProvider = tenantProvider;
    }

    private bool IsOwnerOrAdmin()
    {
        var role = User.FindFirst(ClaimTypes.Role)?.Value ?? User.FindFirst("role")?.Value;
        if (string.Equals(role, nameof(UserRole.SuperAdmin), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(role, nameof(UserRole.PlatformSuperAdmin), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(role, nameof(UserRole.BranchManager), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(role, "Admin", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(role, "Owner", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var perms = User.FindAll("permissions")
            .Select(c => c.Value)
            .Concat(User.FindAll("permission").Select(c => c.Value))
            .Concat(User.FindAll("Permission").Select(c => c.Value));

        return perms.Any(p =>
            string.Equals(p, Permissions.System.AuditLogView, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(p, "settings.audit", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(p, "*", StringComparison.OrdinalIgnoreCase));
    }

    [HttpGet]
    public async Task<ActionResult<ApiResponse<AuditLogPageDto>>> GetAuditLogs(
        [FromQuery] string? userId = null,
        [FromQuery] string? actionType = null,
        [FromQuery] string? entityName = null,
        [FromQuery] string? module = null,
        [FromQuery] string? search = null,
        [FromQuery] DateTimeOffset? dateFrom = null,
        [FromQuery] DateTimeOffset? dateTo = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        CancellationToken ct = default)
    {
        if (!IsOwnerOrAdmin())
        {
            return StatusCode(403, ApiResponse<AuditLogPageDto>.Fail("ERR_FORBIDDEN_ACTION", "AUDIT"));
        }

        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var tenantId = _tenantProvider.CurrentTenantId ?? _context.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            var tenantSlug = _tenantProvider.CurrentTenantSlug
                ?? User.FindFirst("tenant_slug")?.Value;

            if (!string.IsNullOrWhiteSpace(tenantSlug))
            {
                var slugLower = tenantSlug.Trim().ToLowerInvariant();
                var dbTenantId = await _context.Tenants
                    .AsNoTracking()
                    .Where(t => t.Slug.ToLower() == slugLower)
                    .Select(t => (Guid?)t.Id)
                    .FirstOrDefaultAsync(ct);
                if (dbTenantId.HasValue && dbTenantId.Value != Guid.Empty)
                {
                    tenantId = dbTenantId;
                }
            }
        }

        var baseQuery = _context.AuditLogs
            .AsNoTracking()
            .Where(al => !tenantId.HasValue || al.TenantId == tenantId.Value);

        var availableUsers = await baseQuery
            .Select(al => al.Username ?? al.UserId)
            .Where(u => u != null && u != "")
            .Distinct()
            .OrderBy(u => u)
            .Take(100)
            .ToListAsync(ct);

        var availableActionTypes = await baseQuery
            .Select(al => al.Action)
            .Where(a => a != null && a != "")
            .Distinct()
            .OrderBy(a => a)
            .ToListAsync(ct);

        var query = baseQuery;

        if (!string.IsNullOrWhiteSpace(userId))
        {
            var uTerm = userId.Trim().ToLower();
            query = query.Where(al =>
                al.UserId.ToLower().Contains(uTerm) ||
                (al.Username != null && al.Username.ToLower().Contains(uTerm)));
        }

        if (!string.IsNullOrWhiteSpace(actionType) && !string.Equals(actionType, "ALL", StringComparison.OrdinalIgnoreCase))
        {
            var act = actionType.Trim().ToUpperInvariant();
            query = query.Where(al => al.Action.ToUpper() == act);
        }

        if (!string.IsNullOrWhiteSpace(entityName) && !string.Equals(entityName, "ALL", StringComparison.OrdinalIgnoreCase))
        {
            var ent = entityName.Trim().ToLower();
            query = query.Where(al => al.EntityName.ToLower() == ent);
        }

        if (!string.IsNullOrWhiteSpace(module) && !string.Equals(module, "ALL", StringComparison.OrdinalIgnoreCase))
        {
            var moduleEntities = module.Trim().ToLowerInvariant() switch
            {
                "sales" => new[]
                {
                    "sales_invoices", "salesinvoice", "sales_invoice_items", "sales_quotations", "sales_returns",
                    "rma_return_requests", "installment_contracts", "customers", "customer",
                    "loyalty_settings", "loyalty_rewards", "loyalty_redemption_vouchers",
                    "loyalty_notifications", "pos_shifts", "cashier_shifts", "price_lists",
                    "delivery_shipments", "driver_cod_settlements"
                },
                "purchases" => new[] { "purchase_bills", "purchase_returns", "suppliers", "goods_receipt_orders" },
                "treasury" => new[] { "cash_boxes", "treasury_transactions", "expense_vouchers", "expense_categories", "recurring_expenses", "partners" },
                "inventory" => new[]
                {
                    "warehouse_stock", "stock_movements", "stock_transfers", "stock_counts",
                    "products", "categories", "product_bundles", "opening_balance_batches",
                    "warehousefloorlayout", "warehousefloorbinallocation", "product_serials",
                    "warehouses", "product_quantity_tiers", "product_bundle_items",
                    "defective_items", "warehouse_dispatch_orders"
                },
                "staff" => new[] { "users", "staff_users", "employees", "employee_financial_transactions" },
                "system" => new[]
                {
                    "tenants", "tenant", "tenant_support_tokens", "branches",
                    "settings", "audit_logs", "privacy_settings", "shift_configurations"
                },
                _ => Array.Empty<string>()
            };
            if (moduleEntities.Length > 0)
            {
                query = query.Where(al => moduleEntities.Contains(al.EntityName.ToLower()));
            }
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = DigitNormalizer.ToLatinDigits(search).Trim().ToLower();
            query = query.Where(al =>
                al.EntityId.ToLower().Contains(s) ||
                al.EntityName.ToLower().Contains(s) ||
                al.Action.ToLower().Contains(s) ||
                al.UserId.ToLower().Contains(s) ||
                (al.Username != null && al.Username.ToLower().Contains(s)) ||
                (al.OldValues != null && al.OldValues.ToLower().Contains(s)) ||
                (al.NewValues != null && al.NewValues.ToLower().Contains(s)));
        }

        if (dateFrom.HasValue)
        {
            var utcFrom = new DateTimeOffset(dateFrom.Value.Date, TimeSpan.Zero);
            query = query.Where(al => al.Timestamp >= utcFrom);
        }

        if (dateTo.HasValue)
        {
            var utcToExclusive = new DateTimeOffset(dateTo.Value.Date.AddDays(1), TimeSpan.Zero);
            query = query.Where(al => al.Timestamp < utcToExclusive);
        }

        var totalCount = await query.CountAsync(ct);
        var totalPages = Math.Max(1, (int)Math.Ceiling((double)totalCount / pageSize));

        var rawItems = await query
            .OrderByDescending(al => al.Timestamp)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var items = await EnrichAuditItemsAsync(rawItems, tenantId, ct);

        var pageDto = new AuditLogPageDto(
            Items: items,
            TotalCount: totalCount,
            Page: page,
            PageSize: pageSize,
            TotalPages: totalPages,
            AvailableUsers: availableUsers!,
            AvailableActionTypes: availableActionTypes);

        return Ok(ApiResponse<AuditLogPageDto>.Ok(pageDto));
    }

    private async Task<List<AuditLogItemDto>> EnrichAuditItemsAsync(
        List<AuditLog> rawItems,
        Guid? tenantId,
        CancellationToken ct)
    {
        if (rawItems.Count == 0) return new List<AuditLogItemDto>();

        var userTokens = rawItems
            .SelectMany(i => new[] { i.UserId, i.Username })
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var userGuids = userTokens
            .Select(s => Guid.TryParse(s, out var g) ? (Guid?)g : null)
            .Where(g => g.HasValue)
            .Select(g => g!.Value)
            .ToList();

        var userNamesLower = userTokens
            .SelectMany(u =>
            {
                var lower = u.ToLowerInvariant();
                var atIdx = lower.IndexOf('@');
                return atIdx > 0 ? new[] { lower, lower[..atIdx] } : new[] { lower };
            })
            .Distinct()
            .ToList();

        var users = await _context.Users
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(u => (!tenantId.HasValue || u.TenantId == tenantId.Value) &&
                        (userGuids.Contains(u.Id) || userNamesLower.Contains(u.Username.ToLower())))
            .Select(u => new { u.Id, u.Username, u.FullName, u.Email, Role = u.Role.ToString() })
            .ToListAsync(ct);

        static List<Guid> CollectGuids(IEnumerable<AuditLog> rows, params string[] entityNames)
        {
            var set = entityNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
            return rows
                .Where(r => set.Contains(r.EntityName) && Guid.TryParse(r.EntityId, out _))
                .Select(r => Guid.Parse(r.EntityId))
                .Distinct()
                .ToList();
        }

        var purchaseIds = CollectGuids(rawItems, "purchase_bills");
        var purchaseMap = purchaseIds.Count > 0
            ? await _context.PurchaseBills.IgnoreQueryFilters().AsNoTracking()
                .Where(pb => purchaseIds.Contains(pb.Id) && (!tenantId.HasValue || pb.TenantId == tenantId.Value))
                .ToDictionaryAsync(pb => pb.Id, pb => pb.BillNumber, ct)
            : new Dictionary<Guid, string>();

        var cashBoxIds = CollectGuids(rawItems, "cash_boxes");
        var cashBoxMap = cashBoxIds.Count > 0
            ? await _context.CashBoxes.IgnoreQueryFilters().AsNoTracking()
                .Where(cb => cashBoxIds.Contains(cb.Id) && (!tenantId.HasValue || cb.TenantId == tenantId.Value))
                .ToDictionaryAsync(cb => cb.Id, cb => string.IsNullOrWhiteSpace(cb.Code) ? cb.Name : $"{cb.Code} • {cb.Name}", ct)
            : new Dictionary<Guid, string>();

        var warehouseIds = CollectGuids(rawItems, "warehouses", "WarehouseFloorLayout");
        var warehouseMap = warehouseIds.Count > 0
            ? await _context.Warehouses.IgnoreQueryFilters().AsNoTracking()
                .Where(w => warehouseIds.Contains(w.Id) && (!tenantId.HasValue || w.TenantId == tenantId.Value))
                .ToDictionaryAsync(w => w.Id, w => w.Name, ct)
            : new Dictionary<Guid, string>();

        var productIds = CollectGuids(rawItems, "products", "WarehouseFloorBinAllocation");
        var productMap = productIds.Count > 0
            ? await _context.Products.IgnoreQueryFilters().AsNoTracking()
                .Where(p => productIds.Contains(p.Id) && (!tenantId.HasValue || p.TenantId == tenantId.Value))
                .ToDictionaryAsync(p => p.Id, p => string.IsNullOrWhiteSpace(p.Sku) ? p.Name : $"{p.Sku} • {p.Name}", ct)
            : new Dictionary<Guid, string>();

        var saleIds = CollectGuids(rawItems, "sales_invoices");
        var saleMap = saleIds.Count > 0
            ? await _context.SalesInvoices.IgnoreQueryFilters().AsNoTracking()
                .Where(si => saleIds.Contains(si.Id) && (!tenantId.HasValue || si.TenantId == tenantId.Value))
                .ToDictionaryAsync(si => si.Id, si => si.InvoiceNumber, ct)
            : new Dictionary<Guid, string>();

        var supplierIds = CollectGuids(rawItems, "suppliers");
        var supplierMap = supplierIds.Count > 0
            ? await _context.Suppliers.IgnoreQueryFilters().AsNoTracking()
                .Where(s => supplierIds.Contains(s.Id) && (!tenantId.HasValue || s.TenantId == tenantId.Value))
                .ToDictionaryAsync(s => s.Id, s => s.CompanyName, ct)
            : new Dictionary<Guid, string>();

        var voucherIds = CollectGuids(rawItems, "expense_vouchers");
        var voucherMap = voucherIds.Count > 0
            ? await _context.ExpenseVouchers.IgnoreQueryFilters().AsNoTracking()
                .Where(v => voucherIds.Contains(v.Id) && (!tenantId.HasValue || v.TenantId == tenantId.Value))
                .ToDictionaryAsync(v => v.Id, v => v.VoucherNumber, ct)
            : new Dictionary<Guid, string>();

        var defectiveIds = CollectGuids(rawItems, "defective_items");
        var defectiveMap = defectiveIds.Count > 0
            ? await _context.DefectiveItems.IgnoreQueryFilters().AsNoTracking()
                .Where(d => defectiveIds.Contains(d.Id) && (!tenantId.HasValue || d.TenantId == tenantId.Value))
                .ToDictionaryAsync(d => d.Id, d => string.IsNullOrWhiteSpace(d.Sku) ? d.ProductName : $"{d.Sku} • {d.ProductName}", ct)
            : new Dictionary<Guid, string>();

        var rmaIds = CollectGuids(rawItems, "rma_return_requests", "sales_returns");
        var rmaMap = rmaIds.Count > 0
            ? await _context.RmaReturnRequests.IgnoreQueryFilters().AsNoTracking()
                .Where(r => rmaIds.Contains(r.Id) && (!tenantId.HasValue || r.TenantId == tenantId.Value))
                .ToDictionaryAsync(r => r.Id, r => string.IsNullOrWhiteSpace(r.ProductName) ? r.RmaNumber : $"{r.RmaNumber} • {r.ProductName}", ct)
            : new Dictionary<Guid, string>();

        var customerIds = CollectGuids(rawItems, "customers", "customer");
        var customerMap = customerIds.Count > 0
            ? await _context.Customers.IgnoreQueryFilters().AsNoTracking()
                .Where(c => customerIds.Contains(c.Id) && (!tenantId.HasValue || c.TenantId == tenantId.Value))
                .ToDictionaryAsync(c => c.Id, c => c.Name, ct)
            : new Dictionary<Guid, string>();

        var partnerIds = CollectGuids(rawItems, "partners");
        var partnerMap = partnerIds.Count > 0
            ? await _context.Partners.IgnoreQueryFilters().AsNoTracking()
                .Where(p => partnerIds.Contains(p.Id) && (!tenantId.HasValue || p.TenantId == tenantId.Value))
                .ToDictionaryAsync(p => p.Id, p => p.Name, ct)
            : new Dictionary<Guid, string>();

        var installmentIds = CollectGuids(rawItems, "installment_contracts");
        var installmentMap = installmentIds.Count > 0
            ? await _context.InstallmentContracts.IgnoreQueryFilters().AsNoTracking()
                .Where(ic => installmentIds.Contains(ic.Id) && (!tenantId.HasValue || ic.TenantId == tenantId.Value))
                .ToDictionaryAsync(ic => ic.Id, ic => string.IsNullOrWhiteSpace(ic.CustomerName) ? ic.ContractNumber : $"{ic.ContractNumber} • {ic.CustomerName}", ct)
            : new Dictionary<Guid, string>();

        var serialIds = CollectGuids(rawItems, "product_serials");
        var serialMap = serialIds.Count > 0
            ? await _context.ProductSerials.IgnoreQueryFilters().AsNoTracking()
                .Where(ps => serialIds.Contains(ps.Id) && (!tenantId.HasValue || ps.TenantId == tenantId.Value))
                .ToDictionaryAsync(ps => ps.Id, ps => ps.SerialNumber, ct)
            : new Dictionary<Guid, string>();

        var rewardIds = CollectGuids(rawItems, "loyalty_rewards");
        var rewardMap = rewardIds.Count > 0
            ? await _context.LoyaltyRewards.IgnoreQueryFilters().AsNoTracking()
                .Where(lr => rewardIds.Contains(lr.Id) && (!tenantId.HasValue || lr.TenantId == tenantId.Value))
                .ToDictionaryAsync(lr => lr.Id, lr => lr.Title, ct)
            : new Dictionary<Guid, string>();

        var rewardVoucherIds = CollectGuids(rawItems, "loyalty_redemption_vouchers");
        var rewardVoucherMap = rewardVoucherIds.Count > 0
            ? await _context.LoyaltyRedemptionVouchers.IgnoreQueryFilters().AsNoTracking()
                .Where(rv => rewardVoucherIds.Contains(rv.Id) && (!tenantId.HasValue || rv.TenantId == tenantId.Value))
                .ToDictionaryAsync(rv => rv.Id, rv => rv.VoucherCode, ct)
            : new Dictionary<Guid, string>();

        var targetEmployeeIds = CollectGuids(rawItems, "users", "staff_users", "employees", "employee_financial_transactions");
        var employeeTargetMap = targetEmployeeIds.Count > 0
            ? await _context.Users.IgnoreQueryFilters().AsNoTracking()
                .Where(u => targetEmployeeIds.Contains(u.Id) && (!tenantId.HasValue || u.TenantId == tenantId.Value))
                .ToDictionaryAsync(u => u.Id, u => u.FullName, ct)
            : new Dictionary<Guid, string>();

        var tenantIds = CollectGuids(rawItems, "tenant", "tenants");
        var tenantMap = tenantIds.Count > 0
            ? await _context.Tenants.AsNoTracking()
                .Where(t => tenantIds.Contains(t.Id) && (!tenantId.HasValue || t.Id == tenantId.Value))
                .ToDictionaryAsync(t => t.Id, t => string.IsNullOrWhiteSpace(t.Slug) ? t.Name : $"{t.Name} ({t.Slug})", ct)
            : new Dictionary<Guid, string>();

        var branchIds = CollectGuids(rawItems, "branches");
        var branchMap = branchIds.Count > 0
            ? await _context.Branches.IgnoreQueryFilters().AsNoTracking()
                .Where(b => branchIds.Contains(b.Id) && (!tenantId.HasValue || b.TenantId == tenantId.Value))
                .ToDictionaryAsync(b => b.Id, b => b.Name, ct)
            : new Dictionary<Guid, string>();

        return rawItems.Select(al =>
        {
            var matchedUser = users.FirstOrDefault(u =>
            {
                var uLower = u.Username.ToLowerInvariant();
                var actorUserLower = al.UserId?.Trim().ToLowerInvariant() ?? string.Empty;
                var actorNameLower = al.Username?.Trim().ToLowerInvariant() ?? string.Empty;
                var actorUserPrefix = actorUserLower.Contains('@') ? actorUserLower[..actorUserLower.IndexOf('@')] : actorUserLower;
                var actorNamePrefix = actorNameLower.Contains('@') ? actorNameLower[..actorNameLower.IndexOf('@')] : actorNameLower;
                return string.Equals(u.Id.ToString(), al.UserId, StringComparison.OrdinalIgnoreCase)
                    || uLower == actorNameLower
                    || uLower == actorUserLower
                    || uLower == actorNamePrefix
                    || uLower == actorUserPrefix;
            });

            string? displayCode = null;
            if (Guid.TryParse(al.EntityId, out var entityGuid))
            {
                if (purchaseMap.TryGetValue(entityGuid, out var billNo)) displayCode = billNo;
                else if (cashBoxMap.TryGetValue(entityGuid, out var boxLabel)) displayCode = boxLabel;
                else if (warehouseMap.TryGetValue(entityGuid, out var whName)) displayCode = whName;
                else if (productMap.TryGetValue(entityGuid, out var prodLabel)) displayCode = prodLabel;
                else if (saleMap.TryGetValue(entityGuid, out var invNo)) displayCode = invNo;
                else if (supplierMap.TryGetValue(entityGuid, out var supName)) displayCode = supName;
                else if (voucherMap.TryGetValue(entityGuid, out var vNo)) displayCode = vNo;
                else if (defectiveMap.TryGetValue(entityGuid, out var defLabel)) displayCode = defLabel;
                else if (rmaMap.TryGetValue(entityGuid, out var rmaLabel)) displayCode = rmaLabel;
                else if (customerMap.TryGetValue(entityGuid, out var custName)) displayCode = custName;
                else if (partnerMap.TryGetValue(entityGuid, out var partnerName)) displayCode = partnerName;
                else if (installmentMap.TryGetValue(entityGuid, out var instLabel)) displayCode = instLabel;
                else if (serialMap.TryGetValue(entityGuid, out var serialNo)) displayCode = serialNo;
                else if (rewardMap.TryGetValue(entityGuid, out var rewardTitle)) displayCode = rewardTitle;
                else if (rewardVoucherMap.TryGetValue(entityGuid, out var voucherCode)) displayCode = voucherCode;
                else if (employeeTargetMap.TryGetValue(entityGuid, out var empName)) displayCode = empName;
                else if (tenantMap.TryGetValue(entityGuid, out var tenantLabel)) displayCode = tenantLabel;
                else if (branchMap.TryGetValue(entityGuid, out var branchName)) displayCode = branchName;
            }

            return new AuditLogItemDto(
                Id: al.Id,
                TenantId: al.TenantId,
                UserId: al.UserId,
                UserName: al.Username ?? al.UserId,
                ActionType: al.Action,
                EntityName: al.EntityName,
                EntityId: al.EntityId,
                OldValuesJson: al.OldValues,
                NewValuesJson: al.NewValues,
                IpAddress: al.IpAddress,
                CreatedAt: al.Timestamp,
                EntityDisplayCode: displayCode,
                EmployeeFullName: matchedUser?.FullName,
                EmployeeEmail: matchedUser?.Email,
                EmployeeRole: matchedUser?.Role
            );
        }).ToList();
    }
}
