using System.Security.Cryptography;
using System.Text;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace ERP.Warehouse.Api.Services;

public sealed record RefreshRotationResult(
    bool Success,
    int HttpStatusCode,
    string? ErrorCode,
    string? Domain,
    User? User);

public interface IRefreshTokenService
{
    Task IssueRefreshCookieAsync(
        HttpContext httpContext,
        Guid userId,
        Guid? tenantId,
        Guid? familyId = null,
        CancellationToken ct = default);

    Task<RefreshRotationResult> RotateFromCookieAsync(
        HttpContext httpContext,
        CancellationToken ct = default);

    Task RevokeCookieTokenAsync(
        HttpContext httpContext,
        string reason = "LOGOUT",
        CancellationToken ct = default);

    Task RevokeAllForUserAsync(
        Guid userId,
        string reason,
        CancellationToken ct = default);

    Task RevokeAllForTenantAsync(
        Guid tenantId,
        string reason,
        CancellationToken ct = default);

    void ClearRefreshCookie(HttpContext httpContext);
}

public sealed class RefreshTokenService : IRefreshTokenService
{
    public const string RefreshCookieName = "zilox_refresh_token";
    public const string RefreshCookiePath = "/api/auth";
    public static readonly TimeSpan RefreshTokenLifetime = TimeSpan.FromDays(14);

    private readonly AppDbContext _context;
    private readonly ILogger<RefreshTokenService> _logger;

    public RefreshTokenService(
        AppDbContext context,
        ILogger<RefreshTokenService> logger)
    {
        _context = context;
        _logger = logger;
    }

    public async Task IssueRefreshCookieAsync(
        HttpContext httpContext,
        Guid userId,
        Guid? tenantId,
        Guid? familyId = null,
        CancellationToken ct = default)
    {
        if (userId == Guid.Empty)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var expiresAt = now.Add(RefreshTokenLifetime);
        var rawToken = GenerateOpaqueToken();
        var tokenHash = HashToken(rawToken);

        _context.UserRefreshTokens.Add(new UserRefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TenantId = tenantId,
            TokenHash = tokenHash,
            FamilyId = familyId ?? Guid.NewGuid(),
            CreatedAt = now,
            ExpiresAt = expiresAt
        });

