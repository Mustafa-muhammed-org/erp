using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace ERP.Warehouse.Api.Hubs;

[AllowAnonymous]
public sealed class LoyaltyPublicHub : Hub
{
    public const string ClientEventMethod = "LoyaltyRealtimeEvent";

    public static string StoreGroup(Guid tenantId) => $"loyalty-store:{tenantId}";
    public static string CustomerGroup(Guid tenantId, Guid customerId) => $"loyalty:{tenantId}:{customerId}";

    private readonly AppDbContext _context;
    private readonly ILogger<LoyaltyPublicHub> _logger;

    public LoyaltyPublicHub(AppDbContext context, ILogger<LoyaltyPublicHub> logger)
    {
        _context = context;
        _logger = logger;
    }

    public override async Task OnConnectedAsync()
    {
        var http = Context.GetHttpContext();
        var slug = http?.Request.Query["slug"].ToString();
        var token = http?.Request.Query["token"].ToString();

        if (!string.IsNullOrWhiteSpace(slug))
        {
            var joined = await TryJoinValidatedGroupsAsync(slug, token);
            if (!joined)
            {
                Context.Abort();
                return;
            }
        }
        else if (!string.IsNullOrWhiteSpace(token))
        {
            var joined = await TryJoinByCardTokenOnlyAsync(token);
            if (!joined)
            {
                Context.Abort();
                return;
            }
        }

        await base.OnConnectedAsync();
    }

    private async Task<bool> TryJoinByCardTokenOnlyAsync(string rawToken)
    {
        var extracted = LoyaltyTokenHelper.ExtractLookupToken(rawToken);
        if (string.IsNullOrWhiteSpace(extracted)) return false;

        var upper = extracted.ToUpperInvariant();
        var match = await _context.Customers
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c =>
                c.IsActive &&
                !c.IsDefaultCashCustomer &&
                c.TenantId.HasValue &&
                ((c.LoyaltyCardToken != null && c.LoyaltyCardToken == extracted) ||
                 (c.LoyaltyMemberCode != null && c.LoyaltyMemberCode.ToUpper() == upper)))
            .Join(
                _context.Tenants.AsNoTracking().Where(t => t.IsActive),
                c => c.TenantId!.Value,
                t => t.Id,
                (c, t) => new { CustomerId = c.Id, TenantId = t.Id })
            .FirstOrDefaultAsync();

        if (match == null || match.TenantId == Guid.Empty)
        {
            return false;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, StoreGroup(match.TenantId));
        await Groups.AddToGroupAsync(Context.ConnectionId, CustomerGroup(match.TenantId, match.CustomerId));
        return true;
    }

    public async Task<bool> JoinStorePortal(string slug, string? token = null)
    {
        if (string.IsNullOrWhiteSpace(slug))
        {
            return false;
        }
        return await TryJoinValidatedGroupsAsync(slug, token);
    }

    private async Task<bool> TryJoinValidatedGroupsAsync(string slug, string? rawToken)
    {
        var cleanSlug = slug.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(cleanSlug)) return false;

        var settings = await _context.LoyaltySettings
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(ls => ls.PublicSlug != null && ls.PublicSlug.ToLower() == cleanSlug);

        Guid? tenantId = settings?.TenantId;
        if (tenantId.HasValue && tenantId.Value != Guid.Empty)
        {
            var isActive = await _context.Tenants
                .AsNoTracking()
                .AnyAsync(t => t.Id == tenantId.Value && t.IsActive);
            if (!isActive) tenantId = null;
        }
        else
        {
            tenantId = await _context.Tenants
                .AsNoTracking()
                .Where(t => t.Slug.ToLower() == cleanSlug && t.IsActive)
                .Select(t => (Guid?)t.Id)
                .FirstOrDefaultAsync();
        }

        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            _logger.LogWarning("LoyaltyPublicHub connection {ConnectionId} rejected for unknown slug {Slug}", Context.ConnectionId, cleanSlug);
            return false;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, StoreGroup(tenantId.Value));

        if (!string.IsNullOrWhiteSpace(rawToken))
        {
            var extracted = LoyaltyTokenHelper.ExtractLookupToken(rawToken);
            if (!string.IsNullOrWhiteSpace(extracted))
            {
                var upper = extracted.ToUpperInvariant();
                var customerId = await _context.Customers
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(c =>
                        c.TenantId == tenantId.Value &&
                        c.IsActive &&
                        !c.IsDefaultCashCustomer &&
                        ((c.LoyaltyCardToken != null && c.LoyaltyCardToken == extracted) ||
                         (c.LoyaltyMemberCode != null && c.LoyaltyMemberCode.ToUpper() == upper)))
                    .Select(c => (Guid?)c.Id)
                    .FirstOrDefaultAsync();

                if (customerId.HasValue && customerId.Value != Guid.Empty)
                {
                    await Groups.AddToGroupAsync(Context.ConnectionId, CustomerGroup(tenantId.Value, customerId.Value));
                }
            }
        }

        return true;
    }
}
