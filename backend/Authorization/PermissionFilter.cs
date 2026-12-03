using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using ERP.Warehouse.Api.Models;

namespace ERP.Warehouse.Api.Authorization;

/// <summary>
/// Custom Authorization Filter that enforces Granular Permission-Based Access Control (PBAC).
/// Checks token claims for the required permission and returns structured 403 Forbidden on failure.
/// </summary>
public class PermissionAuthorizationFilter : IAsyncAuthorizationFilter
{
    private readonly string _requiredPermission;

    public PermissionAuthorizationFilter(string requiredPermission)
    {
        _requiredPermission = requiredPermission;
    }

    public Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var user = context.HttpContext.User;

        // 1. Check if user is authenticated
        if (user?.Identity == null || !user.Identity.IsAuthenticated)
        {
            context.Result = new ObjectResult(new
            {
                success = false,
                errorCode = "ERR_UNAUTHORIZED",
                message = "Authentication required to access this endpoint.",
                domain = "SECURITY",
                timestamp = DateTime.UtcNow
            })
            {
                StatusCode = StatusCodes.Status401Unauthorized
            };
            return Task.CompletedTask;
        }

        // 2. PlatformSuperAdmin and SuperAdmin bypass all granular permission restrictions
        var userRole = user.FindFirst(ClaimTypes.Role)?.Value 
            ?? user.FindFirst("role")?.Value;

        if (string.Equals(userRole, nameof(UserRole.SuperAdmin), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(userRole, nameof(UserRole.PlatformSuperAdmin), StringComparison.OrdinalIgnoreCase))
        {
            return Task.CompletedTask;
        }

        // 3. Inspect user claims for the required permission
        // Permissions are injected as multiple "permissions" claims or a single combined claim
        var userPermissions = user.FindAll("permissions")
            .Select(c => c.Value)
            .Concat(user.FindAll("permission").Select(c => c.Value))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Check exact match, wildcard, or common aliases
        var hasAccess = userPermissions.Contains(_requiredPermission) ||
                        userPermissions.Contains("*") ||
                        userPermissions.Contains("all");

        // Supporting legacy alias cross-checks
        if (!hasAccess)
        {
            hasAccess = CheckPermissionAliases(_requiredPermission, userPermissions);
        }

        if (!hasAccess)
        {
            context.Result = new ObjectResult(new
            {
                success = false,
                errorCode = "ERR_FORBIDDEN_PERMISSION_DENIED",
                message = "Access denied. Missing required permission.",
                domain = "SECURITY",
                @params = new Dictionary<string, object>
                {
                    ["requiredPermission"] = _requiredPermission,
                    ["userRole"] = userRole ?? "Unknown"
                },
                timestamp = DateTime.UtcNow
            })
            {
                StatusCode = StatusCodes.Status403Forbidden
            };
        }

        return Task.CompletedTask;
    }

    private static bool CheckPermissionAliases(string required, HashSet<string> userPerms)
    {
        // Support cross-version legacy and simplified keys
        return required switch
        {
            "pos.terminal.access" => userPerms.Contains("Permissions.Pos.Terminal.Access") || userPerms.Contains("pos.terminal"),
            "pos.shifts.manage" => userPerms.Contains("shifts.manage") || userPerms.Contains("Permissions.Shifts.Manage") || userPerms.Contains("Permissions.POS.ShiftsManage"),
            "system.settings.manage" => userPerms.Contains("settings.manage") || userPerms.Contains("Permissions.System.SettingsManage"),
            "inventory.items.view" => userPerms.Contains("inventory.view") || userPerms.Contains("Permissions.Inventory.View"),
            "inventory.items.create" or "inventory.items.edit" => userPerms.Contains("inventory.manage") || userPerms.Contains("Permissions.Inventory.Manage"),
            "inventory.items.delete" => userPerms.Contains("inventory.manage") || userPerms.Contains("Permissions.Inventory.Manage"),
            "inventory.cost_price.view" => userPerms.Contains("Permissions.Inventory.CostPrice.View"),
            "inventory.stock.adjust" => userPerms.Contains("Permissions.Inventory.StockAdjust"),
            "inventory.categories.manage" => userPerms.Contains("Permissions.Inventory.CategoriesManage"),
            "inventory.transfers.manage" => userPerms.Contains("transfers.manage") || userPerms.Contains("Permissions.Transfers.Manage"),
            "inventory.stock_counts.manage" => userPerms.Contains("stock_counts.manage") || userPerms.Contains("Permissions.StockCounts.Manage"),
            "sales.invoices.view" or "sales.invoices.create" => userPerms.Contains("invoices.manage") || userPerms.Contains("Permissions.Invoices.Manage"),
            "sales.returns.manage" => userPerms.Contains("returns.manage") || userPerms.Contains("Permissions.Returns.Manage"),
            "sales.customers.manage" => userPerms.Contains("customers.manage") || userPerms.Contains("Permissions.Customers.Manage"),
            "sales.quotations.view" => userPerms.Contains("quotations.manage") || userPerms.Contains("sales.quotations.create"),
            "sales.quotations.create" or "sales.quotations.edit" or "sales.quotations.approve" or "sales.quotations.convert" => userPerms.Contains("quotations.manage"),
            "sales.pricelists.view" or "sales.pricelists.manage" => userPerms.Contains("pricelists.manage"),
            "purchases.bills.view" or "purchases.bills.create" => userPerms.Contains("purchases.manage") || userPerms.Contains("Permissions.Purchases.Manage"),
            "purchases.returns.view" or "purchases.returns.create" or "purchases.returns.edit" or "purchases.returns.approve" => userPerms.Contains("purchases.returns") || userPerms.Contains("purchases.manage"),
            "inventory.serials.view" or "inventory.serials.manage" => userPerms.Contains("serials.manage"),
            "delivery.orders.view_assigned" => userPerms.Contains("delivery.orders.view_all") || userPerms.Contains("logistics.dispatch"),
            "delivery.orders.view_all" => userPerms.Contains("logistics.dispatch"),
            "inventory.warehouses.manage" => userPerms.Contains("inventory.manage"),
            "inventory.receiving.manage" => userPerms.Contains("inventory.manage") || userPerms.Contains("Permissions.Inventory.ReceivingManage"),
            "treasury.accounts.view" => userPerms.Contains("finance.ledger") || userPerms.Contains("Permissions.Finance.Ledger"),
            "treasury.expenses.view" => userPerms.Contains("expenses.manage") || userPerms.Contains("treasury.expenses.create") || userPerms.Contains("finance.ledger"),
            "treasury.expenses.create" or "treasury.expenses.edit" or "treasury.expenses.approve" => userPerms.Contains("expenses.manage") || userPerms.Contains("finance.ledger"),
            "treasury.partners.manage" => userPerms.Contains("finance.partners.manage") || userPerms.Contains("partners.manage"),
            "system.dashboard.view" => userPerms.Contains("dashboard.view") || userPerms.Contains("Permissions.Dashboard.View"),
            "system.audit.view" => userPerms.Contains("settings.audit") || userPerms.Contains("Permissions.Settings.Audit"),
            _ => false
        };
    }
}
