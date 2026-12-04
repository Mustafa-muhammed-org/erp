using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;

namespace ERP.Warehouse.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/super-admin/tenants")]
[Route("api/v1/super-admin/tenants")]
public class SuperAdminTenantsController : ControllerBase
{
    private readonly ITenantFeatureService _featureService;
    private readonly IFeatureGateService _featureGateService;
    private readonly ITenantPlanService _planService;
    private readonly AppDbContext _dbContext;
    private readonly ILogger<SuperAdminTenantsController> _logger;
    private readonly IConfiguration _configuration;
    private readonly ITenantSequenceGenerator _sequenceGenerator;
    private readonly IRealtimeEventPublisher? _realtimePublisher;
    private readonly IRefreshTokenService? _refreshTokenService;
    private readonly ISessionValidationService? _sessionValidationService;

    public SuperAdminTenantsController(
        ITenantFeatureService featureService,
        IFeatureGateService featureGateService,
        ITenantPlanService planService,
        AppDbContext dbContext,
        ILogger<SuperAdminTenantsController> logger,
        IConfiguration configuration,
        ITenantSequenceGenerator sequenceGenerator,
        IRealtimeEventPublisher? realtimePublisher = null,
        IRefreshTokenService? refreshTokenService = null,
        ISessionValidationService? sessionValidationService = null)
    {
        _featureService = featureService;
        _featureGateService = featureGateService;
        _planService = planService;
        _dbContext = dbContext;
        _logger = logger;
        _configuration = configuration;
        _sequenceGenerator = sequenceGenerator;
        _realtimePublisher = realtimePublisher;
        _refreshTokenService = refreshTokenService;
        _sessionValidationService = sessionValidationService;
    }

    private bool IsCallerPlatformSuperAdmin()
    {
        var role = User.FindFirst(ClaimTypes.Role)?.Value ?? User.FindFirst("role")?.Value;
        return string.Equals(role, nameof(UserRole.PlatformSuperAdmin), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// GET /api/super-admin/tenants
    /// Returns ALL PostgreSQL tenants ordered by CreatedAt DESC with active/trial/pending/suspended status.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult> GetAllTenants(CancellationToken ct)
    {
        if (!IsCallerPlatformSuperAdmin())
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                errorCode = "ERR_FORBIDDEN_PERMISSION_DENIED"
            });
        }

        var tenants = await _dbContext.Tenants
            .AsNoTracking()
            .OrderByDescending(t => t.CreatedAt)
            .ToListAsync(ct);

