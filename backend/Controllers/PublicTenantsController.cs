using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;

namespace ERP.Warehouse.Api.Controllers;

[AllowAnonymous]
[ApiController]
[Route("api/v1/public/tenants")]
public class PublicTenantsController : ControllerBase
{
    private readonly AppDbContext _dbContext;
    private readonly IConfiguration _configuration;
    private readonly ILogger<PublicTenantsController> _logger;
    private readonly ITenantSequenceGenerator _sequenceGenerator;
    private readonly IRefreshTokenService? _refreshTokenService;
    private readonly IOtpVerificationService? _otpVerificationService;

    public PublicTenantsController(
        AppDbContext dbContext,
        IConfiguration configuration,
        ILogger<PublicTenantsController> logger,
        ITenantSequenceGenerator sequenceGenerator,
        IRefreshTokenService? refreshTokenService = null,
        IOtpVerificationService? otpVerificationService = null)
    {
        _dbContext = dbContext;
        _configuration = configuration;
        _logger = logger;
        _sequenceGenerator = sequenceGenerator;
        _refreshTokenService = refreshTokenService;
        _otpVerificationService = otpVerificationService;
    }

    /// <summary>
    /// GET /api/v1/public/tenants/check-slug/{slug}
    /// Instant real-time verification of tenant slug availability.
    /// </summary>
    [HttpGet("check-slug/{slug}")]
    public async Task<ActionResult> CheckSlugAvailability(string slug)
    {
        if (string.IsNullOrWhiteSpace(slug))
        {
            return BadRequest(new { isAvailable = false, message = "رمز المنشأة مطلوب" });
        }

        var cleanSlug = slug.Trim().ToLowerInvariant();
        if (!Regex.IsMatch(cleanSlug, @"^[a-z0-9_-]{2,30}$"))
        {
            return Ok(new
            {
                isAvailable = false,
                cleanSlug,
                message = "يجب أن يتكون المعرّف من 2-30 حرفاً إنجليزياً أو أرقاماً فقط."
            });
        }

        var isTaken = await _dbContext.Tenants.AnyAsync(t => t.Slug.ToLower() == cleanSlug);
        return Ok(new
        {
            isAvailable = !isTaken,
            cleanSlug,
            message = isTaken 
                ? $"الرمز (@{cleanSlug}) محجوز مسبقاً، يرجى اختيار رمز آخر."
                : $"الرمز (@{cleanSlug}) متاح للاستخدام!"
        });
    }