        await _context.SaveChangesAsync(ct);
        AppendRefreshCookie(httpContext, rawToken, expiresAt);
    }

    public async Task<RefreshRotationResult> RotateFromCookieAsync(
        HttpContext httpContext,
        CancellationToken ct = default)
    {
        if (!httpContext.Request.Cookies.TryGetValue(RefreshCookieName, out var rawToken) ||
            string.IsNullOrWhiteSpace(rawToken))
        {
            return new RefreshRotationResult(false, StatusCodes.Status401Unauthorized, "ERR_UNAUTHORIZED", "SECURITY", null);
        }

        var now = DateTimeOffset.UtcNow;
        var tokenHash = HashToken(rawToken.Trim());

        var stored = await _context.UserRefreshTokens
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.TokenHash == tokenHash, ct);

        if (stored is null)
        {
            ClearRefreshCookie(httpContext);
            return new RefreshRotationResult(false, StatusCodes.Status401Unauthorized, "ERR_UNAUTHORIZED", "SECURITY", null);
        }

        // Reuse detection: if an already-revoked refresh token is presented again, revoke its entire family
        if (stored.RevokedAt != null)
        {
            _logger.LogWarning(
                "Refresh token reuse detected for user {UserId} family {FamilyId}; revoking family",
                stored.UserId,
                stored.FamilyId);

            await _context.UserRefreshTokens
                .IgnoreQueryFilters()
                .Where(t => t.FamilyId == stored.FamilyId && t.RevokedAt == null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.RevokedAt, now)
                    .SetProperty(t => t.RevokedReason, "REPLAY_DETECTED"), ct);

            ClearRefreshCookie(httpContext);
            return new RefreshRotationResult(false, StatusCodes.Status401Unauthorized, "ERR_UNAUTHORIZED", "SECURITY", null);
        }

        if (stored.ExpiresAt <= now)
        {
            stored.RevokedAt = now;
            stored.RevokedReason = "EXPIRED";
            await _context.SaveChangesAsync(ct);
            ClearRefreshCookie(httpContext);
            return new RefreshRotationResult(false, StatusCodes.Status401Unauthorized, "ERR_UNAUTHORIZED", "SECURITY", null);
        }

        var user = await _context.Users
            .IgnoreQueryFilters()
            .Include(u => u.Tenant)
            .FirstOrDefaultAsync(u => u.Id == stored.UserId, ct);

        if (user is null || !user.IsActive)
        {
            await RevokeAllForUserAsync(stored.UserId, "USER_INACTIVE_OR_MISSING", ct);
            ClearRefreshCookie(httpContext);
            return new RefreshRotationResult(
                false,
                StatusCodes.Status403Forbidden,
                user is null ? "ERR_UNAUTHORIZED" : "ERR_ACCOUNT_INACTIVE",
                "AUTH",
                null);
        }

        // Strict tenant isolation invariant check
        if (stored.TenantId != user.TenantId)
        {
            await RevokeAllForUserAsync(user.Id, "TENANT_MISMATCH", ct);
            ClearRefreshCookie(httpContext);
            return new RefreshRotationResult(false, StatusCodes.Status401Unauthorized, "ERR_CROSS_TENANT_WRITE_BLOCKED", "AUTH", null);
        }

        if (user.Tenant != null)
        {
            if (!user.Tenant.IsActive)
            {
                await RevokeAllForTenantAsync(user.Tenant.Id, "TENANT_SUSPENDED", ct);
                ClearRefreshCookie(httpContext);
                return new RefreshRotationResult(false, StatusCodes.Status403Forbidden, "ERR_TENANT_SUSPENDED", "AUTH", null);
            }

            if (user.Tenant.ExpiresAt.HasValue && user.Tenant.ExpiresAt.Value < DateTime.UtcNow)
            {
                return new RefreshRotationResult(false, StatusCodes.Status403Forbidden, "ERR_TENANT_SUBSCRIPTION_EXPIRED", "AUTH", null);
            }
        }

        // Sliding 14-day rotation: mark current token rotated & issue fresh replacement in same family
        var nextRawToken = GenerateOpaqueToken();
        var nextHash = HashToken(nextRawToken);
        var nextExpiresAt = now.Add(RefreshTokenLifetime);

        await using var tx = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            var updated = await _context.UserRefreshTokens
                .IgnoreQueryFilters()
                .Where(t => t.Id == stored.Id && t.RevokedAt == null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.RevokedAt, now)
                    .SetProperty(t => t.ReplacedByHash, nextHash)
                    .SetProperty(t => t.RevokedReason, "ROTATED"), ct);

            if (updated == 0)
            {
                await tx.RollbackAsync(ct);
                ClearRefreshCookie(httpContext);
                return new RefreshRotationResult(false, StatusCodes.Status401Unauthorized, "ERR_UNAUTHORIZED", "SECURITY", null);
            }

            _context.UserRefreshTokens.Add(new UserRefreshToken
            {
                Id = Guid.NewGuid(),
                UserId = user.Id,
                TenantId = user.TenantId,
                TokenHash = nextHash,
                FamilyId = stored.FamilyId,
                CreatedAt = now,
                ExpiresAt = nextExpiresAt
            });

            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            AppendRefreshCookie(httpContext, nextRawToken, nextExpiresAt);
            return new RefreshRotationResult(true, StatusCodes.Status200OK, null, null, user);
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync(ct);
            _logger.LogError(ex, "Refresh token rotation failed for user {UserId}", stored.UserId);
            return new RefreshRotationResult(false, StatusCodes.Status500InternalServerError, "ERR_UNKNOWN", "COMMON", null);
        }
    }

    public async Task RevokeCookieTokenAsync(
        HttpContext httpContext,
        string reason = "LOGOUT",
        CancellationToken ct = default)
    {
        if (httpContext.Request.Cookies.TryGetValue(RefreshCookieName, out var rawToken) &&
            !string.IsNullOrWhiteSpace(rawToken))
        {
            var tokenHash = HashToken(rawToken.Trim());
            var now = DateTimeOffset.UtcNow;
            await _context.UserRefreshTokens
                .IgnoreQueryFilters()
                .Where(t => t.TokenHash == tokenHash && t.RevokedAt == null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.RevokedAt, now)
                    .SetProperty(t => t.RevokedReason, reason), ct);
        }

        ClearRefreshCookie(httpContext);
    }

    public async Task RevokeAllForUserAsync(
        Guid userId,
        string reason,
        CancellationToken ct = default)
    {
        if (userId == Guid.Empty) return;

        var now = DateTimeOffset.UtcNow;
        await _context.UserRefreshTokens
            .IgnoreQueryFilters()
            .Where(t => t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.RevokedAt, now)
                .SetProperty(t => t.RevokedReason, reason), ct);
    }

    public async Task RevokeAllForTenantAsync(
        Guid tenantId,
        string reason,
        CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty) return;

        var now = DateTimeOffset.UtcNow;
        await _context.UserRefreshTokens
            .IgnoreQueryFilters()
            .Where(t => t.TenantId == tenantId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.RevokedAt, now)
                .SetProperty(t => t.RevokedReason, reason), ct);
    }

    public void ClearRefreshCookie(HttpContext httpContext)
    {
        httpContext.Response.Cookies.Delete(RefreshCookieName, BuildCookieOptions(DateTimeOffset.UnixEpoch));
    }

    private static void AppendRefreshCookie(HttpContext httpContext, string rawToken, DateTimeOffset expiresAt)
    {
        httpContext.Response.Cookies.Append(RefreshCookieName, rawToken, BuildCookieOptions(expiresAt));
    }

    private static CookieOptions BuildCookieOptions(DateTimeOffset expiresAt) =>
        new()
        {
            HttpOnly = true,
            Secure = true,
            // Strict: the browser never attaches the refresh cookie to a request started by
            // another site, so no third-party page can mint an access token for the user.
            // The dashboard calls /api/auth/refresh from the same site (same origin in
            // production, the Vite proxy in development).
            SameSite = SameSiteMode.Strict,
            Path = RefreshCookiePath,
            Expires = expiresAt,
            IsEssential = true
        };

    private static string GenerateOpaqueToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(48);
        return Convert.ToBase64String(bytes)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
    }

    private static string HashToken(string rawToken)
    {
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
        return Convert.ToHexString(hashBytes).ToLowerInvariant();
    }
}
