using System.Security.Claims;
using System.Text.Json;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Hubs;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using StackExchange.Redis;

namespace ERP.Warehouse.Api.Services;

public sealed record TokenValidationOutcome(bool IsValid, string? ErrorCode);

public interface ISessionValidationService
{
    Task<TokenValidationOutcome> ValidateTokenAsync(
        ClaimsPrincipal principal,
        CancellationToken ct = default);

    Task<string> RotateUserStampInTransactionAsync(
        Guid userId,
        string reason,
        CancellationToken ct = default);

    Task<string> RotateTenantStampInTransactionAsync(
        Guid tenantId,
        string reason,
        CancellationToken ct = default);

    Task FinalizeUserInvalidationAsync(
        Guid userId,
        bool isActive,
        string newStamp,
        Guid? tenantId,
        string failureCode,
        CancellationToken ct = default,
        string? excludeConnectionId = null);

    Task FinalizeTenantInvalidationAsync(
        Guid tenantId,
        bool isActive,
        string newStamp,
        string failureCode,
        CancellationToken ct = default);
}

public sealed class SessionValidationService : ISessionValidationService
{
    private sealed record CachedUserSecurityState(bool IsActive, string SecurityStamp, Guid? TenantId);
    private sealed record CachedTenantSecurityState(bool IsActive, string SecurityStamp);

    private static readonly TimeSpan MemoryCacheTtl = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan RedisCacheTtl = TimeSpan.FromMinutes(3);

    private readonly AppDbContext _context;
    private readonly IMemoryCache _memoryCache;
    private readonly IRefreshTokenService _refreshTokenService;
    private readonly IHubContext<ZiloXHub> _ziloxHub;
    private readonly IZiloxConnectionRegistry _connectionRegistry;
    private readonly ILogger<SessionValidationService> _logger;
    private readonly IConnectionMultiplexer? _redis;

    public SessionValidationService(
        AppDbContext context,
        IMemoryCache memoryCache,
        IRefreshTokenService refreshTokenService,
        IHubContext<ZiloXHub> ziloxHub,
        IZiloxConnectionRegistry connectionRegistry,
        ILogger<SessionValidationService> logger,
        IConnectionMultiplexer? redis = null)
    {
        _context = context;
        _memoryCache = memoryCache;
        _refreshTokenService = refreshTokenService;
        _ziloxHub = ziloxHub;
        _connectionRegistry = connectionRegistry;
        _logger = logger;
        _redis = redis;
    }

    public async Task<TokenValidationOutcome> ValidateTokenAsync(
        ClaimsPrincipal principal,
        CancellationToken ct = default)
    {
        var rawUserId = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? principal.FindFirst("sub")?.Value;

        if (!Guid.TryParse(rawUserId, out var userId) || userId == Guid.Empty)
        {
            return new TokenValidationOutcome(false, "ERR_SESSION_REVOKED");
        }

        var isSupportSession = string.Equals(
            principal.FindFirst("support_session")?.Value,
            "true",
            StringComparison.OrdinalIgnoreCase);

        var userState = await GetUserSecurityStateAsync(userId, ct);
        if (userState is null || !userState.IsActive)
        {
            return new TokenValidationOutcome(false, "ERR_ACCOUNT_DISABLED");
        }

        if (!isSupportSession)
        {
            var tokenUserStamp = principal.FindFirst("security_stamp")?.Value;
            if (string.IsNullOrWhiteSpace(tokenUserStamp) ||
                !string.Equals(tokenUserStamp, userState.SecurityStamp, StringComparison.Ordinal))
            {
                return new TokenValidationOutcome(false, "ERR_SESSION_REVOKED");
            }
        }

        var rawTenantId = principal.FindFirst("tenant_id")?.Value
            ?? principal.FindFirst("TenantId")?.Value;
        Guid? tenantId = Guid.TryParse(rawTenantId, out var parsedTenantId) && parsedTenantId != Guid.Empty
            ? parsedTenantId
            : userState.TenantId;

        if (tenantId.HasValue && tenantId.Value != Guid.Empty)
        {
            var tenantState = await GetTenantSecurityStateAsync(tenantId.Value, ct);
            if (tenantState is null || !tenantState.IsActive)
            {
                return new TokenValidationOutcome(false, "ERR_ACCOUNT_DISABLED");
            }

            if (!isSupportSession)
            {
                var tokenTenantStamp = principal.FindFirst("tenant_security_stamp")?.Value;
                if (string.IsNullOrWhiteSpace(tokenTenantStamp) ||
                    !string.Equals(tokenTenantStamp, tenantState.SecurityStamp, StringComparison.Ordinal))
                {
                    return new TokenValidationOutcome(false, "ERR_SESSION_REVOKED");
                }
            }
        }

        return new TokenValidationOutcome(true, null);
    }

