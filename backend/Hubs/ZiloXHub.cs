using System.Security.Claims;
using ERP.Warehouse.Api.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace ERP.Warehouse.Api.Hubs;

[Authorize]
public sealed class ZiloXHub : Hub
{
    public const string ClientEventMethod = "ZiloxRealtimeEvent";

    public static string TenantGroup(Guid tenantId) => $"tenant:{tenantId}";

    private readonly ILogger<ZiloXHub> _logger;

    public ZiloXHub(ILogger<ZiloXHub> logger)
    {
        _logger = logger;
    }

    public override async Task OnConnectedAsync()
    {
        var rawTenant = Context.User?.FindFirst("tenant_id")?.Value
            ?? Context.User?.FindFirst("TenantId")?.Value;

        if (Guid.TryParse(rawTenant, out var tenantId) && tenantId != Guid.Empty)
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, TenantGroup(tenantId));
            await base.OnConnectedAsync();
            return;
        }

        var role = Context.User?.FindFirst(ClaimTypes.Role)?.Value
            ?? Context.User?.FindFirst("role")?.Value;

        if (string.Equals(role, nameof(UserRole.PlatformSuperAdmin), StringComparison.OrdinalIgnoreCase))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, "platform:superadmin");
            await base.OnConnectedAsync();
            return;
        }

        _logger.LogWarning("SignalR ZiloXHub rejected connection {ConnectionId}: missing valid tenant_id claim", Context.ConnectionId);
        Context.Abort();
    }
}
