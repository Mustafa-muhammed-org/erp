using System.Security.Claims;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace ERP.Warehouse.Api.Hubs;

[Authorize]
public sealed class ZiloXHub : Hub
{
    public const string ClientEventMethod = "ZiloxRealtimeEvent";

    public static string TenantGroup(Guid tenantId) => $"tenant:{tenantId}";
    public static string UserGroup(Guid userId) => $"user:{userId}";
    public static string BranchGroup(Guid tenantId, Guid branchId) => $"tenant:{tenantId}:branch:{branchId}";

    private readonly ILogger<ZiloXHub> _logger;
    private readonly IZiloxConnectionRegistry _connectionRegistry;
    private readonly IBranchContextService? _branchContextService;

    public ZiloXHub(
        ILogger<ZiloXHub> logger,
        IZiloxConnectionRegistry connectionRegistry,
        IBranchContextService? branchContextService = null)
    {
        _logger = logger;
        _connectionRegistry = connectionRegistry;
        _branchContextService = branchContextService;
    }

    public override async Task OnConnectedAsync()
    {
        var rawUserId = Context.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? Context.User?.FindFirst("sub")?.Value;
        Guid? parsedUserId = Guid.TryParse(rawUserId, out var uid) && uid != Guid.Empty ? uid : null;

        var rawTenant = Context.User?.FindFirst("tenant_id")?.Value
            ?? Context.User?.FindFirst("TenantId")?.Value;
        Guid? parsedTenantId = Guid.TryParse(rawTenant, out var tid) && tid != Guid.Empty ? tid : null;

        if (parsedUserId.HasValue)
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, UserGroup(parsedUserId.Value));
        }

        if (parsedTenantId.HasValue)
        {
            _connectionRegistry.Register(Context.ConnectionId, parsedUserId, parsedTenantId, Context);
            await Groups.AddToGroupAsync(Context.ConnectionId, TenantGroup(parsedTenantId.Value));

            if (_branchContextService != null)
            {
                var access = await _branchContextService.ResolveBranchContextAsync(null, requireSingleBranch: false, allowAllBranchesMode: true);
                if (access.Success)
                {
                    foreach (var bid in access.AllowedBranchIds.Distinct())
                    {
                        await Groups.AddToGroupAsync(Context.ConnectionId, BranchGroup(parsedTenantId.Value, bid));
                    }
                }
            }

            await base.OnConnectedAsync();
            return;
        }

        var role = Context.User?.FindFirst(ClaimTypes.Role)?.Value
            ?? Context.User?.FindFirst("role")?.Value;

        if (string.Equals(role, nameof(UserRole.PlatformSuperAdmin), StringComparison.OrdinalIgnoreCase))
        {
            _connectionRegistry.Register(Context.ConnectionId, parsedUserId, null, Context);
            await Groups.AddToGroupAsync(Context.ConnectionId, "platform:superadmin");
            await base.OnConnectedAsync();
            return;
        }

        _logger.LogWarning("SignalR ZiloXHub rejected connection {ConnectionId}: missing valid tenant_id claim", Context.ConnectionId);
        Context.Abort();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        _connectionRegistry.Unregister(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }
}