    public async Task<string> RotateUserStampInTransactionAsync(
        Guid userId,
        string reason,
        CancellationToken ct = default)
    {
        var newStamp = Guid.NewGuid().ToString("N");
        await _context.Users
            .IgnoreQueryFilters()
            .Where(u => u.Id == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.SecurityStamp, newStamp), ct);

        await _refreshTokenService.RevokeAllForUserAsync(userId, reason, ct);
        return newStamp;
    }

    public async Task<string> RotateTenantStampInTransactionAsync(
        Guid tenantId,
        string reason,
        CancellationToken ct = default)
    {
        var newStamp = Guid.NewGuid().ToString("N");
        await _context.Tenants
            .IgnoreQueryFilters()
            .Where(t => t.Id == tenantId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.SecurityStamp, newStamp)
                .SetProperty(t => t.UpdatedAt, DateTime.UtcNow), ct);

        await _refreshTokenService.RevokeAllForTenantAsync(tenantId, reason, ct);
        return newStamp;
    }

    public async Task FinalizeUserInvalidationAsync(
        Guid userId,
        bool isActive,
        string newStamp,
        Guid? tenantId,
        string failureCode,
        CancellationToken ct = default,
        string? excludeConnectionId = null)
    {
        if (userId == Guid.Empty) return;

        var state = new CachedUserSecurityState(isActive, newStamp, tenantId);
        await CacheUserSecurityStateAsync(userId, state);

        try
        {
            var payload = new RealtimeEventPayload("FORCE_LOGOUT", failureCode, DateTimeOffset.UtcNow);
            if (!string.IsNullOrWhiteSpace(excludeConnectionId))
            {
                await _ziloxHub.Clients
                    .GroupExcept(ZiloXHub.UserGroup(userId), new[] { excludeConnectionId.Trim() })
                    .SendAsync(ZiloXHub.ClientEventMethod, payload, ct);
            }
            else
            {
                await _ziloxHub.Clients
                    .Group(ZiloXHub.UserGroup(userId))
                    .SendAsync(ZiloXHub.ClientEventMethod, payload, ct);
            }

            await Task.Delay(120, ct);

            foreach (var conn in _connectionRegistry.GetUserConnections(userId))
            {
                if (!string.IsNullOrWhiteSpace(excludeConnectionId) &&
                    string.Equals(conn.ConnectionId, excludeConnectionId.Trim(), StringComparison.Ordinal))
                {
                    continue;
                }

                try
                {
                    conn.Abort();
                }
                catch (Exception abortEx)
                {
                    _logger.LogDebug(abortEx, "Aborting user SignalR connection failed cleanly for user {UserId}", userId);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "FORCE_LOGOUT SignalR dispatch failed for user {UserId}", userId);
        }
    }

    public async Task FinalizeTenantInvalidationAsync(
        Guid tenantId,
        bool isActive,
        string newStamp,
        string failureCode,
        CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty) return;

        var state = new CachedTenantSecurityState(isActive, newStamp);
        await CacheTenantSecurityStateAsync(tenantId, state);

        try
        {
            var payload = new RealtimeEventPayload("FORCE_LOGOUT", failureCode, DateTimeOffset.UtcNow);
            await _ziloxHub.Clients
                .Group(ZiloXHub.TenantGroup(tenantId))
                .SendAsync(ZiloXHub.ClientEventMethod, payload, ct);

            await Task.Delay(120, ct);

            foreach (var conn in _connectionRegistry.GetTenantConnections(tenantId))
            {
                try
                {
                    conn.Abort();
                }
                catch (Exception abortEx)
                {
                    _logger.LogDebug(abortEx, "Aborting tenant SignalR connection failed cleanly for tenant {TenantId}", tenantId);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "FORCE_LOGOUT SignalR dispatch failed for tenant {TenantId}", tenantId);
        }
    }

    private async Task<CachedUserSecurityState?> GetUserSecurityStateAsync(Guid userId, CancellationToken ct)
    {
        var memKey = $"sec:user:{userId:N}";
        if (_memoryCache.TryGetValue(memKey, out CachedUserSecurityState? memCached) && memCached != null)
        {
            return memCached;
        }

        if (_redis is { IsConnected: true })
        {
            try
            {
                var db = _redis.GetDatabase();
                var raw = await db.StringGetAsync($"zilox:sec:user:{userId:N}");
                if (raw.HasValue)
                {
                    var fromRedis = JsonSerializer.Deserialize<CachedUserSecurityState>(raw.ToString());
                    if (fromRedis != null)
                    {
                        _memoryCache.Set(memKey, fromRedis, MemoryCacheTtl);
                        return fromRedis;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Redis user security cache read failed for {UserId}", userId);
            }
        }

        var row = await _context.Users
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new CachedUserSecurityState(u.IsActive, u.SecurityStamp, u.TenantId))
            .FirstOrDefaultAsync(ct);

        if (row != null)
        {
            await CacheUserSecurityStateAsync(userId, row);
        }

        return row;
    }

    private async Task<CachedTenantSecurityState?> GetTenantSecurityStateAsync(Guid tenantId, CancellationToken ct)
    {
        var memKey = $"sec:tenant:{tenantId:N}";
        if (_memoryCache.TryGetValue(memKey, out CachedTenantSecurityState? memCached) && memCached != null)
        {
            return memCached;
        }

        if (_redis is { IsConnected: true })
        {
            try
            {
                var db = _redis.GetDatabase();
                var raw = await db.StringGetAsync($"zilox:sec:tenant:{tenantId:N}");
                if (raw.HasValue)
                {
                    var fromRedis = JsonSerializer.Deserialize<CachedTenantSecurityState>(raw.ToString());
                    if (fromRedis != null)
                    {
                        _memoryCache.Set(memKey, fromRedis, MemoryCacheTtl);
                        return fromRedis;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Redis tenant security cache read failed for {TenantId}", tenantId);
            }
        }

        var row = await _context.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.Id == tenantId)
            .Select(t => new CachedTenantSecurityState(t.IsActive, t.SecurityStamp))
            .FirstOrDefaultAsync(ct);

        if (row != null)
        {
            await CacheTenantSecurityStateAsync(tenantId, row);
        }

        return row;
    }

    private async Task CacheUserSecurityStateAsync(Guid userId, CachedUserSecurityState state)
    {
        _memoryCache.Set($"sec:user:{userId:N}", state, MemoryCacheTtl);
        if (_redis is { IsConnected: true })
        {
            try
            {
                var db = _redis.GetDatabase();
                await db.StringSetAsync(
                    $"zilox:sec:user:{userId:N}",
                    JsonSerializer.Serialize(state),
                    RedisCacheTtl);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Redis user security cache write failed for {UserId}", userId);
            }
        }
    }

    private async Task CacheTenantSecurityStateAsync(Guid tenantId, CachedTenantSecurityState state)
    {
        _memoryCache.Set($"sec:tenant:{tenantId:N}", state, MemoryCacheTtl);
        if (_redis is { IsConnected: true })
        {
            try
            {
                var db = _redis.GetDatabase();
                await db.StringSetAsync(
                    $"zilox:sec:tenant:{tenantId:N}",
                    JsonSerializer.Serialize(state),
                    RedisCacheTtl);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Redis tenant security cache write failed for {TenantId}", tenantId);
            }
        }
    }
}