    /// <summary>
    /// POST /api/v1/public/tenants/register
    /// 100% Automated Self-Service Onboarding.
    /// Executes within a single atomic database transaction to provision tenant,
    /// default warehouse, cash box, and root administrator.
    /// </summary>
    [HttpPost("register")]
    public async Task<ActionResult> RegisterSelfServiceTenant([FromBody] SelfServiceRegisterRequestDto dto, CancellationToken ct = default)
    {
        if (dto == null || string.IsNullOrWhiteSpace(dto.CompanyName))
        {
            return BadRequest(new { success = false, errorCode = "ERR_COMPANY_NAME_REQUIRED" });
        }

        var cleanSlug = DigitNormalizer.ToLatinDigits(dto.Slug ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(cleanSlug) || !Regex.IsMatch(cleanSlug, @"^[a-z0-9_-]{2,30}$"))
        {
            return BadRequest(new { success = false, errorCode = "ERR_INVALID_TENANT_SLUG" });
        }

        if (string.IsNullOrWhiteSpace(dto.AdminFullName))
        {
            return BadRequest(new { success = false, errorCode = "ERR_ADMIN_NAME_REQUIRED" });
        }

        var cleanAdminUsername = AccountValidationHelper.NormalizeUsername(dto.AdminUsername, cleanSlug);
        var (isUsernameValid, usernameErr) = AccountValidationHelper.ValidateUsername(cleanAdminUsername);
        if (!isUsernameValid)
        {
            return BadRequest(new { success = false, errorCode = usernameErr });
        }

        var (isPasswordValid, passwordErr, minLen) = AccountValidationHelper.ValidatePassword(
            dto.AdminPassword,
            AccountValidationHelper.DefaultMinPasswordLength);
        if (!isPasswordValid)
        {
            return BadRequest(new
            {
                success = false,
                errorCode = passwordErr,
                details = new { minLength = minLen }
            });
        }
        var normalizedPassword = AccountValidationHelper.NormalizePassword(dto.AdminPassword);

        var rawContact = AccountValidationHelper.NormalizePhone(dto.ContactInfo);
        var contactIsEmail = !string.IsNullOrWhiteSpace(rawContact) && rawContact.Contains('@');
        string? explicitEmail = contactIsEmail
            ? rawContact!.ToLowerInvariant()
            : (cleanAdminUsername.Contains('@') ? cleanAdminUsername : null);
        string? explicitPhone = !contactIsEmail && !string.IsNullOrWhiteSpace(rawContact)
            ? rawContact
            : (Regex.IsMatch(cleanAdminUsername, @"^[0-9+\-\s()]{6,25}$") ? cleanAdminUsername : null);

        if (!string.IsNullOrWhiteSpace(explicitEmail) && !Regex.IsMatch(explicitEmail, @"^[^\s@]+@[^\s@]+\.[^\s@]+$"))
        {
            return BadRequest(new { success = false, errorCode = "ERR_STAFF_EMAIL_INVALID" });
        }

        if (!AccountValidationHelper.IsValidPhone(explicitPhone))
        {
            return BadRequest(new { success = false, errorCode = "ERR_STAFF_PHONE_INVALID" });
        }

        // 2. Global Uniqueness Checks (Slug, Email, Phone)
        var isSlugTaken = await _dbContext.Tenants.IgnoreQueryFilters().AnyAsync(t => t.Slug.ToLower() == cleanSlug, ct);
        if (isSlugTaken)
        {
            return Conflict(new
            {
                success = false,
                errorCode = "ERR_TENANT_SLUG_TAKEN",
                details = new { slug = cleanSlug }
            });
        }

        if (!string.IsNullOrWhiteSpace(explicitEmail))
        {
            var emailExists = await _dbContext.Users
                .IgnoreQueryFilters()
                .AnyAsync(u => u.Email != null && u.Email.ToLower() == explicitEmail, ct);
            if (emailExists)
            {
                return Conflict(new { success = false, errorCode = "ERR_PHONE_OR_EMAIL_ALREADY_EXISTS" });
            }
        }

        if (!string.IsNullOrWhiteSpace(explicitPhone))
        {
            var existingPhones = await _dbContext.Users
                .IgnoreQueryFilters()
                .Where(u => u.Phone != null && u.Phone != "")
                .Select(u => u.Phone!)
                .ToListAsync(ct);
            if (existingPhones.Any(p => AccountValidationHelper.PhonesMatch(p, explicitPhone)))
            {
                return Conflict(new { success = false, errorCode = "ERR_PHONE_OR_EMAIL_ALREADY_EXISTS" });
            }
        }

        // 3. Atomic Database Transaction Execution
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(ct);

        try
        {
            var trialEndsAt = DateTime.UtcNow.AddDays(14);
            var maxWarehouses = Math.Clamp(dto.MaxWarehouses, 1, 100);
            var maxUsers = Math.Clamp(dto.MaxUsers, 3, 500);

            // Plan tier classification
            var parsedPlan = PlanEntitlementsRegistry.ParsePlan(dto.Plan, SubscriptionPlan.Starter);
            if (string.IsNullOrWhiteSpace(dto.Plan))
            {
                if (maxWarehouses > 5 || maxUsers > 20)
                {
                    parsedPlan = SubscriptionPlan.Enterprise;
                }
                else if (maxWarehouses > 1 || maxUsers > 2)
                {
                    parsedPlan = SubscriptionPlan.Pro;
                }
            }
            var parsedCycle = TenantPlanService.ParseBillingCycle(dto.BillingCycle, BillingCycle.Annual);

            var featuresJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                wms = dto.WmsEnabled,
                pos = dto.PosEnabled
            });

            // Create Tenant
            var tenant = new Tenant
            {
                Id = Guid.NewGuid(),
                Name = dto.CompanyName.Trim(),
                Slug = cleanSlug,
                CountryCode = string.IsNullOrWhiteSpace(dto.CountryCode) ? "IQ" : dto.CountryCode.ToUpperInvariant(),
                Currency = string.IsNullOrWhiteSpace(dto.Currency) ? "IQD" : dto.Currency.ToUpperInvariant(),
                FeaturesEnabled = featuresJson,
                ContactInfo = dto.ContactInfo?.Trim(),
                TrialEndsAt = trialEndsAt,
                ExpiresAt = trialEndsAt,
                SubscriptionExpiresAt = trialEndsAt,
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            PlanEntitlementsRegistry.ApplyPlanToTenant(tenant, parsedPlan, parsedCycle, trialEndsAt);

            await _dbContext.Tenants.AddAsync(tenant);
            // Persist the tenant first: warehouses/cash_boxes have DB foreign keys to tenants
            // that the EF model doesn't know about, so EF can't order these inserts itself.
            await _dbContext.SaveChangesAsync();

            // Create Default Main Branch (BR-01), its dedicated StoreInternal Stock location, and Default Cash Box (CB-01)
            var defaultBranchCode = await _sequenceGenerator.NextCodeAsync(tenant.Id, SequenceEntityType.Branch, ct);
            var mainBranch = new Branch
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
                Code = defaultBranchCode,
                Name = "الفرع الرئيسي",
                City = string.Equals(tenant.CountryCode, "IQ", StringComparison.OrdinalIgnoreCase) ? "بغداد" : null,
                Address = "الفرع الرئيسي - الإدارة المركزية",
                Phone = explicitPhone,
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
                LocationAddress = "الفرع الرئيسي - الإدارة المركزية",
                ManagerName = dto.AdminFullName.Trim(),
                ContactPhone = dto.ContactInfo ?? "+964 770 000 0000",
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };

