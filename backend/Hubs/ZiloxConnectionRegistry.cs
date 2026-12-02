using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;

namespace ERP.Warehouse.Api.Hubs;

public interface IZiloxConnectionRegistry
{
    void Register(string connectionId, Guid? userId, Guid? tenantId, HubCallerContext context);
    void Unregister(string connectionId);
    IReadOnlyList<HubCallerContext> GetUserConnections(Guid userId);
    IReadOnlyList<HubCallerContext> GetTenantConnections(Guid tenantId);
}

public sealed class ZiloxConnectionRegistry : IZiloxConnectionRegistry
{
    private sealed record ConnectionEntry(
        Guid? UserId,
        Guid? TenantId,
        HubCallerContext Context);

    private readonly ConcurrentDictionary<string, ConnectionEntry> _connections = new(StringComparer.Ordinal);

    public void Register(string connectionId, Guid? userId, Guid? tenantId, HubCallerContext context)
    {
        if (string.IsNullOrWhiteSpace(connectionId)) return;
        _connections[connectionId] = new ConnectionEntry(userId, tenantId, context);
    }

    public void Unregister(string connectionId)
    {
        if (string.IsNullOrWhiteSpace(connectionId)) return;
        _connections.TryRemove(connectionId, out _);
    }

    public IReadOnlyList<HubCallerContext> GetUserConnections(Guid userId)
    {
        if (userId == Guid.Empty) return Array.Empty<HubCallerContext>();
        return _connections.Values
            .Where(e => e.UserId == userId)
            .Select(e => e.Context)
            .ToList();
    }

    public IReadOnlyList<HubCallerContext> GetTenantConnections(Guid tenantId)
    {
        if (tenantId == Guid.Empty) return Array.Empty<HubCallerContext>();
        return _connections.Values
            .Where(e => e.TenantId == tenantId)
            .Select(e => e.Context)
            .ToList();
    }
}
