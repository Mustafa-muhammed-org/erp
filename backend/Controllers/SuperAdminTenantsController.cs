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
    private readonly AppDbContext _dbContext;
    private readonly ILogger<SuperAdminTenantsController> _logger;

    public SuperAdminTenantsController(
        ITenantFeatureService featureService,
        AppDbContext dbContext,
        ILogger<SuperAdminTenantsController> logger)
    {
        _featureService = featureService;
        _dbContext = dbContext;
        _logger = logger;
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
            var isTrial = t.TrialEndsAt.HasValue && t.TrialEndsAt.Value > now && t.IsActive;
            var status = !t.IsActive
                ? "suspended"
                : isTrial
                    ? "trial"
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
                billingCycle = t.BillingCycleType.ToString(),
                billingCycleType = (int)t.BillingCycleType,
                expiresAt = t.SubscriptionExpiresAt ?? t.ExpiresAt,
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

        var total = items.Count;
        var active = items.Count(x => x.isActive);
        var suspended = total - active;
        var expiringSoon = items.Count(x => x.isActive && x.expiresAt.HasValue && x.expiresAt.Value <= now.AddDays(7));

        return Ok(new
        {
            success = true,
            metrics = new
            {
                totalTenants = total,
                activeTenants = active,
                suspendedTenants = suspended,
                expiringSoonTenants = expiringSoon
            },
            tenants = items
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

            var warehouse = new ERP.Warehouse.Api.Models.Warehouse
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
                Code = "WH-01",
                Name = "المستودع الرئيسي",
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
                Code = "CB-01",
                Name = "الصندوق الرئيسي",
                WarehouseId = warehouse.Id,
                Currency = tenant.Currency,
                CurrentBalance = 0m,
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            await _dbContext.CashBoxes.AddAsync(cashBox, ct);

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
                BranchId = "WH-01",
                DefaultWarehouseId = "WH-01",
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                Notes = "Tenant Owner created by SuperAdmin"
            };
            await _dbContext.Users.AddAsync(owner, ct);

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