            await _dbContext.Warehouses.AddAsync(warehouse, ct);
            await _dbContext.SaveChangesAsync(ct);

            // Create Default Cash Box
            var cashBox = new CashBox
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
                BranchId = mainBranch.Id,
                Code = "CB-01",
                Name = "صندوق الكاش الافتراضي (الخزينة الرئيسية)",
                WarehouseId = warehouse.Id,
                Currency = tenant.Currency,
                CurrentBalance = 0.0000m,
                IsDefaultPos = true,
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };

            await _dbContext.CashBoxes.AddAsync(cashBox, ct);

            // Seed the protected system default category ("عام") for the new tenant
            await _dbContext.Categories.AddAsync(new Category
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
                Code = "DEFAULT-GENERAL",
                Name = "عام",
                Description = "التصنيف الافتراضي للنظام (محمي من الحذف)",
                IsDefault = true,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            }, ct);

            mainBranch.DefaultWarehouseId = warehouse.Id;
            mainBranch.DefaultCashBoxId = cashBox.Id;

            // Create Root Administrator User (TenantOwner - immediately active & AllBranches enabled)
            var displayUsername = cleanAdminUsername.Contains('@')
                ? cleanAdminUsername
                : $"{cleanAdminUsername}@{cleanSlug}";

            var hasExplicitEmail = !string.IsNullOrWhiteSpace(explicitEmail);
            var user = new User
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
                Username = cleanAdminUsername,
                PasswordHash = PasswordHasher.Hash(normalizedPassword),
                FullName = dto.AdminFullName.Trim(),
                Email = explicitEmail ?? $"{cleanAdminUsername.Replace(" ", "_")}@{cleanSlug}.zilox.com",
                Phone = explicitPhone,
                Role = UserRole.SuperAdmin,
                BranchId = mainBranch.Id.ToString(),
                DefaultWarehouseId = warehouse.Code,
                AllBranches = true,
                IsActive = true,
                EmailConfirmed = !hasExplicitEmail,
                CreatedAt = DateTime.UtcNow,
                Notes = "Tenant Owner created via Self-Service Registration"
            };

            await _dbContext.Users.AddAsync(user, ct);
            await _dbContext.UserBranches.AddAsync(new UserBranch
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
                UserId = user.Id,
                BranchId = mainBranch.Id,
                CreatedAtUtc = DateTime.UtcNow
            }, ct);

            // Save and Commit Transaction
            await _dbContext.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            _logger.LogInformation("Successfully provisioned tenant {TenantName} ({Slug}) with initial user {Username}",
                tenant.Name, tenant.Slug, displayUsername);

            if (hasExplicitEmail && _otpVerificationService != null)
            {
                var otpIssue = await _otpVerificationService.IssueAndSendAsync(
                    user.Email!,
                    OtpPurpose.EmailVerification,
                    user.FullName,
                    sendEmail: true,
                    ct);

                return Created(string.Empty, new
                {
                    success = true,
                    requiresEmailVerification = true,
                    verificationEmailSent = otpIssue.Success,
                    verificationErrorCode = otpIssue.Success ? null : otpIssue.ErrorCode,
                    email = user.Email,
                    tenant = new
                    {
                        tenant.Id,
                        tenant.Name,
                        tenant.Slug,
                        tenant.CountryCode,
                        tenant.Currency,
                        tenant.Plan,
                        tenant.PlanType,
                        tenant.MaxBranches,
                        tenant.MaxUsers,
                        tenant.TrialEndsAt,
                        tenant.IsActive,
                        tenant.CreatedAt,
                        Features = new { dto.WmsEnabled, dto.PosEnabled }
                    },
                    user = new
                    {
                        user.Id,
                        user.FullName,
                        Username = displayUsername,
                        user.Email,
                        user.EmailConfirmed,
                        user.Role,
                        user.IsActive,
                        DefaultWarehouseId = warehouse.Code
                    },
                    token = (string?)null,
                    redirectUrl = "/verify-email"
                });
            }

            // Generate JWT Token for Immediate Frictionless Login when no explicit email verification is needed
            var token = GenerateOnboardingToken(user, tenant);
            if (_refreshTokenService != null)
            {
                await _refreshTokenService.IssueRefreshCookieAsync(HttpContext, user.Id, tenant.Id, ct: ct);
            }

            return Created(string.Empty, new
            {
                success = true,
                requiresEmailVerification = false,
                tenant = new
                {
                    tenant.Id,
                    tenant.Name,
                    tenant.Slug,
                    tenant.CountryCode,
                    tenant.Currency,
                    tenant.Plan,
                    tenant.PlanType,
                    tenant.MaxBranches,
                    tenant.MaxUsers,
                    tenant.TrialEndsAt,
                    tenant.IsActive,
                    tenant.CreatedAt,
                    Features = new { dto.WmsEnabled, dto.PosEnabled }
                },
                user = new
                {
                    user.Id,
                    user.FullName,
                    Username = displayUsername,
                    user.Email,
                    user.EmailConfirmed,
                    user.Role,
                    user.IsActive,
                    DefaultWarehouseId = warehouse.Code
                },
                token,
                redirectUrl = "/dashboard"
            });
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync(ct);
            _logger.LogError(ex, "Failed to self-register tenant {Slug}", cleanSlug);
            return StatusCode(500, new
            {
                success = false,
                errorCode = "ERR_TENANT_REGISTER_FAILED"
            });
        }
    }

    private string GenerateOnboardingToken(User user, Tenant tenant)
    {
        var key = JwtKeyHelper.CreateSymmetricKey(_configuration);
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(JwtRegisteredClaimNames.UniqueName, $"{user.Username}@{tenant.Slug}"),
            new(ClaimTypes.Name, $"{user.Username}@{tenant.Slug}"),
            new("tenant_id", tenant.Id.ToString()),
            new("tenant_slug", tenant.Slug),
            new("tenant_name", tenant.Name),
            new(ClaimTypes.Role, "SuperAdmin"),
            new("full_name", user.FullName),
            new("branch_id", user.BranchId),
            new("security_stamp", user.SecurityStamp),
            new("tenant_security_stamp", tenant.SecurityStamp),
            new("Permission", Permissions.DashboardView),
            new("Permission", Permissions.InventoryView),
            new("Permission", Permissions.InventoryManage),
            new("Permission", Permissions.InventoryCostPriceView),
            new("Permission", Permissions.TransfersManage),
            new("Permission", Permissions.StockCountsManage),
            new("Permission", Permissions.LogisticsDispatch),
            new("Permission", Permissions.PurchasesManage),
            new("Permission", Permissions.PosTerminalAccess),
            new("Permission", Permissions.ShiftsManage),
            new("Permission", Permissions.InvoicesManage),
            new("Permission", Permissions.ReturnsManage),
            new("Permission", Permissions.FinanceLedger),
            new("Permission", Permissions.CustomersManage),
            new("Permission", Permissions.ReportsExecutive),
            new("Permission", Permissions.SettingsAudit),
            new("Permission", Permissions.Treasury.PartnersManage)
        };

        var tokenDescriptor = new JwtSecurityToken(
            issuer: "ZiloxERP",
            audience: "ZiloxERPWeb",
            claims: claims,
            expires: DateTime.UtcNow.AddHours(24),
            signingCredentials: creds
        );

        return new JwtSecurityTokenHandler().WriteToken(tokenDescriptor);
    }
}

public class SelfServiceRegisterRequestDto
{
    public string CompanyName { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string CountryCode { get; set; } = "IQ";
    public string Currency { get; set; } = "IQD";
    public string? Plan { get; set; } = "Pro";
    public int MaxWarehouses { get; set; } = 1;
    public int MaxUsers { get; set; } = 3;
    public bool WmsEnabled { get; set; } = false;
    public bool PosEnabled { get; set; } = true;
    public string? BillingCycle { get; set; } = "yearly";
    
    // First Admin
    public string AdminFullName { get; set; } = string.Empty;
    public string AdminUsername { get; set; } = "admin";
    public string AdminPassword { get; set; } = string.Empty;
    public string? ContactInfo { get; set; }
}