        var userCounts = await _dbContext.Users
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(u => u.TenantId != null && u.IsActive)
            .GroupBy(u => u.TenantId!.Value)
            .Select(g => new { TenantId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.TenantId, x => x.Count, ct);

        var ownerUsernames = await _dbContext.Users
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(u => u.TenantId != null && u.Role == UserRole.SuperAdmin)
            .OrderBy(u => u.CreatedAt)
            .Select(u => new { TenantId = u.TenantId!.Value, u.Username, u.FullName, u.Email, u.Phone })
            .ToListAsync(ct);

        var ownerLookup = ownerUsernames
            .GroupBy(o => o.TenantId)
            .ToDictionary(g => g.Key, g => g.First());

        var branchCounts = await _dbContext.Warehouses
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(w => w.IsActive && w.TenantId != null)
            .GroupBy(w => w.TenantId!.Value)
            .Select(g => new { TenantId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.TenantId, x => x.Count, ct);

        var now = DateTime.UtcNow;
        var items = tenants.Select(t =>
        {
            var effectivePlan = PlanEntitlementsRegistry.ResolveEffectivePlan(t);
            var effectiveCycle = _planService.ResolveEffectiveBillingCycle(t);
            var expiresAt = t.SubscriptionExpiresAt ?? t.ExpiresAt;
            var isTrial = t.IsActive && t.TrialEndsAt.HasValue && t.TrialEndsAt.Value > now;
            var isExpired = t.IsActive && effectiveCycle != BillingCycle.Lifetime && expiresAt.HasValue && expiresAt.Value < now;
            var status = !t.IsActive
                ? "suspended"
                : isTrial
                    ? "trial"
                    : isExpired
                        ? "expired"
                        : "active";

            ownerLookup.TryGetValue(t.Id, out var owner);
            var adminUsername = owner != null
                ? (owner.Username.Contains('@') ? owner.Username : $"{owner.Username}@{t.Slug}")
                : $"admin@{t.Slug}";

            return new
            {
                id = t.Id.ToString(),
                name = t.Name,
                slug = t.Slug,
                countryCode = t.CountryCode,
                currency = t.Currency,
                plan = effectivePlan.ToString(),
                planTier = PlanEntitlementsRegistry.ToCanonicalTierName(effectivePlan),
                planType = (int)effectivePlan,
                billingCycle = effectiveCycle.ToString(),
                billingCycleType = (int)effectiveCycle,
                expiresAt,
                trialEndsAt = t.TrialEndsAt,
                maxBranches = t.MaxBranches,
                maxUsers = t.MaxUsers,
                isActive = t.IsActive,
                status,
                createdAt = t.CreatedAt,
                adminFullName = owner?.FullName ?? string.Empty,
                adminUsername,
                contactInfo = t.ContactInfo ?? owner?.Phone ?? owner?.Email ?? string.Empty,
                businessPreset = t.BusinessPreset.ToString(),
                businessPresetName = BusinessPresetFactory.GetPresetArabicName(t.BusinessPreset),
                features = PlanEntitlementsRegistry.SyncCompanyFeaturesForPlan(t.Features, effectivePlan),
                activeBranchesCount = branchCounts.TryGetValue(t.Id, out var bc) ? bc : 0,
                activeUsersCount = userCounts.TryGetValue(t.Id, out var uc) ? uc : 0
            };
        }).ToList();

        var totalTenants = items.Count;
        var activeCount = items.Count(x => x.status == "active");
        var trialCount = items.Count(x => x.status == "trial");
        var suspendedCount = items.Count(x => x.status == "suspended");
        var expiredCount = items.Count(x => x.status == "expired");
        var expiringSoonCount = items.Count(x =>
            x.isActive &&
            x.billingCycle != nameof(BillingCycle.Lifetime) &&
            x.expiresAt.HasValue &&
            x.expiresAt.Value >= now &&
            x.expiresAt.Value <= now.AddDays(7));
        var totalEmployees = items.Where(x => x.isActive).Sum(x => x.activeUsersCount);
        var totalBranches = items.Where(x => x.isActive).Sum(x => x.activeBranchesCount);

        return Ok(new
        {
            success = true,
            metrics = new
            {
                totalTenants,
                activeTenants = activeCount + trialCount,
                activeCount,
                trialCount,
                expiredCount,
                suspendedTenants = suspendedCount,
                suspendedCount,
                expiringSoonTenants = expiringSoonCount,
                expiringSoonCount,
                totalEmployees,
                totalBranches
            },
            tenants = items
        });
    }

    /// <summary>
    /// GET /api/super-admin/tenants/summary
    /// Authoritative aggregate KPI summary synchronized 1:1 with the tenants directory.
    /// </summary>
    [HttpGet("summary")]
    public async Task<ActionResult> GetTenantsSummary(CancellationToken ct)
    {
        if (!IsCallerPlatformSuperAdmin())
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                errorCode = "ERR_FORBIDDEN_PERMISSION_DENIED"
            });
        }

        var tenants = await _dbContext.Tenants.AsNoTracking().ToListAsync(ct);
        var activeTenantIds = tenants.Where(t => t.IsActive).Select(t => t.Id).ToHashSet();

        var totalEmployees = await _dbContext.Users
            .IgnoreQueryFilters()
            .AsNoTracking()
            .CountAsync(u => u.TenantId != null && u.IsActive && activeTenantIds.Contains(u.TenantId.Value), ct);

        var totalBranches = await _dbContext.Warehouses
            .IgnoreQueryFilters()
            .AsNoTracking()
            .CountAsync(w => w.IsActive && w.TenantId != null && activeTenantIds.Contains(w.TenantId.Value), ct);

        var now = DateTime.UtcNow;
        var activeCount = 0;
        var trialCount = 0;
        var suspendedCount = 0;
        var expiredCount = 0;
        var expiringSoonCount = 0;

        foreach (var t in tenants)
        {
            var cycle = _planService.ResolveEffectiveBillingCycle(t);
            var expiresAt = t.SubscriptionExpiresAt ?? t.ExpiresAt;
            if (!t.IsActive)
            {
                suspendedCount++;
                continue;
            }

            if (t.TrialEndsAt.HasValue && t.TrialEndsAt.Value > now)
            {
                trialCount++;
            }
            else if (cycle != BillingCycle.Lifetime && expiresAt.HasValue && expiresAt.Value < now)
            {
                expiredCount++;
            }
            else
            {
                activeCount++;
            }

            if (cycle != BillingCycle.Lifetime && expiresAt.HasValue && expiresAt.Value >= now && expiresAt.Value <= now.AddDays(7))
            {
                expiringSoonCount++;
            }
        }

        return Ok(new
        {
            success = true,
            summary = new
            {
                totalTenants = tenants.Count,
                activeCount,
                trialCount,
                activeAndTrialCount = activeCount + trialCount,
                expiredCount,
                suspendedCount,
                expiringSoonCount,
                totalEmployees,
                totalBranches
            }
        });
    }

    /// <summary>
    /// POST /api/super-admin/tenants
    /// Atomically creates a tenant, default warehouse, cash box, plan entitlements, and owner user inside one transaction.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult> CreateTenant([FromBody] CreateTenantAdminRequestDto request, CancellationToken ct)
    {
        if (!IsCallerPlatformSuperAdmin())
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                errorCode = "ERR_FORBIDDEN_PERMISSION_DENIED"
            });
        }

        if (request == null || string.IsNullOrWhiteSpace(request.Name))
        {
            return BadRequest(new { success = false, errorCode = "ERR_COMPANY_NAME_REQUIRED" });
        }

        var cleanSlug = DigitNormalizer.ToLatinDigits(request.Slug ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(cleanSlug) || !System.Text.RegularExpressions.Regex.IsMatch(cleanSlug, @"^[a-z0-9_-]{2,30}$"))
        {
            return BadRequest(new { success = false, errorCode = "ERR_INVALID_TENANT_SLUG" });
        }

        if (string.IsNullOrWhiteSpace(request.AdminFullName))
        {
            return BadRequest(new { success = false, errorCode = "ERR_ADMIN_NAME_REQUIRED" });
        }

        var cleanUsername = AccountValidationHelper.NormalizeUsername(request.AdminUsername, cleanSlug);
        var (isUsernameValid, usernameErr) = AccountValidationHelper.ValidateUsername(cleanUsername);
        if (!isUsernameValid)
        {
            return BadRequest(new { success = false, errorCode = usernameErr });
        }

        var (isPwValid, pwErr, minLen) = AccountValidationHelper.ValidatePassword(
            request.AdminPassword,
            AccountValidationHelper.DefaultMinPasswordLength);
        if (!isPwValid)
        {
            return BadRequest(new
            {
                success = false,
                errorCode = pwErr,
                details = new { minLength = minLen }
            });
        }

        var rawContact = AccountValidationHelper.NormalizePhone(request.ContactInfo);
        var contactIsEmail = !string.IsNullOrWhiteSpace(rawContact) && rawContact.Contains('@');
        string? explicitEmail = contactIsEmail
            ? rawContact!.ToLowerInvariant()
            : (cleanUsername.Contains('@') ? cleanUsername : null);
        string? explicitPhone = !contactIsEmail && !string.IsNullOrWhiteSpace(rawContact)
            ? rawContact
            : (System.Text.RegularExpressions.Regex.IsMatch(cleanUsername, @"^[0-9+\-\s()]{6,25}$") ? cleanUsername : null);

        var slugExists = await _dbContext.Tenants.IgnoreQueryFilters().AnyAsync(t => t.Slug.ToLower() == cleanSlug, ct);
        if (slugExists)
        {
            return Conflict(new { success = false, errorCode = "ERR_TENANT_SLUG_TAKEN" });
        }

        if (!string.IsNullOrWhiteSpace(explicitEmail))
        {
            var emailExists = await _dbContext.Users.IgnoreQueryFilters().AnyAsync(u => u.Email != null && u.Email.ToLower() == explicitEmail, ct);
            if (emailExists)
            {
                return Conflict(new { success = false, errorCode = "ERR_PHONE_OR_EMAIL_ALREADY_EXISTS" });
            }
        }

        if (!string.IsNullOrWhiteSpace(explicitPhone))
        {
            var phones = await _dbContext.Users.IgnoreQueryFilters()
                .Where(u => u.Phone != null && u.Phone != "")
                .Select(u => u.Phone!)
                .ToListAsync(ct);
            if (phones.Any(p => AccountValidationHelper.PhonesMatch(p, explicitPhone)))
            {
                return Conflict(new { success = false, errorCode = "ERR_PHONE_OR_EMAIL_ALREADY_EXISTS" });
            }
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(ct);
        try
        {
            var plan = PlanEntitlementsRegistry.ParsePlan(request.Plan, SubscriptionPlan.Pro);
            var cycle = TenantPlanService.ParseBillingCycle(request.BillingCycle, BillingCycle.Annual);
            var isTrial = string.Equals(request.SubscriptionTerm, "trial_14", StringComparison.OrdinalIgnoreCase);
            var expiresAt = cycle == BillingCycle.Lifetime
                ? (DateTime?)null
                : isTrial
                    ? DateTime.UtcNow.AddDays(14)
                    : cycle == BillingCycle.Annual
                        ? DateTime.UtcNow.AddYears(1)
                        : DateTime.UtcNow.AddMonths(1);

            var tenant = new Tenant
            {
                Id = Guid.NewGuid(),
                Name = request.Name.Trim(),
                Slug = cleanSlug,
                CountryCode = string.IsNullOrWhiteSpace(request.CountryCode) ? "IQ" : request.CountryCode.Trim().ToUpperInvariant(),
                Currency = string.IsNullOrWhiteSpace(request.Currency) ? "IQD" : request.Currency.Trim().ToUpperInvariant(),
                ContactInfo = rawContact,
                TrialEndsAt = isTrial ? expiresAt : null,
                ExpiresAt = expiresAt ?? DateTime.UtcNow.AddYears(10),
                SubscriptionExpiresAt = expiresAt,
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            PlanEntitlementsRegistry.ApplyPlanToTenant(tenant, plan, cycle, expiresAt);

            await _dbContext.Tenants.AddAsync(tenant, ct);
            await _dbContext.SaveChangesAsync(ct);

            var defaultBranchCode = await _sequenceGenerator.NextCodeAsync(tenant.Id, SequenceEntityType.Branch, ct);
            var mainBranch = new Branch
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
                Code = defaultBranchCode,
                Name = "الفرع الرئيسي",
                City = string.Equals(tenant.CountryCode, "IQ", StringComparison.OrdinalIgnoreCase) ? "بغداد" : null,
                Address = "الفرع الرئيسي",
                Phone = explicitPhone ?? "+964 770 000 0000",
                IsMainBranch = true,
                IsActive = true,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            };
            await _dbContext.Branches.AddAsync(mainBranch, ct);
            await _dbContext.SaveChangesAsync(ct);

            var defaultWarehouseCode = await _sequenceGenerator.NextCodeAsync(tenant.Id, SequenceEntityType.Warehouse, ct);
            var warehouse = new ERP.Warehouse.Api.Models.Warehouse
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
                BranchId = mainBranch.Id,
                IsStoreInternal = true,
                LocationType = WarehouseLocationType.StoreInternal,
                OwnerBranchId = mainBranch.Id,
                Code = defaultWarehouseCode,
                Type = "STORE",
                Name = $"مخزون {mainBranch.Name}",
                LocationAddress = "الفرع الرئيسي",
                ManagerName = request.AdminFullName.Trim(),
                ContactPhone = explicitPhone ?? "+964 770 000 0000",
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            await _dbContext.Warehouses.AddAsync(warehouse, ct);
            await _dbContext.SaveChangesAsync(ct);

            var cashBox = new CashBox
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
                BranchId = mainBranch.Id,
                Code = "CB-01",
                Name = "الصندوق الرئيسي",
                WarehouseId = warehouse.Id,
                Currency = tenant.Currency,
                CurrentBalance = 0m,
                IsDefaultPos = true,
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            await _dbContext.CashBoxes.AddAsync(cashBox, ct);

            mainBranch.DefaultWarehouseId = warehouse.Id;
            mainBranch.DefaultCashBoxId = cashBox.Id;

            var owner = new User
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
                Username = cleanUsername,
                PasswordHash = PasswordHasher.Hash(AccountValidationHelper.NormalizePassword(request.AdminPassword)),
                FullName = request.AdminFullName.Trim(),
                Email = explicitEmail ?? $"{cleanUsername.Replace(" ", "_")}@{cleanSlug}.zilox.com",
                Phone = explicitPhone,
                Role = UserRole.SuperAdmin,
                BranchId = mainBranch.Id.ToString(),
                DefaultWarehouseId = warehouse.Code,
                AllBranches = true,
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                Notes = "Tenant Owner created by SuperAdmin"
            };
            await _dbContext.Users.AddAsync(owner, ct);
            await _dbContext.UserBranches.AddAsync(new UserBranch
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
                UserId = owner.Id,
                BranchId = mainBranch.Id,
                CreatedAtUtc = DateTime.UtcNow
            }, ct);

            await _dbContext.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            var adminDisplay = cleanUsername.Contains('@') ? cleanUsername : $"{cleanUsername}@{cleanSlug}";
            return Created(string.Empty, new
            {
                success = true,
                tenant = new
                {
                    id = tenant.Id.ToString(),
                    name = tenant.Name,
                    slug = tenant.Slug,
                    countryCode = tenant.CountryCode,
                    currency = tenant.Currency,
                    plan = tenant.PlanType.ToString(),
                    planTier = PlanEntitlementsRegistry.ToCanonicalTierName(tenant.PlanType),
                    billingCycle = tenant.BillingCycleType.ToString(),
                    expiresAt = tenant.SubscriptionExpiresAt ?? tenant.ExpiresAt,
                    trialEndsAt = tenant.TrialEndsAt,
                    maxBranches = tenant.MaxBranches,
                    maxUsers = tenant.MaxUsers,
                    isActive = tenant.IsActive,
                    status = isTrial ? "trial" : "active",
                    createdAt = tenant.CreatedAt,
                    adminFullName = owner.FullName,
                    adminUsername = adminDisplay,
                    contactInfo = tenant.ContactInfo ?? string.Empty,
                    activeBranchesCount = 1,
                    activeUsersCount = 1,
                    features = tenant.Features
                }
            });
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync(ct);
            _logger.LogError(ex, "Failed creating tenant {Slug} by SuperAdmin", cleanSlug);
            return StatusCode(500, new { success = false, errorCode = "ERR_TENANT_REGISTER_FAILED" });
        }
    }

    /// <summary>
    /// GET /api/super-admin/tenants/{id}
    /// Retrieves tenant features, current preset, and operational flags.
    /// </summary>
    [HttpGet("{id}")]
    [HttpGet("{id}/features")]
    public async Task<ActionResult<ApiResponse<TenantFeaturesResponseDto>>> GetTenantFeatures([FromRoute] Guid id, CancellationToken ct)
    {
        var result = await _featureService.GetTenantFeaturesAsync(id, ct);
        if (result == null)
        {
            return NotFound(ApiResponse<TenantFeaturesResponseDto>.Fail("ERR_TENANT_NOT_FOUND", "TENANT"));
        }

        return Ok(ApiResponse<TenantFeaturesResponseDto>.Ok(result));
    }

    /// <summary>
    /// PUT /api/super-admin/tenants/{id}/preset
    /// Selects an industry business preset and applies its operational blueprint immediately.
    /// Updates database and Redis cache synchronously.
    /// </summary>
    [HttpPut("{id}/preset")]
    public async Task<ActionResult<ApiResponse<TenantFeaturesResponseDto>>> ApplyPreset(
        [FromRoute] Guid id,
        [FromBody] ApplyPresetRequestDto request,
        CancellationToken ct)
    {
        try
        {
            var result = await _featureService.ApplyPresetAsync(id, request.Preset, ct);

            // Also update in-memory AuthController SupportedTenants if present (demo resilience)
            AuthController.UpdateTenantFeaturesInMemory(id.ToString(), request.Preset, result.Features);

            if (_realtimePublisher != null && id != Guid.Empty)
            {
                await _realtimePublisher.PublishTenantEventAsync(id, RealtimeEventTypes.EntitlementsUpdated, request.Preset.ToString(), ct);
            }

            return Ok(ApiResponse<TenantFeaturesResponseDto>.Ok(
                result,
                new Dictionary<string, object>
                {
                    { "message", $"تم تطبيق باقة {BusinessPresetFactory.GetPresetArabicName(request.Preset)} بنجاح وتم تحديث الكاش الفوري." },
                    { "preset", request.Preset.ToString() }
                }
            ));
        }
        catch (KeyNotFoundException)
        {
            // If not found in DB, try in-memory demo tenant
            var inMemoryUpdated = AuthController.UpdateTenantFeaturesInMemory(id.ToString(), request.Preset, BusinessPresetFactory.CreateFeatures(request.Preset));
            if (inMemoryUpdated != null)
            {
                var dto = new TenantFeaturesResponseDto
                {
                    TenantId = id,
                    TenantName = inMemoryUpdated.Name,
                    TenantSlug = inMemoryUpdated.Slug,
                    BusinessPreset = inMemoryUpdated.BusinessPreset,
                    BusinessPresetName = BusinessPresetFactory.GetPresetArabicName(inMemoryUpdated.BusinessPreset),
                    Features = inMemoryUpdated.Features,
                    UpdatedAt = DateTime.UtcNow
                };
                await _featureService.CacheFeaturesInRedisAsync(id, dto.Features, ct);
                return Ok(ApiResponse<TenantFeaturesResponseDto>.Ok(dto));
            }

            return NotFound(ApiResponse<TenantFeaturesResponseDto>.Fail("ERR_TENANT_NOT_FOUND", "TENANT"));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed applying business preset for tenant {TenantId}", id);
            return StatusCode(500, ApiResponse<TenantFeaturesResponseDto>.Fail("ERR_SERVER_ERROR", "TENANT"));
        }
    }

    /// <summary>
    /// PUT /api/super-admin/tenants/{id}/features
    /// Customizes specific feature flags individually.
    /// Updates database and Redis cache immediately.
    /// </summary>
    [HttpPut("{id}/features")]
    public async Task<ActionResult<ApiResponse<TenantFeaturesResponseDto>>> UpdateFeatures(
        [FromRoute] Guid id,
        [FromBody] UpdateFeaturesRequestDto request,
        CancellationToken ct)
    {
        try
        {
            var result = await _featureService.UpdateFeaturesAsync(id, request, ct);

            // Also update in-memory AuthController SupportedTenants if present
            AuthController.UpdateTenantFeaturesInMemory(id.ToString(), BusinessPreset.Custom, result.Features);

            if (_realtimePublisher != null && id != Guid.Empty)
            {
                await _realtimePublisher.PublishTenantEventAsync(id, RealtimeEventTypes.EntitlementsUpdated, id.ToString(), ct);
            }

            return Ok(ApiResponse<TenantFeaturesResponseDto>.Ok(
                result,
                new Dictionary<string, object>
                {
                    { "message", "تم تخصيص وحفظ مفاتيح الميزات التشغيلية للمنشأة وتحديث الكاش الفوري." }
                }
            ));
        }
        catch (KeyNotFoundException)
        {
            // Fallback for in-memory demo tenant
            var fallbackFeatures = BusinessPresetFactory.CreateFeatures(BusinessPreset.Custom);
            if (request.EnablePOS.HasValue) fallbackFeatures.EnablePOS = request.EnablePOS.Value;
            if (request.MultiWarehouse.HasValue) fallbackFeatures.MultiWarehouse = request.MultiWarehouse.Value;
            if (request.MaxWarehouses.HasValue) fallbackFeatures.MaxWarehouses = request.MaxWarehouses.Value;
            if (request.EnableInstallments.HasValue) fallbackFeatures.EnableInstallments = request.EnableInstallments.Value;
            var serialToggle = request.EnableSerialTrackingModule ?? request.EnableSerialNumbers;
            if (serialToggle.HasValue) fallbackFeatures.EnableSerialNumbers = serialToggle.Value;
            if (request.EnableVariants.HasValue) fallbackFeatures.EnableVariants = request.EnableVariants.Value;
            if (request.EnableMultiCurrency.HasValue) fallbackFeatures.EnableMultiCurrency = request.EnableMultiCurrency.Value;
            if (request.EnableCreditLimits.HasValue) fallbackFeatures.EnableCreditLimits = request.EnableCreditLimits.Value;
            if (request.EnableBarcodeScales.HasValue) fallbackFeatures.EnableBarcodeScales = request.EnableBarcodeScales.Value;
            if (request.EnableExpiryDates.HasValue) fallbackFeatures.EnableExpiryDates = request.EnableExpiryDates.Value;

            var inMemoryUpdated = AuthController.UpdateTenantFeaturesInMemory(id.ToString(), BusinessPreset.Custom, fallbackFeatures);
            if (inMemoryUpdated != null)
            {
                var dto = new TenantFeaturesResponseDto
                {
                    TenantId = id,
                    TenantName = inMemoryUpdated.Name,
                    TenantSlug = inMemoryUpdated.Slug,
                    BusinessPreset = BusinessPreset.Custom,
                    BusinessPresetName = BusinessPresetFactory.GetPresetArabicName(BusinessPreset.Custom),
                    Features = fallbackFeatures,
                    UpdatedAt = DateTime.UtcNow
                };
                await _featureService.CacheFeaturesInRedisAsync(id, dto.Features, ct);
                return Ok(ApiResponse<TenantFeaturesResponseDto>.Ok(dto));
            }

            return NotFound(ApiResponse<TenantFeaturesResponseDto>.Fail("ERR_TENANT_NOT_FOUND", "TENANT"));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed updating tenant features for {TenantId}", id);
            return StatusCode(500, ApiResponse<TenantFeaturesResponseDto>.Fail("ERR_SERVER_ERROR", "TENANT"));
        }
    }

    /// <summary>
    /// GET /api/super-admin/presets
    /// Returns catalog of all available industry presets with default configurations.
    /// </summary>
    [HttpGet("/api/super-admin/presets")]
    [HttpGet("/api/v1/super-admin/presets")]
    public ActionResult<ApiResponse<List<object>>> GetPresetCatalog()
    {
        var presets = new List<object>
        {
            new
            {
                preset = BusinessPreset.Grocery.ToString(),
                nameAr = BusinessPresetFactory.GetPresetArabicName(BusinessPreset.Grocery),
                nameEn = BusinessPresetFactory.GetPresetEnglishName(BusinessPreset.Grocery),
                features = BusinessPresetFactory.CreateFeatures(BusinessPreset.Grocery)
            },
            new
            {
                preset = BusinessPreset.Electronics.ToString(),
                nameAr = BusinessPresetFactory.GetPresetArabicName(BusinessPreset.Electronics),
                nameEn = BusinessPresetFactory.GetPresetEnglishName(BusinessPreset.Electronics),
                features = BusinessPresetFactory.CreateFeatures(BusinessPreset.Electronics)
            },
            new
            {
                preset = BusinessPreset.Fashion.ToString(),
                nameAr = BusinessPresetFactory.GetPresetArabicName(BusinessPreset.Fashion),
                nameEn = BusinessPresetFactory.GetPresetEnglishName(BusinessPreset.Fashion),
                features = BusinessPresetFactory.CreateFeatures(BusinessPreset.Fashion)
            },
            new
            {
                preset = BusinessPreset.Hardware.ToString(),
                nameAr = BusinessPresetFactory.GetPresetArabicName(BusinessPreset.Hardware),
                nameEn = BusinessPresetFactory.GetPresetEnglishName(BusinessPreset.Hardware),
                features = BusinessPresetFactory.CreateFeatures(BusinessPreset.Hardware)
            },
            new
            {
                preset = BusinessPreset.Wholesale.ToString(),
                nameAr = BusinessPresetFactory.GetPresetArabicName(BusinessPreset.Wholesale),
                nameEn = BusinessPresetFactory.GetPresetEnglishName(BusinessPreset.Wholesale),
                features = BusinessPresetFactory.CreateFeatures(BusinessPreset.Wholesale)
            },
            new
            {
                preset = BusinessPreset.Custom.ToString(),
                nameAr = BusinessPresetFactory.GetPresetArabicName(BusinessPreset.Custom),
                nameEn = BusinessPresetFactory.GetPresetEnglishName(BusinessPreset.Custom),
                features = BusinessPresetFactory.CreateFeatures(BusinessPreset.Custom)
            }
        };

        return Ok(ApiResponse<List<object>>.Ok(presets));
    }

    /// <summary>
    /// POST /api/super-admin/tenants/{id}/renew-or-change-plan
    /// Atomically updates subscription tier, billing cycle, status (active/trial/suspended), and expiry date, syncing feature flags.
    /// </summary>
    [HttpPost("{id:guid}/renew-or-change-plan")]
    public async Task<ActionResult> RenewOrChangePlan(
        [FromRoute] Guid id,
        [FromBody] RenewOrChangePlanRequestDto request,
        CancellationToken ct)
    {
        if (!IsCallerPlatformSuperAdmin())
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { success = false, errorCode = "ERR_FORBIDDEN_PERMISSION_DENIED" });
        }

        var tenant = await _dbContext.Tenants.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (tenant == null)
        {
            return NotFound(new { success = false, errorCode = "ERR_TENANT_NOT_FOUND" });
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(ct);
        try
        {
            var plan = PlanEntitlementsRegistry.ParsePlan(request?.Plan, tenant.PlanType);
            var cycle = TenantPlanService.ParseBillingCycle(request?.BillingCycle, tenant.BillingCycleType);
            DateTime? nextExpiry = cycle == BillingCycle.Lifetime
                ? null
                : request?.ExpiresAt ?? (cycle == BillingCycle.Annual
                    ? DateTime.UtcNow.AddYears(1)
                    : DateTime.UtcNow.AddMonths(1));

            if (nextExpiry.HasValue && nextExpiry.Value.Kind != DateTimeKind.Utc)
            {
                nextExpiry = DateTime.SpecifyKind(nextExpiry.Value, DateTimeKind.Utc);
            }

            var requestedStatus = (request?.Status ?? string.Empty).Trim().ToLowerInvariant();
            if (requestedStatus == "suspended")
            {
                tenant.IsActive = false;
            }
            else if (requestedStatus == "trial")
            {
                tenant.IsActive = true;
                var trialUntil = nextExpiry ?? DateTime.UtcNow.AddDays(14);
                tenant.TrialEndsAt = trialUntil;
                nextExpiry = trialUntil;
            }
            else if (requestedStatus == "active")
            {
                tenant.IsActive = true;
                tenant.TrialEndsAt = null;
            }

            PlanEntitlementsRegistry.ApplyPlanToTenant(tenant, plan, cycle, nextExpiry);
            if (!tenant.IsActive)
            {
                tenant.SecurityStamp = Guid.NewGuid().ToString("N");
            }

            await _dbContext.SaveChangesAsync(ct);

            if (!tenant.IsActive && _refreshTokenService != null)
            {
                await _refreshTokenService.RevokeAllForTenantAsync(tenant.Id, "TENANT_SUSPENDED", ct);
            }

            await transaction.CommitAsync(ct);

            if (!tenant.IsActive && _sessionValidationService != null)
            {
                await _sessionValidationService.FinalizeTenantInvalidationAsync(
                    tenant.Id,
                    isActive: false,
                    tenant.SecurityStamp,
                    "ERR_ACCOUNT_DISABLED",
                    ct);
            }

            await _featureGateService.InvalidateTenantCacheAsync(tenant.Id, tenant.Features);
            if (_realtimePublisher != null && tenant.Id != Guid.Empty)
            {
                await _realtimePublisher.PublishTenantEventAsync(tenant.Id, RealtimeEventTypes.EntitlementsUpdated, plan.ToString(), ct);
            }

            return Ok(new
            {
                success = true,
                tenant = new
                {
                    id = tenant.Id.ToString(),
                    plan = plan.ToString(),
                    planTier = PlanEntitlementsRegistry.ToCanonicalTierName(plan),
                    billingCycle = cycle.ToString(),
                    expiresAt = tenant.SubscriptionExpiresAt ?? tenant.ExpiresAt,
                    trialEndsAt = tenant.TrialEndsAt,
                    isActive = tenant.IsActive,
                    maxBranches = tenant.MaxBranches,
                    maxUsers = tenant.MaxUsers
                }
            });
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync(ct);
            _logger.LogError(ex, "Failed updating plan/renewal for tenant {TenantId}", id);
            return StatusCode(500, new { success = false, errorCode = "ERR_SUBSCRIPTION_UPDATE_FAILED" });
        }
    }

    /// <summary>
    /// PATCH /api/super-admin/tenants/{id}/quotas
    /// Updates custom branch & user quotas on a tenant.
    /// </summary>
    [HttpPatch("{id:guid}/quotas")]
    public async Task<ActionResult> UpdateTenantQuotas(
        [FromRoute] Guid id,
        [FromBody] UpdateTenantQuotasRequestDto request,
        CancellationToken ct)
    {
        if (!IsCallerPlatformSuperAdmin())
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { success = false, errorCode = "ERR_FORBIDDEN_PERMISSION_DENIED" });
        }

        if (request == null || request.MaxBranches < 1 || request.MaxUsers < 1)
        {
            return BadRequest(new { success = false, errorCode = "ERR_INVALID_PAYLOAD" });
        }

        var tenant = await _dbContext.Tenants.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (tenant == null)
        {
            return NotFound(new { success = false, errorCode = "ERR_TENANT_NOT_FOUND" });
        }

        tenant.MaxBranches = request.MaxBranches;
        tenant.MaxUsers = request.MaxUsers;
        var updatedFeatures = tenant.Features?.Clone() ?? new CompanyFeatures();
        updatedFeatures.MaxWarehouses = request.MaxBranches;
        updatedFeatures.MultiWarehouse = request.MaxBranches > 1 || tenant.PlanType == SubscriptionPlan.Enterprise;
        tenant.Features = updatedFeatures;
        tenant.UpdatedAt = DateTime.UtcNow;

        await _dbContext.SaveChangesAsync(ct);
        await _featureGateService.InvalidateTenantCacheAsync(tenant.Id, updatedFeatures);
        if (_realtimePublisher != null && tenant.Id != Guid.Empty)
        {
            await _realtimePublisher.PublishTenantEventAsync(tenant.Id, RealtimeEventTypes.EntitlementsUpdated, tenant.Id.ToString(), ct);
        }

        return Ok(new
        {
            success = true,
            maxBranches = tenant.MaxBranches,
            maxUsers = tenant.MaxUsers
        });
    }

    /// <summary>
    /// PATCH /api/super-admin/tenants/{id}/toggle-status
    /// Toggles tenant active vs suspended status immediately.
    /// </summary>
    [HttpPatch("{id:guid}/toggle-status")]
    public async Task<ActionResult> ToggleTenantStatus([FromRoute] Guid id, CancellationToken ct)
    {
        if (!IsCallerPlatformSuperAdmin())
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { success = false, errorCode = "ERR_FORBIDDEN_PERMISSION_DENIED" });
        }

        var tenant = await _dbContext.Tenants.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (tenant == null)
        {
            return NotFound(new { success = false, errorCode = "ERR_TENANT_NOT_FOUND" });
        }

        await using var tx = await _dbContext.Database.BeginTransactionAsync(ct);

        tenant.IsActive = !tenant.IsActive;
        tenant.SecurityStamp = Guid.NewGuid().ToString("N");
        tenant.UpdatedAt = DateTime.UtcNow;
        await _dbContext.SaveChangesAsync(ct);

        if (!tenant.IsActive && _refreshTokenService != null)
        {
            await _refreshTokenService.RevokeAllForTenantAsync(tenant.Id, "TENANT_SUSPENDED", ct);
        }

        await tx.CommitAsync(ct);

        if (!tenant.IsActive && _sessionValidationService != null)
        {
            await _sessionValidationService.FinalizeTenantInvalidationAsync(
                tenant.Id,
                isActive: false,
                tenant.SecurityStamp,
                "ERR_ACCOUNT_DISABLED",
                ct);
        }

        await _featureGateService.InvalidateTenantCacheAsync(tenant.Id, tenant.Features);
        if (_realtimePublisher != null && tenant.Id != Guid.Empty)
        {
            await _realtimePublisher.PublishTenantEventAsync(tenant.Id, RealtimeEventTypes.EntitlementsUpdated, tenant.Id.ToString(), ct);
        }

        return Ok(new
        {
            success = true,
            isActive = tenant.IsActive
        });
    }

    /// <summary>
    /// POST /api/super-admin/tenants/{id}/reset-owner-password
    /// Issues a single-use 15-minute password reset code for the tenant owner (never sets raw passwords).
    /// </summary>
    [HttpPost("{id:guid}/reset-owner-password")]
    public async Task<ActionResult> ResetOwnerPassword(
        [FromRoute] Guid id,
        CancellationToken ct)
    {
        if (!IsCallerPlatformSuperAdmin())
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { success = false, errorCode = "ERR_FORBIDDEN_PERMISSION_DENIED" });
        }

        var owner = await _dbContext.Users
            .IgnoreQueryFilters()
            .Where(u => u.TenantId == id)
            .OrderBy(u => u.Role == UserRole.SuperAdmin ? 0 : 1)
            .ThenBy(u => u.CreatedAt)
            .FirstOrDefaultAsync(ct);

        if (owner == null)
        {
            return NotFound(new { success = false, errorCode = "ERR_USER_NOT_FOUND" });
        }

        var resetCode = System.Security.Cryptography.RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
        var expiresAt = DateTime.UtcNow.AddMinutes(15);

        await using var tx = await _dbContext.Database.BeginTransactionAsync(ct);

        owner.PasswordResetTokenHash = PasswordHasher.Hash(resetCode);
        owner.PasswordResetExpiresAt = expiresAt;
        owner.MustChangePassword = true;
        owner.SecurityStamp = Guid.NewGuid().ToString("N");

        var adminId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "PlatformSuperAdmin";
        var adminName = User.Identity?.Name ?? "PlatformSuperAdmin";

        _dbContext.AuditLogs.Add(new AuditLog
        {
            TenantId = owner.TenantId,
            UserId = adminId,
            Username = adminName,
            Action = "ADMIN_ISSUED_PASSWORD_RESET",
            EntityName = "users",
            EntityId = owner.Id.ToString(),
            NewValues = System.Text.Json.JsonSerializer.Serialize(new { expiresAt, mustChangePassword = true }),
            Timestamp = DateTimeOffset.UtcNow
        });

        await _dbContext.SaveChangesAsync(ct);

        if (_refreshTokenService != null)
        {
            await _refreshTokenService.RevokeAllForUserAsync(owner.Id, "ADMIN_PASSWORD_RESET_ISSUED", ct);
        }

        await tx.CommitAsync(ct);

        if (_sessionValidationService != null)
        {
            await _sessionValidationService.FinalizeUserInvalidationAsync(
                owner.Id,
                owner.IsActive,
                owner.SecurityStamp,
                owner.TenantId,
                "ERR_SESSION_REVOKED",
                ct);
        }

        return Ok(new
        {
            success = true,
            userId = owner.Id,
            username = owner.Username,
            resetCode,
            expiresAt
        });
    }

    /// <summary>
    /// DELETE /api/super-admin/tenants/{id}
    /// Safe ACID hard-delete of a tenant after confirming exact identifier slug match.
    /// </summary>
    [HttpDelete("{id:guid}")]
    public async Task<ActionResult> DeleteTenant(
        [FromRoute] Guid id,
        [FromQuery] string? confirmationSlug,
        CancellationToken ct)
    {
        if (!IsCallerPlatformSuperAdmin())
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { success = false, errorCode = "ERR_FORBIDDEN_PERMISSION_DENIED" });
        }

        var tenant = await _dbContext.Tenants.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (tenant == null)
        {
            return NotFound(new { success = false, errorCode = "ERR_TENANT_NOT_FOUND" });
        }

        var cleanConfirm = (confirmationSlug ?? string.Empty).Trim().TrimStart('@').ToLowerInvariant();
        if (!string.Equals(cleanConfirm, tenant.Slug.Trim().ToLowerInvariant(), StringComparison.Ordinal))
        {
            return BadRequest(new { success = false, errorCode = "ERR_CONFIRMATION_SLUG_MISMATCH" });
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(ct);
        try
        {
            var users = await _dbContext.Users.IgnoreQueryFilters().Where(u => u.TenantId == id).ToListAsync(ct);
            var userIds = users.Select(u => u.Id).ToList();
            if (userIds.Count > 0)
            {
                var perms = await _dbContext.UserPermissions.Where(p => userIds.Contains(p.UserId)).ToListAsync(ct);
                _dbContext.UserPermissions.RemoveRange(perms);
            }

            var staffUsers = await _dbContext.StaffUsers.IgnoreQueryFilters().Where(s => s.TenantId == id).ToListAsync(ct);
            var cashBoxes = await _dbContext.CashBoxes.IgnoreQueryFilters().Where(c => c.TenantId == id).ToListAsync(ct);
            var warehouses = await _dbContext.Warehouses.IgnoreQueryFilters().Where(w => w.TenantId == id).ToListAsync(ct);
            var payments = await _dbContext.PlatformBillingPayments.Where(p => p.TenantId == id).ToListAsync(ct);

            _dbContext.StaffUsers.RemoveRange(staffUsers);
            _dbContext.Users.RemoveRange(users);
            _dbContext.CashBoxes.RemoveRange(cashBoxes);
            _dbContext.Warehouses.RemoveRange(warehouses);
            _dbContext.PlatformBillingPayments.RemoveRange(payments);
            _dbContext.Tenants.Remove(tenant);

            await _dbContext.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            await _featureGateService.InvalidateTenantCacheAsync(id, null);

            return Ok(new { success = true });
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync(ct);
            _logger.LogError(ex, "Failed deleting tenant {TenantId}", id);
            return StatusCode(500, new { success = false, errorCode = "ERR_TENANT_DELETE_FAILED" });
        }
    }

    /// <summary>
    /// POST /api/super-admin/tenants/{id}/support-session (and legacy /impersonate)
    /// Issues a 30-minute Read-Only support JWT only after verifying the tenant's 6-digit consent code.
    /// </summary>
    [HttpPost("{id:guid}/support-session")]
    [HttpPost("{id:guid}/impersonate")]
    public async Task<ActionResult> ImpersonateTenant(
        [FromRoute] Guid id,
        [FromBody] SupportSessionRequestDto? request,
        CancellationToken ct)
    {
        if (!IsCallerPlatformSuperAdmin())
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { success = false, errorCode = "ERR_FORBIDDEN_PERMISSION_DENIED" });
        }

        var dbTenant = await _dbContext.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id, ct);
        if (dbTenant == null)
        {
            return NotFound(new { success = false, errorCode = "ERR_TENANT_NOT_FOUND" });
        }

        if (!dbTenant.IsActive)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { success = false, errorCode = "ERR_TENANT_SUSPENDED" });
        }

        var now = DateTimeOffset.UtcNow;
        var cleanCode = DigitNormalizer.ToLatinDigits(request?.SupportCode ?? string.Empty).Trim();
        TenantSupportToken? matchedSupportToken = null;

        if (dbTenant.StrictPrivacyLock)
        {
            if (string.IsNullOrWhiteSpace(cleanCode))
            {
                return StatusCode(StatusCodes.Status403Forbidden, new
                {
                    success = false,
                    errorCode = "ERR_SUPPORT_CODE_REQUIRED",
                    domain = "PRIVACY"
                });
            }

            var activeTokens = await _dbContext.TenantSupportTokens
                .IgnoreQueryFilters()
                .Where(t => t.TenantId == dbTenant.Id && t.RevokedAt == null && t.ExpiresAt > now)
                .OrderByDescending(t => t.CreatedAt)
                .ToListAsync(ct);

            matchedSupportToken = activeTokens.FirstOrDefault(t => PasswordHasher.Verify(cleanCode, t.CodeHash));
            if (matchedSupportToken == null)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new
                {
                    success = false,
                    errorCode = "ERR_SUPPORT_CODE_INVALID_OR_EXPIRED",
                    domain = "PRIVACY"
                });
            }

            matchedSupportToken.ConsumedAt ??= now;
        }

        var dbAdmin = await _dbContext.Users.IgnoreQueryFilters().AsNoTracking()
            .Where(u => u.TenantId == dbTenant.Id)
            .OrderBy(u => u.Role == UserRole.SuperAdmin ? 0 : 1)
            .ThenBy(u => u.CreatedAt)
            .FirstOrDefaultAsync(ct);

        var dbProfile = AuthController.BuildDefaultUserProfile(dbAdmin?.Role ?? UserRole.SuperAdmin);
        if (dbAdmin != null)
        {
            dbProfile.Id = dbAdmin.Id.ToString();
            dbProfile.Username = dbAdmin.Username.Contains('@') ? dbAdmin.Username : $"{dbAdmin.Username}@{dbTenant.Slug}";
            dbProfile.FullName = dbAdmin.FullName;
            dbProfile.Email = dbAdmin.Email ?? $"{dbAdmin.Username}@{dbTenant.Slug}.zilox.com";
            dbProfile.BranchId = dbAdmin.BranchId;
            dbProfile.DefaultWarehouseId = dbAdmin.DefaultWarehouseId;
        }
        else
        {
            dbProfile.Username = $"admin@{dbTenant.Slug}";
        }

        dbProfile.TenantId = dbTenant.Id.ToString();
        dbProfile.TenantSlug = dbTenant.Slug;
        dbProfile.TenantName = dbTenant.Name;
        var effectiveImpPlan = PlanEntitlementsRegistry.ResolveEffectivePlan(dbTenant);
        dbProfile.BusinessPreset = dbTenant.BusinessPreset;
        dbProfile.BusinessPresetName = BusinessPresetFactory.GetPresetArabicName(dbTenant.BusinessPreset);
        dbProfile.Features = PlanEntitlementsRegistry.SyncCompanyFeaturesForPlan(dbTenant.Features, effectiveImpPlan);

        var supportAdminId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "PlatformSuperAdmin";
        var supportAdminName = User.Identity?.Name ?? "PlatformSuperAdmin";

        _dbContext.AuditLogs.Add(new AuditLog
        {
            TenantId = dbTenant.Id,
            UserId = supportAdminId,
            Username = supportAdminName,
            Action = "SUPPORT_SESSION_STARTED",
            EntityName = "tenant_support_tokens",
            EntityId = (matchedSupportToken?.Id ?? dbTenant.Id).ToString(),
            NewValues = System.Text.Json.JsonSerializer.Serialize(new
            {
                accessMode = "ReadOnly",
                expiresAt = matchedSupportToken?.ExpiresAt ?? now.AddMinutes(30),
                supportAdmin = supportAdminName
            }),
            Timestamp = now
        });

        await _dbContext.SaveChangesAsync(ct);

        var token = AuthController.GenerateJwtToken(
            dbProfile,
            _configuration,
            isSupportSession: true,
            supportTokenId: matchedSupportToken?.Id,
            lifetime: TimeSpan.FromMinutes(30));

        // Do not issue or preserve a long-lived refresh cookie during a 30-minute Read-Only support session
        _refreshTokenService?.ClearRefreshCookie(HttpContext);

        return Ok(new
        {
            success = true,
            token,
            user = dbProfile,
            accessMode = "ReadOnly",
            expiresAt = matchedSupportToken?.ExpiresAt ?? now.AddMinutes(30)
        });
    }
}

public sealed class RenewOrChangePlanRequestDto
{
    public string? Plan { get; set; }
    public string? BillingCycle { get; set; }
    public string? Status { get; set; }
    public DateTime? ExpiresAt { get; set; }
}

public sealed class UpdateTenantQuotasRequestDto
{
    public int MaxBranches { get; set; }
    public int MaxUsers { get; set; }
}

public sealed class SuperAdminResetPasswordRequestDto
{
    public string NewPassword { get; set; } = string.Empty;
}

public sealed class CreateTenantAdminRequestDto
{
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string CountryCode { get; set; } = "IQ";
    public string Currency { get; set; } = "IQD";
    public string? Plan { get; set; } = "Pro";
    public string? BillingCycle { get; set; } = "Annual";
    public string? SubscriptionTerm { get; set; } = "annual_12";
    public string? ContactInfo { get; set; }
    public string AdminFullName { get; set; } = string.Empty;
    public string AdminUsername { get; set; } = string.Empty;
    public string AdminPassword { get; set; } = string.Empty;
}

