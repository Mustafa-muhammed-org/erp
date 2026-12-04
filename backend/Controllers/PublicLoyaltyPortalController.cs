using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;

namespace ERP.Warehouse.Api.Controllers;

[AllowAnonymous]
[ApiController]
[Route("api/public/loyalty")]
[Route("api/v1/public/loyalty")]
public class PublicLoyaltyPortalController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly ILogger<PublicLoyaltyPortalController> _logger;
    private readonly ITenantSequenceGenerator _sequenceGenerator;
    private readonly IWebPushService? _webPushService;
    private readonly IRealtimeEventPublisher? _realtimePublisher;

    public PublicLoyaltyPortalController(
        AppDbContext context,
        ILogger<PublicLoyaltyPortalController> logger,
        ITenantSequenceGenerator sequenceGenerator,
        IWebPushService? webPushService = null,
        IRealtimeEventPublisher? realtimePublisher = null)
    {
        _context = context;
        _logger = logger;
        _sequenceGenerator = sequenceGenerator;
        _webPushService = webPushService;
        _realtimePublisher = realtimePublisher;
    }

    private sealed record ResolvedStoreLoyalty(Tenant Tenant, LoyaltySettings Settings, string EffectiveSlug, string AppDisplayName, string BrandColorHex, string? LogoUrl);

    private async Task<ResolvedStoreLoyalty?> ResolveStoreBySlugAsync(string slug, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(slug)) return null;
        var cleanSlug = slug.Trim().ToLowerInvariant();

        var settings = await _context.LoyaltySettings
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(ls => ls.PublicSlug != null && ls.PublicSlug.ToLower() == cleanSlug, ct);

        Tenant? tenant = null;
        if (settings?.TenantId != null)
        {
            tenant = await _context.Tenants
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == settings.TenantId.Value && t.IsActive, ct);
        }

        if (tenant == null)
        {
            tenant = await _context.Tenants
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Slug.ToLower() == cleanSlug && t.IsActive, ct);
            if (tenant == null) return null;

            settings ??= await _context.LoyaltySettings
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(ls => ls.TenantId == tenant.Id, ct);
        }

        settings ??= new LoyaltySettings
        {
            TenantId = tenant.Id,
            IsLoyaltyEnabled = true,
            PublicSlug = cleanSlug,
            BrandColorHex = "#2563EB",
            WelcomeBonusPoints = 10
        };

        var appName = !string.IsNullOrWhiteSpace(settings.AppDisplayName)
            ? settings.AppDisplayName!
            : (tenant.Name.Length <= 14 ? tenant.Name : tenant.Name[..14].TrimEnd());

        var brandHex = string.IsNullOrWhiteSpace(settings.BrandColorHex) ? "#2563EB" : settings.BrandColorHex;
        var logoUrl = !string.IsNullOrWhiteSpace(settings.LogoUrl) ? settings.LogoUrl : tenant.LogoUrl;
        var effectiveSlug = !string.IsNullOrWhiteSpace(settings.PublicSlug) ? settings.PublicSlug! : tenant.Slug;

        return new ResolvedStoreLoyalty(tenant, settings, effectiveSlug, appName, brandHex, logoUrl);
    }

    [HttpGet("{slug}/config")]
    public async Task<ActionResult<ApiResponse<PublicLoyaltyConfigDto>>> GetConfig(
        [FromRoute] string slug,
        CancellationToken ct)
    {
        var resolved = await ResolveStoreBySlugAsync(slug, ct);
        if (resolved == null)
        {
            return NotFound(ApiResponse<PublicLoyaltyConfigDto>.Fail("ERR_LOYALTY_PORTAL_NOT_FOUND", "LOYALTY"));
        }

        return Ok(ApiResponse<PublicLoyaltyConfigDto>.Ok(new PublicLoyaltyConfigDto
        {
            IsEnabled = resolved.Settings.IsLoyaltyEnabled,
            IsRewardsCatalogEnabled = resolved.Settings.IsLoyaltyEnabled && resolved.Settings.IsRewardsCatalogEnabled,
            StoreName = resolved.Tenant.Name,
            StoreLogoUrl = resolved.LogoUrl,
            BrandColorHex = resolved.BrandColorHex
        }));
    }

    [HttpGet("{slug}/portal")]
    public async Task<ActionResult<ApiResponse<PublicLoyaltyPortalDto>>> GetPortal(
        [FromRoute] string slug,
        CancellationToken ct)
    {
        var resolved = await ResolveStoreBySlugAsync(slug, ct);
        if (resolved == null)
        {
            return NotFound(ApiResponse<PublicLoyaltyPortalDto>.Fail("ERR_LOYALTY_PORTAL_NOT_FOUND", "LOYALTY"));
        }

        var isRewardsCatalogEnabled = resolved.Settings.IsLoyaltyEnabled && resolved.Settings.IsRewardsCatalogEnabled;
        var rewards = isRewardsCatalogEnabled
            ? await _context.LoyaltyRewards
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(r => r.TenantId == resolved.Tenant.Id && r.IsActive)
                .OrderBy(r => r.DisplayOrder)
                .ThenBy(r => r.PointsCost)
                .Select(r => new PublicLoyaltyRewardItemDto
                {
                    Id = r.Id,
                    Title = r.Title,
                    Description = r.Description,
                    ImageUrl = r.ImageUrl,
                    PointsCost = r.PointsCost,
                    InStock = r.ProductId == null || _context.WarehouseStocks.IgnoreQueryFilters()
                        .Where(ws => ws.Warehouse != null && ws.Warehouse.TenantId == resolved.Tenant.Id && ws.ProductId == r.ProductId.Value)
                        .Sum(ws => ws.Quantity - ws.ReservedQuantity) > 0
                })
                .ToListAsync(ct)
            : new List<PublicLoyaltyRewardItemDto>();

        return Ok(ApiResponse<PublicLoyaltyPortalDto>.Ok(new PublicLoyaltyPortalDto
        {
            PublicSlug = resolved.EffectiveSlug,
            StoreName = resolved.Tenant.Name,
            AppDisplayName = resolved.AppDisplayName,
            LogoUrl = resolved.LogoUrl,
            BrandColorHex = resolved.BrandColorHex,
            IsEnabled = resolved.Settings.IsLoyaltyEnabled,
            IsRewardsCatalogEnabled = isRewardsCatalogEnabled,
            WelcomeBonusPoints = resolved.Settings.WelcomeBonusPoints,
            MinRedeemablePoints = resolved.Settings.MinRedeemablePoints,
            PointsRedemptionUnit = resolved.Settings.PointsRedemptionUnit,
            CurrencyValuePerUnit = resolved.Settings.CurrencyValuePerUnit,
            ProfitUnitAmount = resolved.Settings.ProfitUnitAmount,
            PointsEarnedPerUnit = resolved.Settings.PointsEarnedPerUnit,
            Rewards = rewards
        }));
    }

    [HttpGet("{slug}/manifest.webmanifest")]
    public async Task<IActionResult> GetManifest([FromRoute] string slug, CancellationToken ct)
    {
        var resolved = await ResolveStoreBySlugAsync(slug, ct);
        if (resolved == null)
        {
            return NotFound(new { errorCode = "ERR_LOYALTY_PORTAL_NOT_FOUND" });
        }

        var manifest = new
        {
            name = resolved.AppDisplayName,
            short_name = resolved.AppDisplayName,
            start_url = $"/l/{Uri.EscapeDataString(resolved.EffectiveSlug)}?source=pwa",
            scope = $"/l/{Uri.EscapeDataString(resolved.EffectiveSlug)}",
            display = "standalone",
            orientation = "portrait",
            theme_color = resolved.BrandColorHex,
            background_color = "#FFFFFF",
            icons = new[]
            {
                new
                {
                    src = $"/api/public/loyalty/{Uri.EscapeDataString(resolved.EffectiveSlug)}/icon/192",
                    sizes = "192x192",
                    type = "image/png",
                    purpose = "any maskable"
                },
                new
                {
                    src = $"/api/public/loyalty/{Uri.EscapeDataString(resolved.EffectiveSlug)}/icon/512",
                    sizes = "512x512",
                    type = "image/png",
                    purpose = "any maskable"
                }
            }
        };

        var json = JsonSerializer.Serialize(manifest);
        return Content(json, "application/manifest+json");
    }

    [HttpGet("{slug}/icon/{size:int}")]
    public async Task<IActionResult> GetIcon([FromRoute] string slug, [FromRoute] int size, [FromQuery] bool opaque = false, CancellationToken ct = default)
    {
        var resolved = await ResolveStoreBySlugAsync(slug, ct);
        if (resolved == null)
        {
            return NotFound();
        }

        if (!string.IsNullOrWhiteSpace(resolved.LogoUrl) &&
            resolved.LogoUrl.StartsWith("data:image/png;base64,", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var base64 = resolved.LogoUrl["data:image/png;base64,".Length..];
                var decoded = Convert.FromBase64String(base64);
                Response.Headers.CacheControl = "public, max-age=3600";
                return File(decoded, "image/png");
            }
            catch
            {
                // Fall through to generated PNG monogram if base64 is malformed
            }
        }

        var pngSize = size == 512 ? 512 : 192;
        var pngBytes = PngIconGenerator.GenerateMonogramPng(
            pngSize,
            resolved.BrandColorHex,
            resolved.AppDisplayName,
            resolved.EffectiveSlug,
            opaqueSquare: opaque);
        Response.Headers.CacheControl = "public, max-age=3600";
        return File(pngBytes, "image/png");
    }

    [HttpGet("{slug}/vapid-public-key")]
    public IActionResult GetVapidPublicKey([FromRoute] string slug)
    {
        return Ok(new
        {
            configured = _webPushService?.IsConfigured ?? false,
            publicKey = _webPushService?.PublicKey
        });
    }

    [HttpPost("{slug}/push-subscribe")]
    public async Task<ActionResult<ApiResponse<object>>> SubscribePush(
        [FromRoute] string slug,
        [FromBody] LoyaltyPushSubscribeRequestDto request,
        CancellationToken ct)
    {
        var resolved = await ResolveStoreBySlugAsync(slug, ct);
        if (resolved == null)
        {
            return NotFound(ApiResponse<object>.Fail("ERR_LOYALTY_PORTAL_NOT_FOUND", "LOYALTY"));
        }
        if (!resolved.Settings.IsLoyaltyEnabled)
        {
            return StatusCode(403, ApiResponse<object>.Fail("ERR_LOYALTY_SYSTEM_DISABLED", "LOYALTY"));
        }
        if (string.IsNullOrWhiteSpace(request.Endpoint) ||
            !request.Endpoint.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(request.P256dh) ||
            string.IsNullOrWhiteSpace(request.Auth))
        {
            return BadRequest(ApiResponse<object>.Fail("ERR_INVALID_PUSH_SUBSCRIPTION", "LOYALTY"));
        }

        var cleanSlug = resolved.EffectiveSlug.ToLowerInvariant();
        Guid? customerId = null;
        if (!string.IsNullOrWhiteSpace(request.CardToken))
        {
            customerId = await _context.Customers
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(c => c.TenantId == resolved.Tenant.Id && c.LoyaltyCardToken == request.CardToken.Trim())
                .Select(c => (Guid?)c.Id)
                .FirstOrDefaultAsync(ct);
        }

        var existing = await _context.LoyaltyPushSubscriptions
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.PublicSlug == cleanSlug && s.Endpoint == request.Endpoint.Trim(), ct);

        var now = DateTimeOffset.UtcNow;
        if (existing == null)
        {
            _context.LoyaltyPushSubscriptions.Add(new LoyaltyPushSubscription
            {
                Id = Guid.NewGuid(),
                TenantId = resolved.Tenant.Id,
                CustomerId = customerId,
                PublicSlug = cleanSlug,
                Endpoint = request.Endpoint.Trim(),
                P256dh = request.P256dh,
                Auth = request.Auth,
                UserAgent = Request.Headers.UserAgent.ToString(),
                IsActive = true,
                CreatedAt = now,
                UpdatedAt = now
            });
        }
        else
        {
            existing.CustomerId = customerId ?? existing.CustomerId;
            existing.P256dh = request.P256dh ?? existing.P256dh;
            existing.Auth = request.Auth ?? existing.Auth;
            existing.IsActive = true;
            existing.UpdatedAt = now;
        }

        await _context.SaveChangesAsync(ct);
        return Ok(ApiResponse<object>.Ok(new { subscribed = true }));
    }

    [HttpGet("{slug}/notifications")]
    public async Task<ActionResult<ApiResponse<List<LoyaltyNotificationDto>>>> GetNotifications(
        [FromRoute] string slug,
        [FromQuery] string? cardToken,
        CancellationToken ct)
    {
        var resolved = await ResolveStoreBySlugAsync(slug, ct);
        if (resolved == null)
        {
            return NotFound(ApiResponse<List<LoyaltyNotificationDto>>.Fail("ERR_LOYALTY_PORTAL_NOT_FOUND", "LOYALTY"));
        }

        Guid? customerId = null;
        if (!string.IsNullOrWhiteSpace(cardToken))
        {
            customerId = await _context.Customers
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(c => c.TenantId == resolved.Tenant.Id && c.LoyaltyCardToken == cardToken.Trim())
                .Select(c => (Guid?)c.Id)
                .FirstOrDefaultAsync(ct);
        }

        var items = await _context.LoyaltyNotifications
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(n => n.TenantId == resolved.Tenant.Id && (n.CustomerId == null || (customerId != null && n.CustomerId == customerId)))
            .OrderByDescending(n => n.CreatedAt)
            .Take(25)
            .Select(n => new LoyaltyNotificationDto
            {
                Id = n.Id,
                Title = n.Title,
                Body = n.Body,
                IsRead = n.IsRead,
                CreatedAt = n.CreatedAt
            })
            .ToListAsync(ct);

        return Ok(ApiResponse<List<LoyaltyNotificationDto>>.Ok(items));
    }

    [HttpPost("{slug}/test-notification")]
    public async Task<ActionResult<ApiResponse<LoyaltyNotificationDto>>> SendTestNotification(
        [FromRoute] string slug,
        [FromQuery] string? cardToken,
        CancellationToken ct)
    {
        var resolved = await ResolveStoreBySlugAsync(slug, ct);
        if (resolved == null)
        {
            return NotFound(ApiResponse<LoyaltyNotificationDto>.Fail("ERR_LOYALTY_PORTAL_NOT_FOUND", "LOYALTY"));
        }

        Guid? customerId = null;
        if (!string.IsNullOrWhiteSpace(cardToken))
        {
            customerId = await _context.Customers
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(c => c.TenantId == resolved.Tenant.Id && c.LoyaltyCardToken == cardToken.Trim())
                .Select(c => (Guid?)c.Id)
                .FirstOrDefaultAsync(ct);
        }

        var note = new LoyaltyNotification
        {
            Id = Guid.NewGuid(),
            TenantId = resolved.Tenant.Id,
            CustomerId = customerId,
            PublicSlug = resolved.EffectiveSlug.ToLowerInvariant(),
            Title = resolved.Tenant.Name,
            Body = "TEST_LOYALTY_NOTIFICATION",
            IsRead = false,
            CreatedAt = DateTimeOffset.UtcNow
        };
        _context.LoyaltyNotifications.Add(note);
        await _context.SaveChangesAsync(ct);

        if (_webPushService != null && _webPushService.IsConfigured)
        {
            var subs = await _context.LoyaltyPushSubscriptions
                .IgnoreQueryFilters()
                .Where(s => s.TenantId == resolved.Tenant.Id && s.IsActive && (customerId == null || s.CustomerId == customerId))
                .ToListAsync(ct);
            var url = $"/l/{Uri.EscapeDataString(resolved.EffectiveSlug)}";
            foreach (var sub in subs)
            {
                await _webPushService.SendAsync(sub, note.Title, note.Body, url, ct);
            }
            if (subs.Count > 0) await _context.SaveChangesAsync(ct);
        }

        return Ok(ApiResponse<LoyaltyNotificationDto>.Ok(new LoyaltyNotificationDto
        {
            Id = note.Id,
            Title = note.Title,
            Body = note.Body,
            IsRead = note.IsRead,
            CreatedAt = note.CreatedAt
        }));
    }

    [HttpPost("{slug}/check-phone")]
    public async Task<ActionResult<ApiResponse<CheckPhoneResponseDto>>> CheckPhone(
        [FromRoute] string slug,
        [FromBody] CheckPhoneRequestDto request,
        CancellationToken ct)
    {
        var resolved = await ResolveStoreBySlugAsync(slug, ct);
        if (resolved == null)
        {
            return NotFound(ApiResponse<CheckPhoneResponseDto>.Fail("ERR_LOYALTY_PORTAL_NOT_FOUND", "LOYALTY"));
        }
        if (!resolved.Settings.IsLoyaltyEnabled)
        {
            return StatusCode(403, ApiResponse<CheckPhoneResponseDto>.Fail("ERR_LOYALTY_SYSTEM_DISABLED", "LOYALTY"));
        }

        var normalizedPhone = NormalizeIraqPhone(request.Phone);
        if (string.IsNullOrWhiteSpace(normalizedPhone))
        {
            return BadRequest(ApiResponse<CheckPhoneResponseDto>.Fail("ERR_INVALID_PHONE_NUMBER", "LOYALTY"));
        }

        var tenantId = resolved.Tenant.Id;
        var customer = await _context.Customers
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(c =>
                c.TenantId == tenantId &&
                c.IsActive &&
                !c.IsDefaultCashCustomer &&
                c.Phone != null &&
                (c.Phone == normalizedPhone || c.NormalizedPhone == normalizedPhone), ct);

        var firstName = customer?.Name?.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return Ok(ApiResponse<CheckPhoneResponseDto>.Ok(new CheckPhoneResponseDto
        {
            Exists = customer != null,
            HasPin = customer != null && !string.IsNullOrEmpty(customer.LoyaltyPinHash),
            CustomerFirstName = firstName
        }));
    }

    [HttpPost("{slug}/verify-or-register")]
    public async Task<ActionResult<ApiResponse<PublicLoyaltyCustomerCardResponseDto>>> VerifyOrRegister(
        [FromRoute] string slug,
        [FromBody] VerifyOrRegisterPinRequestDto request,
        CancellationToken ct)
    {
        var resolved = await ResolveStoreBySlugAsync(slug, ct);
        if (resolved == null)
        {
            return NotFound(ApiResponse<PublicLoyaltyCustomerCardResponseDto>.Fail("ERR_LOYALTY_PORTAL_NOT_FOUND", "LOYALTY"));
        }
        if (!resolved.Settings.IsLoyaltyEnabled)
        {
            return StatusCode(403, ApiResponse<PublicLoyaltyCustomerCardResponseDto>.Fail("ERR_LOYALTY_SYSTEM_DISABLED", "LOYALTY"));
        }

        var normalizedPhone = NormalizeIraqPhone(request.Phone);
        if (string.IsNullOrWhiteSpace(normalizedPhone))
        {
            return BadRequest(ApiResponse<PublicLoyaltyCustomerCardResponseDto>.Fail("ERR_INVALID_PHONE_NUMBER", "LOYALTY"));
        }

        var normalizedPin = NormalizeWesternDigits(request.Pin);
        if (normalizedPin.Length != 4 || !normalizedPin.All(char.IsAsciiDigit))
        {
            return BadRequest(ApiResponse<PublicLoyaltyCustomerCardResponseDto>.Fail("ERR_INVALID_PIN_FORMAT", "LOYALTY"));
        }

        var tenantId = resolved.Tenant.Id;
        var customer = await _context.Customers
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(c =>
                c.TenantId == tenantId &&
                c.IsActive &&
                !c.IsDefaultCashCustomer &&
                c.Phone != null &&
                (c.Phone == normalizedPhone || c.NormalizedPhone == normalizedPhone), ct);

        if (customer != null && !string.IsNullOrEmpty(customer.LoyaltyPinHash))
        {
            var nowOffset = DateTimeOffset.UtcNow;
            if (customer.LoyaltyPinLockedUntil.HasValue && customer.LoyaltyPinLockedUntil.Value > nowOffset)
            {
                return StatusCode(429, ApiResponse<PublicLoyaltyCustomerCardResponseDto>.Fail("ERR_LOYALTY_PIN_LOCKED", "LOYALTY"));
            }

            if (!PasswordHasher.Verify(normalizedPin, customer.LoyaltyPinHash))
            {
                customer.LoyaltyFailedPinAttempts += 1;
                if (customer.LoyaltyFailedPinAttempts >= 5)
                {
                    customer.LoyaltyPinLockedUntil = nowOffset.AddMinutes(15);
                }
                customer.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync(ct);

                var remaining = Math.Max(0, 5 - customer.LoyaltyFailedPinAttempts);
                return Unauthorized(ApiResponse<PublicLoyaltyCustomerCardResponseDto>.Fail(
                    "ERR_INVALID_LOYALTY_PIN",
                    "LOYALTY",
                    new Dictionary<string, object> { ["remainingAttempts"] = remaining }));
            }

            customer.LoyaltyFailedPinAttempts = 0;
            customer.LoyaltyPinLockedUntil = null;
            customer.LoyaltyCardToken ??= LoyaltyTokenHelper.GenerateUrlSafeCardToken();
            customer.LoyaltyMemberCode ??= await _sequenceGenerator.NextCodeAsync(tenantId, SequenceEntityType.LoyaltyCard, ct);
            customer.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync(ct);

            var existingResponse = await BuildCustomerCardResponseAsync(resolved, customer, false, 0, ct);
            return Ok(ApiResponse<PublicLoyaltyCustomerCardResponseDto>.Ok(existingResponse));
        }

        var isNewMember = false;
        var welcomeGranted = 0;
        await using var tx = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            if (customer == null)
            {
                var trimmedName = request.Name?.Trim();
                if (string.IsNullOrWhiteSpace(trimmedName))
                {
                    await tx.RollbackAsync(ct);
                    return BadRequest(ApiResponse<PublicLoyaltyCustomerCardResponseDto>.Fail("ERR_LOYALTY_NAME_REQUIRED_FOR_JOIN", "LOYALTY"));
                }

                isNewMember = true;
                var now = DateTime.UtcNow;
                welcomeGranted = Math.Max(0, resolved.Settings.WelcomeBonusPoints);
                var customerCode = await _sequenceGenerator.NextCodeAsync(tenantId, SequenceEntityType.Customer, ct);
                var memberCode = await _sequenceGenerator.NextCodeAsync(tenantId, SequenceEntityType.LoyaltyCard, ct);
                customer = new Customer
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    Code = customerCode,
                    Name = trimmedName,
                    Phone = normalizedPhone,
                    NormalizedPhone = normalizedPhone,
                    LoyaltyPointsBalance = welcomeGranted,
                    LoyaltyMemberCode = memberCode,
                    LoyaltyCardToken = LoyaltyTokenHelper.GenerateUrlSafeCardToken(),
                    LoyaltyPinHash = PasswordHasher.Hash(normalizedPin),
                    LoyaltyFailedPinAttempts = 0,
                    IsActive = true,
                    IsDefaultCashCustomer = false,
                    CreatedAt = now,
                    UpdatedAt = now
                };
                _context.Customers.Add(customer);

                if (welcomeGranted > 0)
                {
                    _context.LoyaltyTransactions.Add(new LoyaltyTransaction
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        CustomerId = customer.Id,
                        Type = LoyaltyTransactionTypes.WelcomeBonus,
                        PointsChange = welcomeGranted,
                        ProfitBasis = 0m,
                        BalanceAfter = welcomeGranted,
                        Notes = "Welcome bonus on loyalty portal join",
                        CreatedBy = "CustomerPortal",
                        CreatedAt = now
                    });
                }
            }
            else
            {
                // Legacy customer without PIN: set their new 4-digit PIN
                customer.LoyaltyPinHash = PasswordHasher.Hash(normalizedPin);
                customer.LoyaltyFailedPinAttempts = 0;
                customer.LoyaltyPinLockedUntil = null;
                customer.LoyaltyCardToken ??= LoyaltyTokenHelper.GenerateUrlSafeCardToken();
                customer.LoyaltyMemberCode ??= await _sequenceGenerator.NextCodeAsync(tenantId, SequenceEntityType.LoyaltyCard, ct);
                customer.UpdatedAt = DateTime.UtcNow;
            }

            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync(ct);
            _logger.LogError(ex, "Error during verify-or-register for slug {Slug}", slug);
            return StatusCode(500, ApiResponse<PublicLoyaltyCustomerCardResponseDto>.Fail("ERR_LOYALTY_PORTAL_JOIN_FAILED", "LOYALTY"));
        }

        if (_realtimePublisher != null)
        {
            await _realtimePublisher.PublishTenantEventAsync(tenantId, RealtimeEventTypes.LoyaltyUpdated, customer.Id.ToString(), ct);
            await _realtimePublisher.PublishLoyaltyCustomerEventAsync(tenantId, customer.Id, customer.Id.ToString(), ct);
        }

        var response = await BuildCustomerCardResponseAsync(resolved, customer, isNewMember, welcomeGranted, ct);
        return Ok(ApiResponse<PublicLoyaltyCustomerCardResponseDto>.Ok(response));
    }

    [HttpPost("{slug}/lookup-or-join")]
    public async Task<ActionResult<ApiResponse<PublicLoyaltyCustomerCardResponseDto>>> LookupOrJoin(
        [FromRoute] string slug,
        [FromBody] PublicLoyaltyLookupOrJoinRequestDto request,
        CancellationToken ct)
    {
        var resolved = await ResolveStoreBySlugAsync(slug, ct);
        if (resolved == null)
        {
            return NotFound(ApiResponse<PublicLoyaltyCustomerCardResponseDto>.Fail("ERR_LOYALTY_PORTAL_NOT_FOUND", "LOYALTY"));
        }
        if (!resolved.Settings.IsLoyaltyEnabled)
        {
            return StatusCode(403, ApiResponse<PublicLoyaltyCustomerCardResponseDto>.Fail("ERR_LOYALTY_SYSTEM_DISABLED", "LOYALTY"));
        }

        var normalizedPhone = NormalizeIraqPhone(request.Phone);
        if (string.IsNullOrWhiteSpace(normalizedPhone))
        {
            return BadRequest(ApiResponse<PublicLoyaltyCustomerCardResponseDto>.Fail("ERR_INVALID_PHONE_NUMBER", "LOYALTY"));
        }

        var tenantId = resolved.Tenant.Id;
        var customer = await _context.Customers
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(c =>
                c.TenantId == tenantId &&
                c.IsActive &&
                !c.IsDefaultCashCustomer &&
                c.Phone != null &&
                (c.Phone == normalizedPhone || c.Phone == request.Phone.Trim()), ct);

        var isNewMember = false;
        var welcomeGranted = 0;

        await using var tx = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            if (customer == null)
            {
                var trimmedName = request.Name?.Trim();
                if (string.IsNullOrWhiteSpace(trimmedName))
                {
                    await tx.RollbackAsync(ct);
                    return BadRequest(ApiResponse<PublicLoyaltyCustomerCardResponseDto>.Fail("ERR_LOYALTY_NAME_REQUIRED_FOR_JOIN", "LOYALTY"));
                }

                isNewMember = true;
                var now = DateTime.UtcNow;
                welcomeGranted = Math.Max(0, resolved.Settings.WelcomeBonusPoints);
                var customerCode = await _sequenceGenerator.NextCodeAsync(tenantId, SequenceEntityType.Customer, ct);
                var memberCode = await _sequenceGenerator.NextCodeAsync(tenantId, SequenceEntityType.LoyaltyCard, ct);
                var cardToken = LoyaltyTokenHelper.GenerateUrlSafeCardToken();

                customer = new Customer
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    Code = customerCode,
                    Name = trimmedName,
                    Phone = normalizedPhone,
                    LoyaltyPointsBalance = welcomeGranted,
                    LoyaltyMemberCode = memberCode,
                    LoyaltyCardToken = cardToken,
                    IsActive = true,
                    IsDefaultCashCustomer = false,
                    CreatedAt = now,
                    UpdatedAt = now
                };
                _context.Customers.Add(customer);

                if (welcomeGranted > 0)
                {
                    _context.LoyaltyTransactions.Add(new LoyaltyTransaction
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        CustomerId = customer.Id,
                        Type = LoyaltyTransactionTypes.WelcomeBonus,
                        PointsChange = welcomeGranted,
                        ProfitBasis = 0m,
                        BalanceAfter = welcomeGranted,
                        Notes = "Welcome bonus on loyalty portal join",
                        CreatedBy = "CustomerPortal",
                        CreatedAt = now
                    });
                }

                await _context.SaveChangesAsync(ct);
            }
            else if (string.IsNullOrWhiteSpace(customer.LoyaltyCardToken) || string.IsNullOrWhiteSpace(customer.LoyaltyMemberCode))
            {
                customer.LoyaltyCardToken ??= LoyaltyTokenHelper.GenerateUrlSafeCardToken();
                customer.LoyaltyMemberCode ??= await _sequenceGenerator.NextCodeAsync(tenantId, SequenceEntityType.LoyaltyCard, ct);
                customer.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync(ct);
            }

            await tx.CommitAsync(ct);
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync(ct);
            _logger.LogError(ex, "Error during lookup-or-join for slug {Slug}", slug);
            return StatusCode(500, ApiResponse<PublicLoyaltyCustomerCardResponseDto>.Fail("ERR_LOYALTY_PORTAL_JOIN_FAILED", "LOYALTY"));
        }

        if (_realtimePublisher != null)
        {
            await _realtimePublisher.PublishTenantEventAsync(tenantId, RealtimeEventTypes.LoyaltyUpdated, customer.Id.ToString(), ct);
            await _realtimePublisher.PublishLoyaltyCustomerEventAsync(tenantId, customer.Id, customer.Id.ToString(), ct);
        }

        var recentTxs = await _context.LoyaltyTransactions
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(lt => lt.TenantId == tenantId && lt.CustomerId == customer.Id)
            .OrderByDescending(lt => lt.CreatedAt)
            .Take(20)
            .Select(lt => new PublicLoyaltyTransactionDto
            {
                Id = lt.Id,
                Type = lt.Type,
                PointsChange = lt.PointsChange,
                BalanceAfter = lt.BalanceAfter,
                Notes = lt.Notes,
                CreatedAt = lt.CreatedAt
            })
            .ToListAsync(ct);

        var activeVouchers = await _context.LoyaltyRedemptionVouchers
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(r => r.Reward)
            .Where(r => r.TenantId == tenantId && r.CustomerId == customer.Id && r.Status == LoyaltyRedemptionStatuses.PendingPickup)
            .OrderByDescending(r => r.CreatedAt)
            .Select(r => new PublicLoyaltyVoucherDto
            {
                Id = r.Id,
                VoucherCode = r.VoucherCode,
                Status = r.Status,
                PointsSpent = r.PointsSpent,
                RewardId = r.RewardId,
                RewardTitle = r.Reward != null ? r.Reward.Title : string.Empty,
                RewardImageUrl = r.Reward != null ? r.Reward.ImageUrl : null,
                CreatedAt = r.CreatedAt
            })
            .ToListAsync(ct);

        var isRewardsCatalogEnabled = resolved.Settings.IsLoyaltyEnabled && resolved.Settings.IsRewardsCatalogEnabled;
        var rewards = isRewardsCatalogEnabled
            ? await _context.LoyaltyRewards
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(r => r.TenantId == tenantId && r.IsActive)
                .OrderBy(r => r.DisplayOrder)
                .ThenBy(r => r.PointsCost)
                .Select(r => new PublicLoyaltyRewardItemDto
                {
                    Id = r.Id,
                    Title = r.Title,
                    Description = r.Description,
                    ImageUrl = r.ImageUrl,
                    PointsCost = r.PointsCost,
                    InStock = r.ProductId == null || _context.WarehouseStocks.IgnoreQueryFilters()
                        .Where(ws => ws.Warehouse != null && ws.Warehouse.TenantId == tenantId && ws.ProductId == r.ProductId.Value)
                        .Sum(ws => ws.Quantity - ws.ReservedQuantity) > 0
                })
                .ToListAsync(ct)
            : new List<PublicLoyaltyRewardItemDto>();

        var currencyEquivalent = resolved.Settings.PointsRedemptionUnit > 0m
            ? Math.Round((customer.LoyaltyPointsBalance / resolved.Settings.PointsRedemptionUnit) * resolved.Settings.CurrencyValuePerUnit, 4)
            : 0m;

        var response = new PublicLoyaltyCustomerCardResponseDto
        {
            IsNewMember = isNewMember,
            WelcomeBonusGranted = welcomeGranted,
            CurrencyEquivalent = Math.Max(0m, currencyEquivalent),
            MinRedeemablePoints = resolved.Settings.MinRedeemablePoints,
            PointsRedemptionUnit = resolved.Settings.PointsRedemptionUnit,
            CurrencyValuePerUnit = resolved.Settings.CurrencyValuePerUnit,
            BrandColorHex = resolved.BrandColorHex,
            AppDisplayName = resolved.AppDisplayName,
            PublicSlug = resolved.EffectiveSlug,
            SessionToken = customer.LoyaltyCardToken ?? string.Empty,
            Card = new PublicLoyaltyCardDto
            {
                StoreName = resolved.Tenant.Name,
                StoreLogo = resolved.LogoUrl,
                CustomerName = customer.Name,
                LoyaltyMemberCode = customer.LoyaltyMemberCode ?? string.Empty,
                LoyaltyCardToken = customer.LoyaltyCardToken ?? string.Empty,
                LoyaltyPointsBalance = customer.LoyaltyPointsBalance,
                PendingLoyaltyPointsBalance = customer.PendingLoyaltyPointsBalance,
                IsLoyaltyEnabled = resolved.Settings.IsLoyaltyEnabled,
                IsRewardsCatalogEnabled = isRewardsCatalogEnabled,
                RecentTransactions = recentTxs,
                ActiveVouchers = activeVouchers,
                Rewards = rewards
            }
        };

        return Ok(ApiResponse<PublicLoyaltyCustomerCardResponseDto>.Ok(response));
    }

    private async Task<PublicLoyaltyCustomerCardResponseDto> BuildCustomerCardResponseAsync(
        ResolvedStoreLoyalty resolved,
        Customer customer,
        bool isNewMember,
        int welcomeGranted,
        CancellationToken ct)
    {
        var tenantId = resolved.Tenant.Id;
        var recentTxs = await _context.LoyaltyTransactions
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(lt => lt.TenantId == tenantId && lt.CustomerId == customer.Id)
            .OrderByDescending(lt => lt.CreatedAt)
            .Take(20)
            .Select(lt => new PublicLoyaltyTransactionDto
            {
                Id = lt.Id,
                Type = lt.Type,
                PointsChange = lt.PointsChange,
                BalanceAfter = lt.BalanceAfter,
                Notes = lt.Notes,
                CreatedAt = lt.CreatedAt
            })
            .ToListAsync(ct);

        var activeVouchers = await _context.LoyaltyRedemptionVouchers
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(r => r.Reward)
            .Where(r => r.TenantId == tenantId && r.CustomerId == customer.Id && r.Status == LoyaltyRedemptionStatuses.PendingPickup)
            .OrderByDescending(r => r.CreatedAt)
            .Select(r => new PublicLoyaltyVoucherDto
            {
                Id = r.Id,
                VoucherCode = r.VoucherCode,
                Status = r.Status,
                PointsSpent = r.PointsSpent,
                RewardId = r.RewardId,
                RewardTitle = r.Reward != null ? r.Reward.Title : string.Empty,
                RewardImageUrl = r.Reward != null ? r.Reward.ImageUrl : null,
                CreatedAt = r.CreatedAt
            })
            .ToListAsync(ct);

        var isRewardsCatalogEnabled = resolved.Settings.IsLoyaltyEnabled && resolved.Settings.IsRewardsCatalogEnabled;
        var rewards = isRewardsCatalogEnabled
            ? await _context.LoyaltyRewards
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(r => r.TenantId == tenantId && r.IsActive)
                .OrderBy(r => r.DisplayOrder)
                .ThenBy(r => r.PointsCost)
                .Select(r => new PublicLoyaltyRewardItemDto
                {
                    Id = r.Id,
                    Title = r.Title,
                    Description = r.Description,
                    ImageUrl = r.ImageUrl,
                    PointsCost = r.PointsCost,
                    InStock = r.ProductId == null || _context.WarehouseStocks.IgnoreQueryFilters()
                        .Where(ws => ws.Warehouse != null && ws.Warehouse.TenantId == tenantId && ws.ProductId == r.ProductId.Value)
                        .Sum(ws => ws.Quantity - ws.ReservedQuantity) > 0
                })
                .ToListAsync(ct)
            : new List<PublicLoyaltyRewardItemDto>();

        var currencyEquivalent = resolved.Settings.PointsRedemptionUnit > 0m
            ? Math.Round((customer.LoyaltyPointsBalance / resolved.Settings.PointsRedemptionUnit) * resolved.Settings.CurrencyValuePerUnit, 4)
            : 0m;

        return new PublicLoyaltyCustomerCardResponseDto
        {
            IsNewMember = isNewMember,
            WelcomeBonusGranted = welcomeGranted,
            CurrencyEquivalent = Math.Max(0m, currencyEquivalent),
            MinRedeemablePoints = resolved.Settings.MinRedeemablePoints,
            PointsRedemptionUnit = resolved.Settings.PointsRedemptionUnit,
            CurrencyValuePerUnit = resolved.Settings.CurrencyValuePerUnit,
            BrandColorHex = resolved.BrandColorHex,
            AppDisplayName = resolved.AppDisplayName,
            PublicSlug = resolved.EffectiveSlug,
            SessionToken = customer.LoyaltyCardToken ?? string.Empty,
            Card = new PublicLoyaltyCardDto
            {
                StoreName = resolved.Tenant.Name,
                StoreLogo = resolved.LogoUrl,
                CustomerName = customer.Name,
                LoyaltyMemberCode = customer.LoyaltyMemberCode ?? string.Empty,
                LoyaltyCardToken = customer.LoyaltyCardToken ?? string.Empty,
                LoyaltyPointsBalance = customer.LoyaltyPointsBalance,
                PendingLoyaltyPointsBalance = customer.PendingLoyaltyPointsBalance,
                IsLoyaltyEnabled = resolved.Settings.IsLoyaltyEnabled,
                IsRewardsCatalogEnabled = isRewardsCatalogEnabled,
                RecentTransactions = recentTxs,
                ActiveVouchers = activeVouchers,
                Rewards = rewards
            }
        };
    }

    private static string NormalizeWesternDigits(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        Span<char> buf = stackalloc char[raw.Length];
        int len = 0;
        foreach (var ch in raw.Trim())
        {
            if (ch >= '0' && ch <= '9') { buf[len++] = ch; }
            else if (ch >= '\u0660' && ch <= '\u0669') { buf[len++] = (char)('0' + (ch - '\u0660')); }
            else if (ch >= '\u06F0' && ch <= '\u06F9') { buf[len++] = (char)('0' + (ch - '\u06F0')); }
        }
        return new string(buf[..len]);
    }

    private static string NormalizeIraqPhone(string? raw)
    {
        var digits = NormalizeWesternDigits(raw);
        if (string.IsNullOrEmpty(digits)) return string.Empty;
        if (digits.StartsWith("00964") && digits.Length >= 15)
        {
            digits = "0" + digits[5..];
        }
        else if (digits.StartsWith("964") && digits.Length >= 13)
        {
            digits = "0" + digits[3..];
        }
        else if (digits.StartsWith("7") && digits.Length == 10)
        {
            digits = "0" + digits;
        }
        return digits.Length >= 10 && digits.Length <= 15 ? digits : string.Empty;
    }
}
