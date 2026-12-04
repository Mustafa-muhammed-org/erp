using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;

namespace ERP.Warehouse.Api.Controllers;

public sealed record UpdatePrivacyLockRequestDto(bool StrictPrivacyLock);

[Authorize]
[ApiController]
[Route("api/company/privacy")]
[Route("api/v1/company/privacy")]
public class TenantPrivacyController : ControllerBase
{
    private readonly AppDbContext _dbContext;
    private readonly ITenantProvider _tenantProvider;

    public TenantPrivacyController(AppDbContext dbContext, ITenantProvider tenantProvider)
    {
        _dbContext = dbContext;
        _tenantProvider = tenantProvider;
    }

    private Guid? ResolveCallerTenantId() =>
        _tenantProvider.CurrentTenantId ?? _dbContext.CurrentTenantId;

    private Guid ResolveCallerUserId()
    {
        var raw = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? User.FindFirst("sub")?.Value;
        return Guid.TryParse(raw, out var id) ? id : Guid.Empty;
    }

    private string ResolveCallerName() =>
        User.Identity?.Name ?? User.FindFirst(ClaimTypes.Name)?.Value ?? "Owner";

    [HttpGet]
    [HasPermission(Permissions.System.SettingsManage)]
    public async Task<ActionResult> GetPrivacyStatus(CancellationToken ct)
    {
        var tenantId = ResolveCallerTenantId();
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return Unauthorized(new { success = false, errorCode = "ERR_TENANT_REQUIRED", domain = "PRIVACY" });
        }

        var tenant = await _dbContext.Tenants.AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId.Value, ct);
        if (tenant == null)
        {
            return NotFound(new { success = false, errorCode = "ERR_TENANT_NOT_FOUND", domain = "PRIVACY" });
        }

        var now = DateTimeOffset.UtcNow;
        var activeToken = await _dbContext.TenantSupportTokens
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.TenantId == tenant.Id && t.RevokedAt == null && t.ExpiresAt > now)
            .OrderByDescending(t => t.CreatedAt)
            .Select(t => new
            {
                t.Id,
                t.AccessMode,
                t.ExpiresAt,
                t.CreatedAt,
                IsConsumed = t.ConsumedAt != null
            })
            .FirstOrDefaultAsync(ct);

        return Ok(new
        {
            success = true,
            strictPrivacyLock = tenant.StrictPrivacyLock,
            activeToken
        });
    }

    [HttpPut("lock")]
    [HasPermission(Permissions.System.SettingsManage)]
    public async Task<ActionResult> UpdatePrivacyLock([FromBody] UpdatePrivacyLockRequestDto dto, CancellationToken ct)
    {
        var tenantId = ResolveCallerTenantId();
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return Unauthorized(new { success = false, errorCode = "ERR_TENANT_REQUIRED", domain = "PRIVACY" });
        }

        var tenant = await _dbContext.Tenants.FirstOrDefaultAsync(t => t.Id == tenantId.Value, ct);
        if (tenant == null)
        {
            return NotFound(new { success = false, errorCode = "ERR_TENANT_NOT_FOUND", domain = "PRIVACY" });
        }

        var prev = tenant.StrictPrivacyLock;
        tenant.StrictPrivacyLock = dto.StrictPrivacyLock;

        _dbContext.AuditLogs.Add(new AuditLog
        {
            TenantId = tenant.Id,
            UserId = ResolveCallerUserId().ToString(),
            Username = ResolveCallerName(),
            Action = "PRIVACY_LOCK_CHANGED",
            EntityName = "tenants",
            EntityId = tenant.Id.ToString(),
            OldValues = System.Text.Json.JsonSerializer.Serialize(new { strictPrivacyLock = prev }),
            NewValues = System.Text.Json.JsonSerializer.Serialize(new { strictPrivacyLock = tenant.StrictPrivacyLock }),
            Timestamp = DateTimeOffset.UtcNow
        });

        await _dbContext.SaveChangesAsync(ct);
        return Ok(new { success = true, strictPrivacyLock = tenant.StrictPrivacyLock });
    }

    [HttpPost("support-token")]
    [HasPermission(Permissions.System.SettingsManage)]
    public async Task<ActionResult> GenerateSupportToken(CancellationToken ct)
    {
        var tenantId = ResolveCallerTenantId();
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return Unauthorized(new { success = false, errorCode = "ERR_TENANT_REQUIRED", domain = "PRIVACY" });
        }

        var userId = ResolveCallerUserId();
        var now = DateTimeOffset.UtcNow;

        await using var tx = await _dbContext.Database.BeginTransactionAsync(ct);

        var activeTokens = await _dbContext.TenantSupportTokens
            .IgnoreQueryFilters()
            .Where(t => t.TenantId == tenantId.Value && t.RevokedAt == null && t.ExpiresAt > now)
            .ToListAsync(ct);

        foreach (var existing in activeTokens)
        {
            existing.RevokedAt = now;
        }

        var rawCode = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
        var expiresAt = now.AddMinutes(30);

        var tokenEntity = new TenantSupportToken
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId.Value,
            CodeHash = PasswordHasher.Hash(rawCode),
            AccessMode = "ReadOnly",
            GeneratedByUserId = userId,
            ExpiresAt = expiresAt,
            CreatedAt = now
        };

        _dbContext.TenantSupportTokens.Add(tokenEntity);
        _dbContext.AuditLogs.Add(new AuditLog
        {
            TenantId = tenantId.Value,
            UserId = userId.ToString(),
            Username = ResolveCallerName(),
            Action = "SUPPORT_TOKEN_GENERATED",
            EntityName = "tenant_support_tokens",
            EntityId = tokenEntity.Id.ToString(),
            NewValues = System.Text.Json.JsonSerializer.Serialize(new { accessMode = "ReadOnly", expiresAt }),
            Timestamp = now
        });

        await _dbContext.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return Ok(new
        {
            success = true,
            tokenId = tokenEntity.Id,
            supportCode = rawCode,
            accessMode = tokenEntity.AccessMode,
            expiresAt = tokenEntity.ExpiresAt
        });
    }

    [HttpPost("revoke")]
    [HasPermission(Permissions.System.SettingsManage)]
    public async Task<ActionResult> RevokeSupportAccess(CancellationToken ct)
    {
        var tenantId = ResolveCallerTenantId();
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return Unauthorized(new { success = false, errorCode = "ERR_TENANT_REQUIRED", domain = "PRIVACY" });
        }

        var now = DateTimeOffset.UtcNow;
        var activeTokens = await _dbContext.TenantSupportTokens
            .IgnoreQueryFilters()
            .Where(t => t.TenantId == tenantId.Value && t.RevokedAt == null)
            .ToListAsync(ct);

        foreach (var token in activeTokens)
        {
            token.RevokedAt = now;
        }

        _dbContext.AuditLogs.Add(new AuditLog
        {
            TenantId = tenantId.Value,
            UserId = ResolveCallerUserId().ToString(),
            Username = ResolveCallerName(),
            Action = "SUPPORT_SESSION_ENDED",
            EntityName = "tenant_support_tokens",
            EntityId = tenantId.Value.ToString(),
            NewValues = System.Text.Json.JsonSerializer.Serialize(new { revokedCount = activeTokens.Count, endedAt = now }),
            Timestamp = now
        });

        await _dbContext.SaveChangesAsync(ct);
        return Ok(new { success = true, revokedCount = activeTokens.Count });
    }
}
