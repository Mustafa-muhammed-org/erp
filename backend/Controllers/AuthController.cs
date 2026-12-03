using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;

namespace ERP.Warehouse.Api.Controllers;

[ApiController]
[Route("api/v1/[controller]")]
public class AuthController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly IConfiguration _configuration;
    private readonly IPlanEntitlementResolver? _entitlementResolver;
    private readonly IRefreshTokenService? _refreshTokenService;
    private readonly ISessionValidationService? _sessionValidationService;
    private readonly IOtpVerificationService? _otpVerificationService;
    private readonly ILogger<AuthController>? _logger;

    public AuthController(
        AppDbContext context,
        IConfiguration configuration,
        IPlanEntitlementResolver? entitlementResolver = null,
        IRefreshTokenService? refreshTokenService = null,
        ISessionValidationService? sessionValidationService = null,
        IOtpVerificationService? otpVerificationService = null,
        ILogger<AuthController>? logger = null)
    {
        _context = context;
        _configuration = configuration;
        _entitlementResolver = entitlementResolver;
        _refreshTokenService = refreshTokenService;
        _sessionValidationService = sessionValidationService;
        _otpVerificationService = otpVerificationService;
        _logger = logger;
    }
    private static readonly List<NavigationPermissionItemDto> FullNavigationSchema = new()
    {
        // Main Dashboard
        new() { Id = "Dashboard", TitleAr = "لوحة القيادة والمؤشرات", TitleEn = "Dashboard & Live KPIs", Path = "/dashboard", RequiredPermission = Permissions.DashboardView, Group = "main" },

        // Warehouses & Stock
        new() { Id = "Inventory & Items", TitleAr = "دليل الأصناف والباركود", TitleEn = "Item Catalog & SKU", Path = "/inventory", RequiredPermission = Permissions.InventoryView, Group = "warehouse" },
        new() { Id = "Transfers & In-Transit", TitleAr = "التحويلات وتتبع الطريق", TitleEn = "Transfers & In-Transit", Path = "/transfers", RequiredPermission = Permissions.TransfersManage, Group = "warehouse", Badge = "1" },
        new() { Id = "Stock Counts", TitleAr = "الجرد المخزني والتسويات", TitleEn = "Stock Auditing", Path = "/stock-counts", RequiredPermission = Permissions.StockCountsManage, Group = "warehouse" },

        // Retail POS & Sales
        new() { Id = "Cloud POS", TitleAr = "نقطة البيع السريعة", TitleEn = "Cloud POS Terminal", Path = "/pos", RequiredPermission = Permissions.PosTerminalAccess, Group = "sales", Badge = "POS" },
        new() { Id = "Shifts & Cash Drawer", TitleAr = "الورديات وإغلاق الصندوق", TitleEn = "Shifts & Z-Reports", Path = "/shifts", RequiredPermission = Permissions.ShiftsManage, Group = "sales", Badge = "Z" },
        new() { Id = "Invoices & Billing", TitleAr = "المبيعات وعروض الأسعار", TitleEn = "Sales Orders & Invoices", Path = "/invoices", RequiredPermission = Permissions.InvoicesManage, Group = "sales" },
        new() { Id = "Returns & Warranty", TitleAr = "المرتجعات وإدارة الضمان", TitleEn = "Returns & Warranty RMA", Path = "/returns", RequiredPermission = Permissions.ReturnsManage, Group = "sales" },

        // Logistics & Supply
        new() { Id = "Delivery & Logistics", TitleAr = "الشحن والمندوبين (COD)", TitleEn = "Delivery & Logistics", Path = "/delivery", RequiredPermission = Permissions.LogisticsDispatch, Group = "logistics", Badge = "COD" },
        new() { Id = "Purchases & POs", TitleAr = "المشتريات وأوامر الشراء", TitleEn = "Purchases & POs", Path = "/purchases", RequiredPermission = Permissions.PurchasesManage, Group = "logistics" },

        // Finance & Customers
        new() { Id = "Customers & Loyalty", TitleAr = "العملاء وبرنامج الولاء", TitleEn = "Customers & Loyalty", Path = "/customers", RequiredPermission = Permissions.CustomersManage, Group = "finance" },
        new() { Id = "Finance & Treasury", TitleAr = "الخزائن وسجل الديون", TitleEn = "Finance, Treasury & Debts", Path = "/finance", RequiredPermission = Permissions.FinanceLedger, Group = "finance" },

        // Reports & System
        new() { Id = "Reports", TitleAr = "التقارير التنفيذية", TitleEn = "Executive Reports", Path = "/reports", RequiredPermission = Permissions.ReportsExecutive, Group = "system" },
        new() { Id = "Settings", TitleAr = "الإعدادات وسجل الرقابة", TitleEn = "Settings & Audit", Path = "/settings", RequiredPermission = Permissions.SettingsAudit, Group = "system" }
    };

    [HttpGet("profile")]
    [HttpGet("me")]
    [HttpGet("/api/auth/profile")]
    [Authorize]
    [HttpGet("/api/auth/me")]
    public async Task<ActionResult<UserProfileDto>> GetCurrentUserProfile()
    {
        var currentUserId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value 
            ?? User.FindFirst("sub")?.Value;
            
        var currentTenantId = User.FindFirst("tenant_id")?.Value 
            ?? User.FindFirst("TenantId")?.Value;
            
        var currentTenantSlug = User.FindFirst("tenant_slug")?.Value;

        // 1. Strict Query in EF Core scoped to UserId and TenantId (IgnoreQueryFilters so global tenant filter cannot hide self/platform profile)
        if (_context != null && !string.IsNullOrWhiteSpace(currentUserId) && Guid.TryParse(currentUserId, out var parsedUserId))
        {
            var query = _context.Users.IgnoreQueryFilters().AsNoTracking().Include(u => u.Tenant).Where(u => u.Id == parsedUserId);
            
            if (!string.IsNullOrWhiteSpace(currentTenantId) && Guid.TryParse(currentTenantId, out var parsedTenantId))
            {
                query = query.Where(u => u.TenantId == parsedTenantId);
            }

            var dbUser = await query.FirstOrDefaultAsync();
            if (dbUser != null)
            {
                if (!dbUser.IsActive)
                {
                    if (_refreshTokenService != null)
                    {
                        await _refreshTokenService.RevokeAllForUserAsync(dbUser.Id, "USER_INACTIVE", HttpContext.RequestAborted);
                        _refreshTokenService.ClearRefreshCookie(HttpContext);
                    }
                    return StatusCode(StatusCodes.Status403Forbidden, new { success = false, errorCode = "ERR_ACCOUNT_INACTIVE" });
                }

                if (dbUser.Tenant != null && !dbUser.Tenant.IsActive)
                {
                    if (_refreshTokenService != null)
                    {
                        await _refreshTokenService.RevokeAllForTenantAsync(dbUser.Tenant.Id, "TENANT_SUSPENDED", HttpContext.RequestAborted);
                        _refreshTokenService.ClearRefreshCookie(HttpContext);
                    }
                    return StatusCode(StatusCodes.Status403Forbidden, new { success = false, errorCode = "ERR_TENANT_SUSPENDED" });
                }

                if (dbUser.Role == UserRole.PlatformSuperAdmin && dbUser.TenantId == null)
                {
                    return Ok(BuildPlatformSuperAdminProfile(dbUser));
                }

                var profile = await BuildLiveDbUserProfileAsync(dbUser, dbUser.Tenant, currentTenantSlug, HttpContext.RequestAborted);
                return Ok(profile);
            }
        }

        // 2. In-Memory Tenant-Scoped Accounts
        if (!string.IsNullOrWhiteSpace(currentTenantSlug))
        {
            var matched = EmployeeAccounts.FirstOrDefault(u => 
                u.TenantSlug.Equals(currentTenantSlug, StringComparison.OrdinalIgnoreCase) && 
                (u.Id == currentUserId || u.Username.Equals(currentUserId, StringComparison.OrdinalIgnoreCase) || u.Username.StartsWith(currentUserId ?? "")));
            
            if (matched != null)
            {
                var tenant = SupportedTenants.FirstOrDefault(t => t.Slug.Equals(currentTenantSlug, StringComparison.OrdinalIgnoreCase));
                var profile = BuildUserProfile(matched.Role, matched);
                profile.TenantName = tenant?.Name ?? (matched.TenantSlug == "m" ? "مؤسسة مصطفى للتجارة والحلول البرمجية" : $"منشأة {matched.TenantSlug}");
                profile.TenantSlug = matched.TenantSlug;
                if (tenant != null)
                {
                    profile.BusinessPreset = tenant.BusinessPreset;
                    profile.BusinessPresetName = BusinessPresetFactory.GetPresetArabicName(tenant.BusinessPreset);
                    profile.Features = tenant.Features ?? BusinessPresetFactory.CreateFeatures(tenant.BusinessPreset);
                }
                return Ok(profile);
            }
        }

        // 3. Fallback from JWT Claims
        var claimRoleStr = User.FindFirst(ClaimTypes.Role)?.Value ?? User.FindFirst("role")?.Value;
        if (Enum.TryParse<UserRole>(claimRoleStr, true, out var claimRole))
        {
            var profile = BuildUserProfile(claimRole);
            var claimName = User.FindFirst(ClaimTypes.Name)?.Value;
            var claimFullName = User.FindFirst("full_name")?.Value ?? User.FindFirst("name")?.Value;
            var claimTenantName = User.FindFirst("tenant_name")?.Value;
            if (!string.IsNullOrWhiteSpace(claimName)) profile.Username = claimName;
            if (!string.IsNullOrWhiteSpace(claimFullName)) profile.FullName = claimFullName;
            if (!string.IsNullOrWhiteSpace(currentUserId)) profile.Id = currentUserId;
            if (!string.IsNullOrWhiteSpace(currentTenantId)) profile.TenantId = currentTenantId;
            if (!string.IsNullOrWhiteSpace(currentTenantSlug)) profile.TenantSlug = currentTenantSlug;
            if (!string.IsNullOrWhiteSpace(claimTenantName)) profile.TenantName = claimTenantName;
            return Ok(profile);
        }

        return Unauthorized(new { message = "غير مصرح - لم يتم العثور على جلسة مستخدم صالحة للمنشأة الحالية" });
    }

    [Authorize]
    [HttpPut("me")]
    [HttpPut("/api/auth/me")]
    [HttpPatch("me")]
    [HttpPatch("/api/auth/me")]
    public async Task<ActionResult> UpdateCurrentUserProfile(
        [FromBody] UpdateCurrentUserProfileRequestDto? request,
        CancellationToken ct = default)
    {
        if (request == null)
        {
            return BadRequest(new { success = false, errorCode = "ERR_INVALID_PAYLOAD", domain = "AUTH" });
        }

        var currentUserId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? User.FindFirst("sub")?.Value;
        var currentTenantId = User.FindFirst("tenant_id")?.Value
            ?? User.FindFirst("TenantId")?.Value;

        if (!Guid.TryParse(currentUserId, out var userGuid) || userGuid == Guid.Empty)
        {
            return Unauthorized(new { success = false, errorCode = "ERR_UNAUTHORIZED", domain = "AUTH" });
        }

        var query = _context.Users
            .IgnoreQueryFilters()
            .Include(u => u.Tenant)
            .Where(u => u.Id == userGuid);

        if (Guid.TryParse(currentTenantId, out var tenantGuid) && tenantGuid != Guid.Empty)
        {
            query = query.Where(u => u.TenantId == tenantGuid);
        }

        var dbUser = await query.FirstOrDefaultAsync(ct);
        if (dbUser == null)
        {
            return NotFound(new { success = false, errorCode = "ERR_USER_NOT_FOUND", domain = "AUTH" });
        }

        if (!dbUser.IsActive)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { success = false, errorCode = "ERR_ACCOUNT_DISABLED", domain = "AUTH" });
        }

        if (dbUser.Tenant != null && !dbUser.Tenant.IsActive)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { success = false, errorCode = "ERR_TENANT_SUSPENDED", domain = "AUTH" });
        }

        if (request.FullName != null)
        {
            var trimmedName = request.FullName.Trim();
            if (string.IsNullOrWhiteSpace(trimmedName))
            {
                return BadRequest(new { success = false, errorCode = "ERR_FULLNAME_REQUIRED", domain = "AUTH" });
            }

            if (trimmedName.Length > 150)
            {
                return BadRequest(new { success = false, errorCode = "ERR_INVALID_FULLNAME", domain = "AUTH" });
            }

            dbUser.FullName = trimmedName;

            if (dbUser.TenantId.HasValue)
            {
                var staffRecord = await _context.StaffUsers
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(s => s.TenantId == dbUser.TenantId.Value && s.Id == dbUser.Id, ct);
                if (staffRecord != null)
                {
                    staffRecord.FullName = trimmedName;
                }
            }
        }

        if (request.AvatarUrl != null)
        {
            var cleanAvatar = request.AvatarUrl.Trim();
            if (cleanAvatar.Length > 1000)
            {
                return BadRequest(new { success = false, errorCode = "ERR_INVALID_AVATAR_URL", domain = "AUTH" });
            }

            dbUser.AvatarUrl = string.IsNullOrEmpty(cleanAvatar) ? null : cleanAvatar;
        }

        _context.AuditLogs.Add(new AuditLog
        {
            TenantId = dbUser.TenantId,
            UserId = dbUser.Id.ToString(),
            Username = dbUser.Username,
            Action = "USER_SELF_PROFILE_UPDATED",
            EntityName = "users",
            EntityId = dbUser.Id.ToString(),
            Timestamp = DateTimeOffset.UtcNow
        });

        await _context.SaveChangesAsync(ct);

        var updatedProfile = dbUser.Role == UserRole.PlatformSuperAdmin && dbUser.TenantId == null
            ? BuildPlatformSuperAdminProfile(dbUser)
            : await BuildLiveDbUserProfileAsync(dbUser, dbUser.Tenant, null, ct);

        return Ok(new
        {
            success = true,
            domain = "AUTH",
            user = updatedProfile
        });
    }

    [Authorize]
    [HttpPost("change-password")]
    [HttpPost("/api/auth/change-password")]
    public async Task<ActionResult> ChangeCurrentUserPassword(
        [FromBody] ChangeOwnPasswordRequestDto? request,
        CancellationToken ct = default)
    {
        if (request == null || string.IsNullOrWhiteSpace(request.CurrentPassword))
        {
            return BadRequest(new { success = false, errorCode = "ERR_CURRENT_PASSWORD_REQUIRED", domain = "AUTH" });
        }

        var (isPwValid, pwErr, minLen) = AccountValidationHelper.ValidatePassword(
            request.NewPassword,
            AccountValidationHelper.DefaultMinPasswordLength);
        if (!isPwValid)
        {
            return BadRequest(new
            {
                success = false,
                errorCode = pwErr ?? "ERR_PASSWORD_TOO_SHORT",
                domain = "AUTH",
                details = new { minLength = minLen }
            });
        }

        var currentUserId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? User.FindFirst("sub")?.Value;
        var currentTenantId = User.FindFirst("tenant_id")?.Value
            ?? User.FindFirst("TenantId")?.Value;

        if (!Guid.TryParse(currentUserId, out var userGuid) || userGuid == Guid.Empty)
        {
            return Unauthorized(new { success = false, errorCode = "ERR_UNAUTHORIZED", domain = "AUTH" });
        }

        var query = _context.Users
            .IgnoreQueryFilters()
            .Include(u => u.Tenant)
            .Where(u => u.Id == userGuid);

        if (Guid.TryParse(currentTenantId, out var tenantGuid) && tenantGuid != Guid.Empty)
        {
            query = query.Where(u => u.TenantId == tenantGuid);
        }

        var dbUser = await query.FirstOrDefaultAsync(ct);
        if (dbUser == null)
        {
            return NotFound(new { success = false, errorCode = "ERR_USER_NOT_FOUND", domain = "AUTH" });
        }

        if (!dbUser.IsActive)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { success = false, errorCode = "ERR_ACCOUNT_DISABLED", domain = "AUTH" });
        }

        if (dbUser.Tenant != null && !dbUser.Tenant.IsActive)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { success = false, errorCode = "ERR_TENANT_SUSPENDED", domain = "AUTH" });
        }

        var normalizedCurrent = AccountValidationHelper.NormalizePassword(request.CurrentPassword);
        var currentPasswordMatches = PasswordHasher.Verify(request.CurrentPassword, dbUser.PasswordHash)
            || (!string.IsNullOrEmpty(normalizedCurrent) && PasswordHasher.Verify(normalizedCurrent, dbUser.PasswordHash));

        if (!currentPasswordMatches)
        {
            return BadRequest(new { success = false, errorCode = "ERR_INVALID_CURRENT_PASSWORD", domain = "AUTH" });
        }

        var cleanNewPassword = AccountValidationHelper.NormalizePassword(request.NewPassword);
        if (PasswordHasher.Verify(cleanNewPassword, dbUser.PasswordHash))
        {
            return BadRequest(new { success = false, errorCode = "ERR_PASSWORD_SAME_AS_CURRENT", domain = "AUTH" });
        }

        var rotatedStamp = Guid.NewGuid().ToString("N");
        var excludeConnectionId = Request.Headers["X-SignalR-Connection-Id"].FirstOrDefault();

        await using var tx = await _context.Database.BeginTransactionAsync(ct);
        dbUser.PasswordHash = PasswordHasher.Hash(cleanNewPassword);
        dbUser.MustChangePassword = false;
        dbUser.PasswordResetTokenHash = null;
        dbUser.PasswordResetExpiresAt = null;
        dbUser.SecurityStamp = rotatedStamp;

        _context.AuditLogs.Add(new AuditLog
        {
            TenantId = dbUser.TenantId,
            UserId = dbUser.Id.ToString(),
            Username = dbUser.Username,
            Action = "USER_SELF_PASSWORD_CHANGED",
            EntityName = "users",
            EntityId = dbUser.Id.ToString(),
            Timestamp = DateTimeOffset.UtcNow
        });

        await _context.SaveChangesAsync(ct);

        if (_refreshTokenService != null)
        {
            await _refreshTokenService.RevokeAllForUserAsync(dbUser.Id, "SELF_PASSWORD_CHANGED", ct);
            await _refreshTokenService.IssueRefreshCookieAsync(HttpContext, dbUser.Id, dbUser.TenantId, ct: ct);
        }

        await tx.CommitAsync(ct);

        if (_sessionValidationService != null)
        {
            await _sessionValidationService.FinalizeUserInvalidationAsync(
                dbUser.Id,
                dbUser.IsActive,
                rotatedStamp,
                dbUser.TenantId,
                "ERR_SESSION_REVOKED",
                ct,
                excludeConnectionId: excludeConnectionId);
        }

        var updatedProfile = dbUser.Role == UserRole.PlatformSuperAdmin && dbUser.TenantId == null
            ? BuildPlatformSuperAdminProfile(dbUser)
            : await BuildLiveDbUserProfileAsync(dbUser, dbUser.Tenant, null, ct);

        var freshToken = GenerateJwtToken(updatedProfile);
        var permittedNav = dbUser.Role == UserRole.PlatformSuperAdmin && dbUser.TenantId == null
            ? new List<NavigationPermissionItemDto>()
            : FullNavigationSchema
                .Where(item => updatedProfile.PermissionsList.Contains(item.RequiredPermission))
                .ToList();

        return Ok(new
        {
            success = true,
            domain = "AUTH",
            token = freshToken,
            expiresAt = DateTime.UtcNow.AddHours(8),
            user = updatedProfile,
            permittedNavigation = permittedNav
        });
    }

    [HttpGet("me/navigation-permissions")]
    public async Task<ActionResult<NavigationPermissionsResponseDto>> GetNavigationPermissions([FromQuery] UserRole? role = null)
    {
        UserProfileDto userProfile;
        var profileResult = await GetCurrentUserProfile();
        if (profileResult.Result is OkObjectResult okResult && okResult.Value is UserProfileDto profileFromToken)
        {
            userProfile = profileFromToken;
        }
        else
        {
            var targetRole = role ?? UserRole.SuperAdmin;
            userProfile = BuildUserProfile(targetRole);
        }

        var permissions = userProfile.PermissionsList;

        var navItems = FullNavigationSchema.Select(item => new NavigationPermissionItemDto
        {
            Id = item.Id,
            TitleAr = item.TitleAr,
            TitleEn = item.TitleEn,
            Path = item.Path,
            RequiredPermission = item.RequiredPermission,
            Group = item.Group,
            Badge = item.Badge,
            IsAllowed = permissions.Contains(item.RequiredPermission)
        }).ToList();

        return Ok(new NavigationPermissionsResponseDto
        {
            User = userProfile,
            NavigationItems = navItems,
            GrantedPermissions = permissions
        });
    }

    // Multi-Tenant Company Registry
    public class TenantRecord
    {
        public string Id { get; set; } = "a1b2c3d4-e5f6-7890-abcd-ef1234567890";
        public string Name { get; set; } = "مؤسسة مصطفى للتجارة والحلول البرمجية";
        public string Slug { get; set; } = "m";
        public string CountryCode { get; set; } = "IQ";
        public string Currency { get; set; } = "IQD";
        public string Plan { get; set; } = "Enterprise";
        public DateTime ExpiresAt { get; set; } = DateTime.UtcNow.AddDays(90);
        public int MaxBranches { get; set; } = 10;
        public int MaxUsers { get; set; } = 30;
        public bool IsActive { get; set; } = true;
        public BusinessPreset BusinessPreset { get; set; } = BusinessPreset.Electronics;
        public CompanyFeatures Features { get; set; } = BusinessPresetFactory.CreateFeatures(BusinessPreset.Electronics);
    }

    public static TenantRecord? GetTenantRecordBySlug(string slug)
    {
        return SupportedTenants.FirstOrDefault(t => t.Slug.Equals(slug, StringComparison.OrdinalIgnoreCase));
    }

    public static TenantRecord? UpdateTenantFeaturesInMemory(string idOrSlug, BusinessPreset preset, CompanyFeatures features)
    {
        var tenant = SupportedTenants.FirstOrDefault(t => 
            t.Id.Equals(idOrSlug, StringComparison.OrdinalIgnoreCase) || 
            t.Slug.Equals(idOrSlug, StringComparison.OrdinalIgnoreCase));
        if (tenant != null)
        {
            tenant.BusinessPreset = preset;
            tenant.Features = features.Clone();
        }
        return tenant;
    }

    private static readonly List<TenantRecord> SupportedTenants = new()
    {
        new() 
        { 
            Id = "a1b2c3d4-e5f6-7890-abcd-ef1234567890", 
            Name = "مؤسسة مصطفى للتجارة والحلول البرمجية", 
            Slug = "m", 
            CountryCode = "IQ",
            Currency = "IQD",
            Plan = "Enterprise",
            ExpiresAt = DateTime.UtcNow.AddDays(120),
            MaxBranches = 10,
            MaxUsers = 30,
            IsActive = true,
            BusinessPreset = BusinessPreset.Electronics,
            Features = BusinessPresetFactory.CreateFeatures(BusinessPreset.Electronics)
        },
        new() 
        { 
            Id = "b2c3d4e5-f6a7-8901-bcde-f12345678901", 
            Name = "شركة بغداد للتجارة والتوكيلات", 
            Slug = "baghdad", 
            CountryCode = "IQ",
            Currency = "IQD",
            Plan = "Enterprise",
            ExpiresAt = DateTime.UtcNow.AddDays(180),
            MaxBranches = 10,
            MaxUsers = 50,
            IsActive = true,
            BusinessPreset = BusinessPreset.Wholesale,
            Features = BusinessPresetFactory.CreateFeatures(BusinessPreset.Wholesale)
        },
        new() 
        { 
            Id = "c3d4e5f6-a7b8-9012-cdef-123456789012", 
            Name = "مجموعة أربيل للتوريدات العامة", 
            Slug = "erbil", 
            CountryCode = "IQ",
            Currency = "USD",
            Plan = "Pro",
            ExpiresAt = DateTime.UtcNow.AddDays(5), // Expiring in 5 days
            MaxBranches = 3,
            MaxUsers = 15,
            IsActive = true,
            BusinessPreset = BusinessPreset.Grocery,
            Features = BusinessPresetFactory.CreateFeatures(BusinessPreset.Grocery)
        },
        new() 
        { 
            Id = "d4e5f6a7-b8c9-0123-def1-234567890123", 
            Name = "شركة البصرة للخدمات اللوجستية (معلقة)", 
            Slug = "basra", 
            CountryCode = "IQ",
            Currency = "IQD",
            Plan = "Starter",
            ExpiresAt = DateTime.UtcNow.AddDays(-2),
            MaxBranches = 1,
            MaxUsers = 5,
            IsActive = false, // Kill Switch suspended
            BusinessPreset = BusinessPreset.Hardware,
            Features = BusinessPresetFactory.CreateFeatures(BusinessPreset.Hardware)
        }
    };

    // Multi-tenant Scoped Employee Accounts Store
    private static readonly List<UserAccountRecord> EmployeeAccounts = new()
    {
        new()
        {
            Id = "USR-MUSTAFA-01",
            FullName = "مصطفى قاسم (المدير العام)",
            Username = "mustafa@m",
            TenantSlug = "m",
            TenantName = "مؤسسة مصطفى للتجارة والحلول البرمجية",
            DefaultWarehouseId = "WH-01",
            PasswordHash = "123",
            Email = "mustafa@m.zilox.com",
            Phone = "+964 770 123 4567",
            Role = UserRole.SuperAdmin,
            BranchId = "ALL",
            BranchName = "كافة الفروع والمستودعات",
            IsActive = true,
            CreatedAt = new DateTime(2026, 1, 1),
            Notes = "مالك النظام والمخول الرئيسي بكافة الصلاحيات"
        },
        new()
        {
            Id = "USR-ADMIN-01",
            FullName = "المدير العام للمنظومة",
            Username = "admin@m",
            TenantSlug = "m",
            TenantName = "مؤسسة مصطفى للتجارة والحلول البرمجية",
            DefaultWarehouseId = "WH-01",
            PasswordHash = "admin123",
            Email = "admin@m.zilox.com",
            Phone = "+964 770 123 4567",
            Role = UserRole.SuperAdmin,
            BranchId = "ALL",
            BranchName = "كافة الفروع والمستودعات",
            IsActive = true,
            CreatedAt = new DateTime(2026, 1, 1),
            Notes = "حساب الإدارة العامة المركزي"
        },
        new()
        {
            Id = "USR-MGR-01",
            FullName = "مدير الفرع",
            Username = "manager@m",
            TenantSlug = "m",
            TenantName = "مؤسسة مصطفى للتجارة والحلول البرمجية",
            DefaultWarehouseId = null,
            PasswordHash = "mgr123",
            Email = "manager@m.zilox.com",
            Phone = "+964 771 234 5678",
            Role = UserRole.BranchManager,
            BranchId = null,
            BranchName = null,
            IsActive = true,
            CreatedAt = new DateTime(2026, 1, 10),
            Notes = "إدارة عمليات الفرع وصالة المبيعات"
        },
        new()
        {
            Id = "USR-ACC-01",
            FullName = "ضرغام خليل (المحاسب المالي)",
            Username = "accountant@m",
            TenantSlug = "m",
            TenantName = "مؤسسة مصطفى للتجارة والحلول البرمجية",
            DefaultWarehouseId = null,
            PasswordHash = "acc123",
            Email = "finance@m.zilox.com",
            Phone = "+964 780 345 6789",
            Role = UserRole.Accountant,
            BranchId = null,
            BranchName = "الإدارة المالية المركزية",
            IsActive = true,
            CreatedAt = new DateTime(2026, 2, 1),
            Notes = "إدارة الحسابات، الخزائن، والتقارير الختامية"
        },
        new()
        {
            Id = "USR-STORE-01",
            FullName = "عمار جاسم (أمين المستودع)",
            Username = "storekeeper@m",
            TenantSlug = "m",
            TenantName = "مؤسسة مصطفى للتجارة والحلول البرمجية",
            DefaultWarehouseId = null,
            PasswordHash = "store123",
            Email = "warehouse@m.zilox.com",
            Phone = "+964 772 456 7890",
            Role = UserRole.Storekeeper,
            BranchId = null,
            BranchName = null,
            IsActive = true,
            CreatedAt = new DateTime(2026, 2, 15),
            Notes = "مسؤول الاستلام والشحن والتحويلات المخزنية"
        },
        new()
        {
            Id = "USR-CASH-01",
            FullName = "حسين ميثم (كاشير الفرع)",
            Username = "cashier@m",
            TenantSlug = "m",
            TenantName = "مؤسسة مصطفى للتجارة والحلول البرمجية",
            DefaultWarehouseId = null,
            PasswordHash = "cash123",
            Email = "cashier@m.zilox.com",
            Phone = "+964 750 567 8901",
            Role = UserRole.Cashier,
            BranchId = null,
            BranchName = null,
            IsActive = true,
            CreatedAt = new DateTime(2026, 3, 1),
            Notes = "كاشير نقطة البيع السريعة والورديات"
        }
    };

    private class UserAccountRecord
    {
        public string Id { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string Username { get; set; } = string.Empty;
        public string TenantId { get; set; } = "a1b2c3d4-e5f6-7890-abcd-ef1234567890";
        public string TenantSlug { get; set; } = "m";
        public string TenantName { get; set; } = "مؤسسة مصطفى للتجارة والحلول البرمجية";
        public string? DefaultWarehouseId { get; set; } = null;
        public string PasswordHash { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string Phone { get; set; } = string.Empty;
        public UserRole Role { get; set; }
        public string? BranchId { get; set; } = null;
        public string? BranchName { get; set; } = null;
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? LastLoginAt { get; set; }
        public string? Notes { get; set; }
    }

    [HttpPost("login")]
    [HttpPost("/api/auth/login")]
    [AllowAnonymous]
    public async Task<ActionResult<LoginResponseDto>> Login([FromBody] LoginRequestDto request, CancellationToken ct = default)
    {
        var rawInput = !string.IsNullOrWhiteSpace(request.Identifier) ? request.Identifier : request.Username;
        var cleanInput = DigitNormalizer.ToLatinDigits(rawInput).Trim();

        if (string.IsNullOrWhiteSpace(cleanInput))
        {
            return BadRequest(new { success = false, errorCode = "ERR_AUTH_IDENTIFIER_REQUIRED" });
        }

        if (string.IsNullOrEmpty(request.Password))
        {
            return BadRequest(new { success = false, errorCode = "ERR_AUTH_PASSWORD_REQUIRED" });
        }

        var lowerInput = cleanInput.ToLowerInvariant();
        var compactPhoneInput = NormalizePhoneDigits(cleanInput);

        // 0. SuperAdmin Platform Owner Check
        if (lowerInput == "superadmin" || lowerInput == "superadmin@platform")
        {
            User? platformDbUser = null;
            if (_context != null)
            {
                platformDbUser = await _context.Users
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(u =>
                        u.TenantId == null &&
                        (u.Username.ToLower() == "superadmin" ||
                         (u.Email != null && u.Email.ToLower() == lowerInput)), ct);
            }

            if (platformDbUser != null)
            {
                if (!PasswordHasher.Verify(request.Password, platformDbUser.PasswordHash))
                {
                    return Unauthorized(new { success = false, errorCode = "ERR_INVALID_CREDENTIALS" });
                }

                if (!platformDbUser.IsActive)
                {
                    return StatusCode(403, new { success = false, errorCode = "ERR_ACCOUNT_INACTIVE" });
                }

                if (PasswordHasher.NeedsRehash(platformDbUser.PasswordHash))
                {
                    platformDbUser.PasswordHash = PasswordHasher.Hash(request.Password);
                }
                platformDbUser.LastLoginAt = DateTime.UtcNow;
                await _context!.SaveChangesAsync(ct);
                return Ok(await BuildPlatformSuperAdminLoginResponseAsync(platformDbUser, ct));
            }

            return Unauthorized(new { success = false, errorCode = "ERR_INVALID_CREDENTIALS" });
        }

        // 1. Database-backed Authentication (PostgreSQL EF Core, bypassing multi-tenant global filter safely)
        if (_context != null)
        {
            if (lowerInput.Contains('@'))
            {
                var atIndex = lowerInput.LastIndexOf('@');
                var prefix = lowerInput[..atIndex].Trim();
                var slugCandidate = lowerInput[(atIndex + 1)..].Trim();

                if (!string.IsNullOrEmpty(prefix) && !string.IsNullOrEmpty(slugCandidate))
                {
                    var dbTenant = await _context.Tenants
                        .IgnoreQueryFilters()
                        .FirstOrDefaultAsync(t => t.Slug.ToLower() == slugCandidate, ct);

                    if (dbTenant != null)
                    {
                        var tenantStatusError = ValidateTenantStatus(dbTenant);
                        if (tenantStatusError != null) return tenantStatusError;

                        var dbUser = await FindTenantUserByIdentifierAsync(dbTenant.Id, prefix, lowerInput, cleanInput, compactPhoneInput, ct);
                        if (dbUser != null)
                        {
                            return await AuthenticateDbUserAsync(dbUser, dbTenant, request.Password, ct);
                        }
                    }
                }
            }

            // Flexible cross-tenant lookup by full Email, exact Username, or Phone (IgnoreQueryFilters before tenant context is established)
            var matchedCandidates = await FindUsersAcrossTenantsAsync(lowerInput, cleanInput, compactPhoneInput, ct);
            if (matchedCandidates.Count > 0)
            {
                var nowUtc = DateTime.UtcNow;
                var verifiedUser = matchedCandidates.FirstOrDefault(u =>
                    PasswordHasher.Verify(request.Password, u.PasswordHash) ||
                    PasswordHasher.Verify(AccountValidationHelper.NormalizePassword(request.Password), u.PasswordHash) ||
                    (!string.IsNullOrEmpty(u.PasswordResetTokenHash) && u.PasswordResetExpiresAt > nowUtc &&
                     PasswordHasher.Verify(request.Password.Trim(), u.PasswordResetTokenHash)));
                if (verifiedUser != null)
                {
                    return await AuthenticateDbUserAsync(verifiedUser, verifiedUser.Tenant, request.Password, ct);
                }

                // Password did not match any matched candidate; preserve status visibility only if single non-suspended tenant? Return generic invalid credentials cleanly
                var firstTenant = matchedCandidates[0].Tenant;
                if (matchedCandidates.Count == 1 && firstTenant != null && !firstTenant.IsActive)
                {
                    return StatusCode(403, new { success = false, errorCode = "ERR_TENANT_SUSPENDED" });
                }

                return Unauthorized(new { success = false, errorCode = "ERR_INVALID_CREDENTIALS" });
            }
        }

        return Unauthorized(new { success = false, errorCode = "ERR_INVALID_CREDENTIALS" });
    }

    private ActionResult? ValidateTenantStatus(Tenant dbTenant)
    {
        if (!dbTenant.IsActive)
        {
            return StatusCode(403, new { success = false, errorCode = "ERR_TENANT_SUSPENDED" });
        }

        if (dbTenant.ExpiresAt.HasValue && dbTenant.ExpiresAt.Value < DateTime.UtcNow)
        {
            return StatusCode(403, new { success = false, errorCode = "ERR_TENANT_SUBSCRIPTION_EXPIRED" });
        }

        return null;
    }

    private async Task<User?> FindTenantUserByIdentifierAsync(
        Guid tenantId,
        string prefix,
        string lowerFullInput,
        string rawTrimmedInput,
        string compactPhoneInput,
        CancellationToken ct)
    {
        var direct = await _context.Users
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(u =>
                u.TenantId == tenantId &&
                (u.Username.ToLower() == prefix ||
                 u.Username.ToLower() == lowerFullInput ||
                 (u.Email != null && u.Email.ToLower() == lowerFullInput) ||
                 (u.Phone != null && u.Phone == rawTrimmedInput)), ct);

        if (direct != null || string.IsNullOrEmpty(compactPhoneInput))
        {
            return direct;
        }

        var phoneCandidates = await _context.Users
            .IgnoreQueryFilters()
            .Where(u => u.TenantId == tenantId && u.Phone != null && u.Phone != "")
            .ToListAsync(ct);

        return phoneCandidates.FirstOrDefault(u => PhonesMatch(u.Phone, compactPhoneInput));
    }

    private async Task<List<User>> FindUsersAcrossTenantsAsync(
        string lowerInput,
        string rawTrimmedInput,
        string compactPhoneInput,
        CancellationToken ct)
    {
        var directMatches = await _context.Users
            .IgnoreQueryFilters()
            .Include(u => u.Tenant)
            .Where(u =>
                (u.Email != null && u.Email.ToLower() == lowerInput) ||
                u.Username.ToLower() == lowerInput ||
                (u.Phone != null && u.Phone == rawTrimmedInput))
            .ToListAsync(ct);

        if (directMatches.Count > 0 || string.IsNullOrEmpty(compactPhoneInput))
        {
            return directMatches;
        }

        var phoneCandidates = await _context.Users
            .IgnoreQueryFilters()
            .Include(u => u.Tenant)
            .Where(u => u.Phone != null && u.Phone != "")
            .ToListAsync(ct);

        return phoneCandidates.Where(u => PhonesMatch(u.Phone, compactPhoneInput)).ToList();
    }

    private async Task<ActionResult<LoginResponseDto>> AuthenticateDbUserAsync(
        User dbUser,
        Tenant? dbTenant,
        string password,
        CancellationToken ct)
    {
        if (dbUser.Role == UserRole.PlatformSuperAdmin && dbUser.TenantId == null)
        {
            if (!PasswordHasher.Verify(password, dbUser.PasswordHash))
            {
                return Unauthorized(new { success = false, errorCode = "ERR_INVALID_CREDENTIALS" });
            }

            if (!dbUser.IsActive)
            {
                return StatusCode(403, new { success = false, errorCode = "ERR_ACCOUNT_INACTIVE" });
            }

            dbUser.LastLoginAt = DateTime.UtcNow;
            await _context.SaveChangesAsync(ct);
            return Ok(await BuildPlatformSuperAdminLoginResponseAsync(dbUser, ct));
        }

        if (dbTenant != null)
        {
            var tenantError = ValidateTenantStatus(dbTenant);
            if (tenantError != null) return tenantError;
        }

        var normalizedPw = AccountValidationHelper.NormalizePassword(password);
        var exactMatch = PasswordHasher.Verify(password, dbUser.PasswordHash);
        var normalizedMatch = !exactMatch && PasswordHasher.Verify(normalizedPw, dbUser.PasswordHash);
        var resetCodeMatch = !exactMatch && !normalizedMatch
            && !string.IsNullOrEmpty(dbUser.PasswordResetTokenHash)
            && dbUser.PasswordResetExpiresAt > DateTime.UtcNow
            && PasswordHasher.Verify(password.Trim(), dbUser.PasswordResetTokenHash);

        if (!exactMatch && !normalizedMatch && !resetCodeMatch)
        {
            return Unauthorized(new { success = false, errorCode = "ERR_INVALID_CREDENTIALS" });
        }

        if (!dbUser.IsActive)
        {
            return StatusCode(403, new { success = false, errorCode = "ERR_ACCOUNT_INACTIVE" });
        }

        if (!dbUser.EmailConfirmed && !string.IsNullOrWhiteSpace(dbUser.Email))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                requiresEmailVerification = true,
                errorCode = "ERR_EMAIL_NOT_VERIFIED",
                domain = "AUTH",
                email = dbUser.Email
            });
        }

        if (dbUser.MustChangePassword || resetCodeMatch)
        {
            var effectiveSlug = (dbTenant ?? dbUser.Tenant)?.Slug;
            var fullIdentifier = !string.IsNullOrWhiteSpace(effectiveSlug) && !dbUser.Username.Contains('@')
                ? $"{dbUser.Username}@{effectiveSlug}"
                : dbUser.Username;
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                requiresPasswordChange = true,
                errorCode = "ERR_PASSWORD_CHANGE_REQUIRED",
                identifier = fullIdentifier
            });
        }

        if (PasswordHasher.NeedsRehash(dbUser.PasswordHash))
        {
            dbUser.PasswordHash = PasswordHasher.Hash(exactMatch ? password : normalizedPw);
        }

        dbUser.LastLoginAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(ct);

        var effectiveTenant = dbTenant ?? dbUser.Tenant;
        return Ok(await IssueAuthenticatedSessionAsync(dbUser, effectiveTenant, ct));
    }

    private async Task<LoginResponseDto> IssueAuthenticatedSessionAsync(
        User dbUser,
        Tenant? effectiveTenant,
        CancellationToken ct)
    {
        if (dbUser.Role == UserRole.PlatformSuperAdmin && dbUser.TenantId == null)
        {
            return await BuildPlatformSuperAdminLoginResponseAsync(dbUser, ct);
        }

        if (_refreshTokenService != null)
        {
            await _refreshTokenService.IssueRefreshCookieAsync(HttpContext, dbUser.Id, dbUser.TenantId, ct: ct);
        }

        var userProfile = await BuildLiveDbUserProfileAsync(dbUser, effectiveTenant, null, ct);

        var token = GenerateJwtToken(userProfile);
        var permittedNav = FullNavigationSchema
            .Where(item => userProfile.PermissionsList.Contains(item.RequiredPermission))
            .ToList();

        return new LoginResponseDto
        {
            Token = token,
            ExpiresAt = DateTime.UtcNow.AddHours(8),
            User = userProfile,
            PermittedNavigation = permittedNav
        };
    }

    [HttpPost("refresh")]
    [HttpPost("/api/auth/refresh")]
    [AllowAnonymous]
    public async Task<ActionResult<LoginResponseDto>> RefreshSession(CancellationToken ct = default)
    {
        if (_refreshTokenService is null)
        {
            return StatusCode(StatusCodes.Status500InternalServerError, new { success = false, errorCode = "ERR_UNKNOWN" });
        }

        var rotation = await _refreshTokenService.RotateFromCookieAsync(HttpContext, ct);
        if (!rotation.Success || rotation.User is null)
        {
            return StatusCode(rotation.HttpStatusCode, new
            {
                success = false,
                errorCode = rotation.ErrorCode ?? "ERR_UNAUTHORIZED",
                domain = rotation.Domain ?? "SECURITY"
            });
        }

        var dbUser = rotation.User;
        if (dbUser.Role == UserRole.PlatformSuperAdmin && dbUser.TenantId == null)
        {
            var platformProfile = BuildPlatformSuperAdminProfile(dbUser);
            var platformToken = GenerateJwtToken(platformProfile);
            return Ok(new LoginResponseDto
            {
                Token = platformToken,
                ExpiresAt = DateTime.UtcNow.AddHours(8),
                User = platformProfile,
                PermittedNavigation = new List<NavigationPermissionItemDto>()
            });
        }

        var profile = await BuildLiveDbUserProfileAsync(dbUser, dbUser.Tenant, null, ct);
        var jwt = GenerateJwtToken(profile);
        var nav = FullNavigationSchema
            .Where(item => profile.PermissionsList.Contains(item.RequiredPermission))
            .ToList();

        return Ok(new LoginResponseDto
        {
            Token = jwt,
            ExpiresAt = DateTime.UtcNow.AddHours(8),
            User = profile,
            PermittedNavigation = nav
        });
    }

    [HttpPost("logout")]
    [HttpPost("/api/auth/logout")]
    [AllowAnonymous]
    public async Task<ActionResult> LogoutSession(CancellationToken ct = default)
    {
        if (_refreshTokenService != null)
        {
            await _refreshTokenService.RevokeCookieTokenAsync(HttpContext, "LOGOUT", ct);
        }

        var rawUserId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value
                        ?? User.FindFirst("sub")?.Value;
        var rawTenantId = User.FindFirst("tenant_id")?.Value
                          ?? User.FindFirst("TenantId")?.Value;
        Guid? tenantGuid = Guid.TryParse(rawTenantId, out var parsedTid) && parsedTid != Guid.Empty ? parsedTid : null;

        if (Guid.TryParse(rawUserId, out var userId) && userId != Guid.Empty)
        {
            if (_sessionValidationService != null)
            {
                var newStamp = await _sessionValidationService.RotateUserStampInTransactionAsync(userId, "LOGOUT", ct);
                await _sessionValidationService.FinalizeUserInvalidationAsync(
                    userId,
                    isActive: true,
                    newStamp,
                    tenantGuid,
                    "ERR_SESSION_REVOKED",
                    ct);
            }
            else if (_refreshTokenService != null)
            {
                await _refreshTokenService.RevokeAllForUserAsync(userId, "LOGOUT", ct);
            }
        }

        return Ok(new { success = true });
    }

    private async Task<UserProfileDto> BuildLiveDbUserProfileAsync(
        User dbUser,
        Tenant? effectiveTenant,
        string? fallbackTenantSlug,
        CancellationToken ct)
    {
        var userProfile = BuildUserProfile(dbUser.Role);
        userProfile.Id = dbUser.Id.ToString();
        userProfile.Username = effectiveTenant != null && !dbUser.Username.Contains('@')
            ? $"{dbUser.Username}@{effectiveTenant.Slug}"
            : (!string.IsNullOrWhiteSpace(fallbackTenantSlug) && !dbUser.Username.Contains('@')
                ? $"{dbUser.Username}@{fallbackTenantSlug}"
                : dbUser.Username);
        userProfile.FullName = dbUser.FullName;
        userProfile.Email = dbUser.Email ?? $"{dbUser.Username}@{(effectiveTenant?.Slug ?? fallbackTenantSlug ?? "zilox")}.zilox.com";
        userProfile.Role = dbUser.Role;
        userProfile.BranchId = dbUser.BranchId;
        userProfile.BranchName = dbUser.BranchId == "ALL" ? "كافة الفروع والمستودعات" : (string.IsNullOrWhiteSpace(dbUser.BranchId) ? null : $"فرع {dbUser.BranchId}");
        userProfile.TenantId = effectiveTenant?.Id.ToString() ?? dbUser.TenantId?.ToString() ?? string.Empty;
        userProfile.TenantSlug = effectiveTenant?.Slug ?? fallbackTenantSlug ?? string.Empty;
        userProfile.TenantName = effectiveTenant?.Name ?? string.Empty;
        userProfile.DefaultWarehouseId = dbUser.DefaultWarehouseId;
        userProfile.AvatarUrl = dbUser.AvatarUrl;
        userProfile.EmailConfirmed = dbUser.EmailConfirmed;
        userProfile.SecurityStamp = dbUser.SecurityStamp;

        if (effectiveTenant != null)
        {
            userProfile.TenantSecurityStamp = effectiveTenant.SecurityStamp;
            var effectivePlan = PlanEntitlementsRegistry.ResolveEffectivePlan(effectiveTenant);
            effectiveTenant.PlanType = effectivePlan;
            effectiveTenant.Plan = PlanEntitlementsRegistry.ToCanonicalTierName(effectivePlan);
            userProfile.BusinessPreset = effectiveTenant.BusinessPreset;
            userProfile.BusinessPresetName = BusinessPresetFactory.GetPresetArabicName(effectiveTenant.BusinessPreset);
            userProfile.Features = PlanEntitlementsRegistry.SyncCompanyFeaturesForPlan(effectiveTenant.Features, effectivePlan);
            userProfile.Entitlements = (_entitlementResolver ?? new PlanEntitlementResolver(_context)).ResolveForTenant(effectiveTenant);

            var allBranchesFlag = dbUser.AllBranches
                || dbUser.Role == UserRole.SuperAdmin
                || string.Equals(dbUser.BranchId, "ALL", StringComparison.OrdinalIgnoreCase);

            var activeBranches = await _context.Branches
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(b => b.TenantId == effectiveTenant.Id && b.IsActive)
                .OrderByDescending(b => b.IsMainBranch)
                .ThenBy(b => b.Code)
                .Select(b => new UserBranchSummaryDto(
                    b.Id,
                    b.Code,
                    b.Name,
                    b.IsMainBranch,
                    b.IsActive,
                    b.DefaultWarehouseId,
                    b.DefaultCashBoxId,
                    b.AllowLinkedWarehouseSales))
                .ToListAsync(ct);

            List<UserBranchSummaryDto> accessibleBranches;
            if (allBranchesFlag)
            {
                accessibleBranches = activeBranches;
            }
            else
            {
                var assignedIds = await _context.UserBranches
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(ub => ub.TenantId == effectiveTenant.Id && ub.UserId == dbUser.Id)
                    .Select(ub => ub.BranchId)
                    .ToListAsync(ct);
                var assignedSet = assignedIds.ToHashSet();
                accessibleBranches = activeBranches.Where(b => assignedSet.Contains(b.Id)).ToList();
            }

            userProfile.AllBranches = allBranchesFlag;
            userProfile.AssignedBranchIds = accessibleBranches.Select(b => b.Id).ToList();
            userProfile.AssignedWarehouseIds = allBranchesFlag
                ? new List<Guid>()
                : await _context.UserWarehouses
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Join(
                        _context.Warehouses.IgnoreQueryFilters().AsNoTracking().Where(w => w.TenantId == effectiveTenant.Id && w.IsActive),
                        uw => uw.WarehouseId,
                        w => w.Id,
                        (uw, w) => new { uw.TenantId, uw.UserId, uw.WarehouseId })
                    .Where(x => x.TenantId == effectiveTenant.Id && x.UserId == dbUser.Id)
                    .Select(x => x.WarehouseId)
                    .Distinct()
                    .ToListAsync(ct);
            userProfile.Branches = accessibleBranches;
            userProfile.ActiveBranchId = accessibleBranches.FirstOrDefault(b =>
                    !string.IsNullOrWhiteSpace(dbUser.BranchId) &&
                    (string.Equals(b.Id.ToString(), dbUser.BranchId, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(b.Code, dbUser.BranchId, StringComparison.OrdinalIgnoreCase)))?.Id
                ?? accessibleBranches.FirstOrDefault(b => b.IsMainBranch)?.Id
                ?? accessibleBranches.FirstOrDefault()?.Id;
        }

        var dbPermissions = await _context.UserPermissions
            .IgnoreQueryFilters()
            .Where(up => up.UserId == dbUser.Id)
            .Select(up => up.PermissionCode)
            .ToListAsync(ct);

        if (dbPermissions != null && dbPermissions.Count > 0)
        {
            userProfile.PermissionsList = dbPermissions;
        }

        return userProfile;
    }

    private UserProfileDto BuildPlatformSuperAdminProfile(User? platformDbUser) =>
        new()
        {
            Id = platformDbUser?.Id.ToString() ?? "00000000-0000-0000-0000-000000000001",
            Username = "superadmin",
            FullName = platformDbUser?.FullName ?? "المدير العام للمنصة (SaaS Platform Owner)",
            Email = platformDbUser?.Email ?? "owner@zilox.cloud",
            Role = UserRole.PlatformSuperAdmin,
            RoleNameAr = "مالك المنصة (SaaS Super Admin)",
            RoleNameEn = "Platform Super Admin",
            BranchId = "PLATFORM",
            BranchName = "SaaS Platform Control Plane",
            DefaultWarehouseId = "PLATFORM",
            TenantId = string.Empty,
            TenantSlug = string.Empty,
            TenantName = "ZiloX SaaS Control Plane",
            AssignedBranches = new List<string>(),
            PermissionsList = new List<string> { "Permissions.Platform.ControlPlane" },
            DefaultRoute = "/super-admin/tenants",
            CanViewCostPrice = false,
            IsReadOnlyCatalog = true,
            AvatarUrl = platformDbUser?.AvatarUrl,
            EmailConfirmed = platformDbUser?.EmailConfirmed ?? true,
            SecurityStamp = platformDbUser?.SecurityStamp,
            BusinessPreset = BusinessPreset.Custom,
            BusinessPresetName = "لوحة تحكم المنصة",
            Features = new CompanyFeatures
            {
                EnablePOS = true,
                MultiWarehouse = true,
                MaxWarehouses = 99,
                EnableInstallments = true,
                EnableSerialNumbers = true,
                EnableVariants = true,
                EnableMultiCurrency = true,
                EnableCreditLimits = true,
                EnableBarcodeScales = true,
                EnableExpiryDates = true
            }
        };

    private async Task<LoginResponseDto> BuildPlatformSuperAdminLoginResponseAsync(User? platformDbUser, CancellationToken ct = default)
    {
        var superAdminProfile = BuildPlatformSuperAdminProfile(platformDbUser);

        if (_refreshTokenService != null && platformDbUser != null)
        {
            await _refreshTokenService.IssueRefreshCookieAsync(HttpContext, platformDbUser.Id, null, ct: ct);
        }

        var platformToken = GenerateJwtToken(superAdminProfile);
        return new LoginResponseDto
        {
            Token = platformToken,
            ExpiresAt = DateTime.UtcNow.AddHours(8),
            User = superAdminProfile,
            PermittedNavigation = new List<NavigationPermissionItemDto>()
        };
    }

    private static string NormalizePhoneDigits(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var latin = DigitNormalizer.ToLatinDigits(raw);
        var sb = new StringBuilder(latin.Length);
        foreach (char c in latin)
        {
            if (char.IsDigit(c)) sb.Append(c);
        }
        return sb.Length >= 7 ? sb.ToString() : string.Empty;
    }

    private static bool PhonesMatch(string? storedPhone, string compactInputDigits)
    {
        if (string.IsNullOrWhiteSpace(storedPhone) || string.IsNullOrEmpty(compactInputDigits))
            return false;

        var storedDigits = NormalizePhoneDigits(storedPhone);
        if (string.IsNullOrEmpty(storedDigits)) return false;

        if (storedDigits == compactInputDigits) return true;

        // Handle local vs international prefix differences (e.g. 07701234567 vs +9647701234567)
        var sTrim = storedDigits.TrimStart('0');
        var iTrim = compactInputDigits.TrimStart('0');
        if (sTrim == iTrim) return true;

        if (storedDigits.Length >= 10 && compactInputDigits.Length >= 10)
        {
            return storedDigits[^10..] == compactInputDigits[^10..];
        }

        return false;
    }

    [HasPermission(ERP.Warehouse.Api.Domain.Constants.Permissions.System.UsersManage)]
    [HttpGet("users")]
    public ActionResult<IEnumerable<UserAccountDto>> GetAllUsers()
    {
        var users = EmployeeAccounts.Select(u => new UserAccountDto
        {
            Id = u.Id,
            FullName = u.FullName,
            Username = u.Username.Contains('@') ? u.Username : $"{u.Username}@{u.TenantSlug}",
            TenantSlug = u.TenantSlug,
            TenantName = u.TenantName,
            Email = u.Email,
            Phone = u.Phone,
            Role = u.Role,
            RoleNameAr = GetRoleArabicName(u.Role),
            BranchId = u.BranchId,
            BranchName = u.BranchName,
            IsActive = u.IsActive,
            CreatedAt = u.CreatedAt,
            LastLoginAt = u.LastLoginAt,
            Notes = u.Notes
        }).ToList();

        return Ok(users);
    }

    [HasPermission(ERP.Warehouse.Api.Domain.Constants.Permissions.System.UsersManage)]
    [HttpPost("users")]
    public ActionResult<UserAccountDto> CreateUserAccount([FromBody] CreateUserAccountRequestDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Username) || string.IsNullOrWhiteSpace(dto.FullName))
        {
            return BadRequest(new { message = "اسم المستخدم والاسم الكامل مطلوبان" });
        }

        if (dto.Role == UserRole.SuperAdmin)
        {
            return BadRequest(new { message = "لا يمكن إنشاء حساب مدير عام آخر. مالك المنظومة واحد فقط وغير قابل للتكرار." });
        }

        var rawUsername = dto.Username.Split('@')[0].Trim().ToLowerInvariant();
        var targetTenantSlug = (!string.IsNullOrWhiteSpace(dto.TenantSlug) ? dto.TenantSlug.Trim().ToLowerInvariant() : "m");
        var fullUsername = $"{rawUsername}@{targetTenantSlug}";

        // Multi-tenant composite uniqueness check: UNIQUE(tenant_id, LOWER(username))
        if (EmployeeAccounts.Any(u => 
            u.TenantSlug.ToLowerInvariant() == targetTenantSlug && 
            u.Username.Split('@')[0].Trim().ToLowerInvariant() == rawUsername))
        {
            return Conflict(new { message = $"اسم المستخدم ({fullUsername}) مسجل مسبقاً في هذه الشركة، يرجى اختيار اسم مستخدم آخر." });
        }

        var newRecord = new UserAccountRecord
        {
            Id = $"USR-{DateTime.UtcNow.Ticks % 100000:D5}",
            FullName = dto.FullName.Trim(),
            Username = fullUsername,
            TenantSlug = targetTenantSlug,
            TenantName = "مؤسسة مصطفى للتجارة والحلول البرمجية",
            DefaultWarehouseId = dto.BranchId,
            PasswordHash = string.IsNullOrWhiteSpace(dto.Password) ? "123456" : dto.Password,
            Email = dto.Email ?? $"{rawUsername}@{targetTenantSlug}.zilox.com",
            Phone = dto.Phone ?? string.Empty,
            Role = dto.Role,
            BranchId = dto.BranchId,
            BranchName = GetBranchName(dto.BranchId),
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            Notes = dto.Notes
        };

        EmployeeAccounts.Add(newRecord);

        return CreatedAtAction(nameof(GetAllUsers), new UserAccountDto
        {
            Id = newRecord.Id,
            FullName = newRecord.FullName,
            Username = newRecord.Username,
            TenantSlug = newRecord.TenantSlug,
            TenantName = newRecord.TenantName,
            Email = newRecord.Email,
            Phone = newRecord.Phone,
            Role = newRecord.Role,
            RoleNameAr = GetRoleArabicName(newRecord.Role),
            BranchId = newRecord.BranchId,
            BranchName = newRecord.BranchName,
            IsActive = newRecord.IsActive,
            CreatedAt = newRecord.CreatedAt,
            Notes = newRecord.Notes
        });
    }

    [HasPermission(ERP.Warehouse.Api.Domain.Constants.Permissions.System.UsersManage)]
    [HttpPut("users/{id}/toggle-status")]
    public ActionResult ToggleUserStatus(string id)
    {
        var user = EmployeeAccounts.FirstOrDefault(u => u.Id == id);
        if (user == null) return NotFound(new { message = "المستخدم غير موجود" });

        if (user.Role == UserRole.SuperAdmin || user.Id == "USR-ADMIN-01")
        {
            return BadRequest(new { message = "حساب المدير العام / مالك المنظومة محمي ولا يمكن تعطيله نهائياً." });
        }

        user.IsActive = !user.IsActive;
        return Ok(new { message = user.IsActive ? "تم تفعيل الحساب بنجاح" : "تم تعطيل الحساب بنجاح", isActive = user.IsActive });
    }

    [HasPermission(ERP.Warehouse.Api.Domain.Constants.Permissions.System.UsersManage)]
    [HttpPut("users/{id}/reset-password")]
    public ActionResult ResetUserPassword(string id, [FromBody] ResetPasswordRequestDto dto)
    {
        var user = EmployeeAccounts.FirstOrDefault(u => u.Id == id);
        if (user == null) return NotFound(new { message = "المستخدم غير موجود" });

        if (user.Role == UserRole.SuperAdmin || user.Id == "USR-ADMIN-01")
        {
            return BadRequest(new { message = "لا يمكن إعادة تعيين كلمة مرور المالك الرئيسي إلا من خلال حسابه الشخصي." });
        }

        var (isPwValid, pwErr, minLen) = AccountValidationHelper.ValidatePassword(
            dto.NewPassword,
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

        user.PasswordHash = AccountValidationHelper.NormalizePassword(dto.NewPassword);
        return Ok(new { success = true });
    }

    [HttpDelete("users/{id}")]
    public ActionResult DeleteUser(string id)
    {
        var user = EmployeeAccounts.FirstOrDefault(u => u.Id == id);
        if (user == null) return NotFound(new { message = "المستخدم غير موجود" });

        if (user.Role == UserRole.SuperAdmin || user.Id == "USR-ADMIN-01")
        {
            return BadRequest(new { message = "حساب المدير العام ومالك المنظومة محمي ولا يمكن حذفه إطلاقاً." });
        }

        EmployeeAccounts.Remove(user);
        return Ok(new { message = "تم حذف حساب المستخدم بنجاح" });
    }


    [HttpGet("roles")]
    public ActionResult<IEnumerable<object>> GetRoles()
    {
        var roles = new[]
        {
            new { Role = UserRole.SuperAdmin, NameAr = "المدير العام / صاحب العمل", NameEn = "Super Admin (Owner)", DefaultRoute = "/dashboard" },
            new { Role = UserRole.BranchManager, NameAr = "مدير الفرع / المشرف", NameEn = "Branch Manager", DefaultRoute = "/dashboard" },
            new { Role = UserRole.Accountant, NameAr = "المحاسب المالي", NameEn = "Accountant", DefaultRoute = "/finance" },
            new { Role = UserRole.Storekeeper, NameAr = "أمين المخزن", NameEn = "Storekeeper", DefaultRoute = "/inventory" },
            new { Role = UserRole.Cashier, NameAr = "الكاشير وموظف البيع", NameEn = "Cashier & Sales Rep", DefaultRoute = "/pos" },
            new { Role = UserRole.Driver, NameAr = "سائق التوصيل", NameEn = "Delivery Driver", DefaultRoute = "/delivery" }
        };

        return Ok(roles);
    }

    private static string GetRoleArabicName(UserRole role) => role switch
    {
        UserRole.SuperAdmin => "المدير العام / صاحب العمل",
        UserRole.BranchManager => "مدير الفرع / المشرف",
        UserRole.Accountant => "المحاسب المالي",
        UserRole.Storekeeper => "أمين المخزن",
        UserRole.Cashier => "الكاشير وموظف البيع",
        UserRole.Driver => "سائق التوصيل",
        _ => role.ToString()
    };

    private static string? GetBranchName(string? branchId) => branchId switch
    {
        "ALL" => "كافة الفروع والمستودعات",
        _ => null
    };

    internal static UserProfileDto BuildDefaultUserProfile(UserRole role) => BuildUserProfile(role);

    private static UserProfileDto BuildUserProfile(UserRole role, UserAccountRecord? matchedAccount = null)
    {
        var profile = role switch
        {
            UserRole.Cashier => new UserProfileDto
            {
                Id = matchedAccount?.Id ?? "USR-CASH-01",
                Username = matchedAccount?.Username ?? "cashier",
                FullName = matchedAccount?.FullName ?? "حسين ميثم (كاشير الفرع)",
                Email = matchedAccount?.Email ?? "cashier@zilox-suite.com",
                Role = UserRole.Cashier,
                RoleNameAr = "كاشير وموظف مبيعات",
                RoleNameEn = "Cashier & Sales Rep",
                BranchId = matchedAccount?.BranchId,
                BranchName = matchedAccount?.BranchName,
                DefaultWarehouseId = matchedAccount?.DefaultWarehouseId,
                DefaultRoute = "Cloud POS",
                CanViewCostPrice = false,
                PermissionsList = Permissions.GetCashierDefaults().ToList()
            },


            UserRole.Storekeeper => new UserProfileDto
            {
                Id = matchedAccount?.Id ?? "USR-STORE-01",
                Username = matchedAccount?.Username ?? "storekeeper",
                FullName = matchedAccount?.FullName ?? "عمار جاسم (أمين المستودع)",
                Email = matchedAccount?.Email ?? "store@zilox-suite.com",
                Role = UserRole.Storekeeper,
                RoleNameAr = "أمين المخزن والمستودع",
                RoleNameEn = "Warehouse Storekeeper",
                BranchId = matchedAccount?.BranchId,
                BranchName = matchedAccount?.BranchName,
                DefaultWarehouseId = matchedAccount?.DefaultWarehouseId,
                DefaultRoute = "Inventory & Items",
                CanViewCostPrice = false,
                PermissionsList = Permissions.GetStorekeeperDefaults().ToList()
            },

            UserRole.Driver => new UserProfileDto
            {
                Id = matchedAccount?.Id ?? "USR-DRV-01",
                Username = matchedAccount?.Username ?? "driver",
                FullName = matchedAccount?.FullName ?? "سائق التوصيل",
                Email = matchedAccount?.Email ?? "driver@zilox-suite.com",
                Role = UserRole.Driver,
                RoleNameAr = "سائق التوصيل",
                RoleNameEn = "Delivery Driver",
                BranchId = matchedAccount?.BranchId,
                BranchName = matchedAccount?.BranchName,
                DefaultWarehouseId = matchedAccount?.DefaultWarehouseId,
                DefaultRoute = "Delivery & Logistics",
                CanViewCostPrice = false,
                PermissionsList = Permissions.GetDriverDefaults().ToList()
            },

            UserRole.Accountant => new UserProfileDto
            {
                Id = matchedAccount?.Id ?? "USR-ACC-01",
                Username = matchedAccount?.Username ?? "accountant",
                FullName = matchedAccount?.FullName ?? "ضرغام خليل (المحاسب المالي)",
                Email = matchedAccount?.Email ?? "finance@zilox-suite.com",
                Role = UserRole.Accountant,
                RoleNameAr = "المحاسب المالي",
                RoleNameEn = "Chief Accountant",
                BranchId = matchedAccount?.BranchId,
                BranchName = matchedAccount?.BranchName,
                DefaultWarehouseId = matchedAccount?.DefaultWarehouseId,
                DefaultRoute = "Finance & Treasury",
                CanViewCostPrice = true,
                PermissionsList = Permissions.GetAccountantDefaults().ToList()
            },

            UserRole.BranchManager => new UserProfileDto
            {
                Id = matchedAccount?.Id ?? "USR-MGR-01",
                Username = matchedAccount?.Username ?? "manager",
                FullName = matchedAccount?.FullName ?? "مدير الفرع",
                Email = matchedAccount?.Email ?? "manager@zilox-suite.com",
                Role = UserRole.BranchManager,
                RoleNameAr = "مدير الفرع / المشرف",
                RoleNameEn = "Branch Manager",
                BranchId = matchedAccount?.BranchId,
                BranchName = matchedAccount?.BranchName,
                DefaultWarehouseId = matchedAccount?.DefaultWarehouseId,
                DefaultRoute = "Dashboard",
                CanViewCostPrice = true,
                PermissionsList = Permissions.GetBranchManagerDefaults().ToList()
            },

            _ => new UserProfileDto // SuperAdmin
            {
                Id = matchedAccount?.Id ?? "USR-ADMIN-01",
                Username = matchedAccount?.Username ?? "admin",
                FullName = matchedAccount?.FullName ?? (matchedAccount?.TenantSlug == "m" ? "مصطفى قاسم" : "المدير العام"),
                Email = matchedAccount?.Email ?? "admin@zilox-suite.com",
                Role = UserRole.SuperAdmin,
                RoleNameAr = "المدير العام",
                RoleNameEn = "Super Admin (Owner)",
                BranchId = matchedAccount?.BranchId ?? "ALL",
                BranchName = matchedAccount?.BranchName ?? "كافة الفروع والمستودعات",
                DefaultWarehouseId = matchedAccount?.DefaultWarehouseId,
                DefaultRoute = "Dashboard",
                CanViewCostPrice = true,
                PermissionsList = Permissions.GetAll().ToList()
            }
        };

        profile.TenantId = matchedAccount?.TenantId ?? (matchedAccount?.TenantSlug == "m" ? "a1b2c3d4-e5f6-7890-abcd-ef1234567890" : string.Empty);
        profile.TenantSlug = matchedAccount?.TenantSlug ?? (matchedAccount == null ? "m" : string.Empty);
        profile.TenantName = matchedAccount?.TenantName ?? (matchedAccount?.TenantSlug == "m" ? "مؤسسة مصطفى للتجارة والحلول البرمجية" : "المنشأة المسجلة");
        profile.DefaultWarehouseId = matchedAccount?.DefaultWarehouseId ?? (profile.BranchId == "ALL" ? "WH-01" : profile.BranchId);
        if (matchedAccount != null)
        {
            profile.Username = matchedAccount.Username;
        }

        return profile;
    }


    private string GenerateJwtToken(UserProfileDto user) => GenerateJwtToken(user, _configuration);

    internal static string GenerateJwtToken(
        UserProfileDto user,
        IConfiguration configuration,
        bool isSupportSession = false,
        Guid? supportTokenId = null,
        TimeSpan? lifetime = null)
    {
        var tokenHandler = new JwtSecurityTokenHandler();
        var signingKey = JwtKeyHelper.CreateSymmetricKey(configuration);

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id),
            new(ClaimTypes.Name, user.Username),
            new("full_name", user.FullName ?? string.Empty),
            new(ClaimTypes.Role, user.Role.ToString()),
            new("BranchId", user.BranchId ?? string.Empty),
            new("branch_id", user.BranchId ?? string.Empty),
            new("tenant_id", user.TenantId),
            new("tenant_slug", user.TenantSlug),
            new("tenant_name", user.TenantName),
            new("default_warehouse_id", user.DefaultWarehouseId ?? string.Empty),
            new("CanViewCostPrice", user.CanViewCostPrice.ToString().ToLower()),
            new("security_stamp", user.SecurityStamp ?? string.Empty),
            new("tenant_security_stamp", user.TenantSecurityStamp ?? string.Empty),
            new("all_branches", user.AllBranches ? "true" : "false"),
            new("branch_ids", string.Join(",", user.AssignedBranchIds))
        };

        if (isSupportSession)
        {
            claims.Add(new Claim("support_session", "true"));
            claims.Add(new Claim("access_mode", "ReadOnly"));
            if (supportTokenId.HasValue)
            {
                claims.Add(new Claim("support_token_id", supportTokenId.Value.ToString()));
            }
        }

        // Add each permission claim
        foreach (var perm in user.PermissionsList)
        {
            claims.Add(new Claim("Permission", perm));
        }

        var tokenDescriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Expires = DateTime.UtcNow.Add(lifetime ?? TimeSpan.FromHours(8)),
            SigningCredentials = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256Signature)
        };

        var token = tokenHandler.CreateToken(tokenDescriptor);
        return tokenHandler.WriteToken(token);
    }

    // =========================================================================
    // SaaS Control Plane (SuperAdmin Endpoints)
    // =========================================================================

    [Authorize]
    [HttpGet("superadmin/tenants")]
    public async Task<ActionResult> GetSuperAdminTenants(CancellationToken ct = default)
    {
        var role = User.FindFirst(ClaimTypes.Role)?.Value ?? User.FindFirst("role")?.Value;
        if (!string.Equals(role, nameof(UserRole.PlatformSuperAdmin), StringComparison.OrdinalIgnoreCase))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { success = false, errorCode = "ERR_FORBIDDEN_PERMISSION_DENIED" });
        }

        if (_context != null)
        {
            var dbTenants = await _context.Tenants
                .AsNoTracking()
                .OrderByDescending(t => t.CreatedAt)
                .ToListAsync(ct);

            var userCounts = await _context.Users
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(u => u.TenantId != null && u.IsActive)
                .GroupBy(u => u.TenantId!.Value)
                .Select(g => new { TenantId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.TenantId, x => x.Count, ct);

            var branchCounts = await _context.Warehouses
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(w => w.IsActive && w.TenantId != null)
                .GroupBy(w => w.TenantId!.Value)
                .Select(g => new { TenantId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.TenantId, x => x.Count, ct);

            var now = DateTime.UtcNow;
            var dbItems = dbTenants.Select(t =>
            {
                var plan = PlanEntitlementsRegistry.ResolveEffectivePlan(t);
                var status = !t.IsActive
                    ? "suspended"
                    : (t.TrialEndsAt.HasValue && t.TrialEndsAt.Value > now)
                        ? "trial"
                        : "active";
                return new
                {
                    Id = t.Id.ToString(),
                    t.Name,
                    t.Slug,
                    t.CountryCode,
                    t.Currency,
                    Plan = PlanEntitlementsRegistry.ToCanonicalTierName(plan),
                    ExpiresAt = t.SubscriptionExpiresAt ?? t.ExpiresAt,
                    t.MaxBranches,
                    t.MaxUsers,
                    t.IsActive,
                    Status = status,
                    t.CreatedAt,
                    BusinessPreset = t.BusinessPreset.ToString(),
                    BusinessPresetName = BusinessPresetFactory.GetPresetArabicName(t.BusinessPreset),
                    Features = PlanEntitlementsRegistry.SyncCompanyFeaturesForPlan(t.Features, plan),
                    ActiveBranchesCount = branchCounts.TryGetValue(t.Id, out var bc) ? bc : 0,
                    ActiveUsersCount = userCounts.TryGetValue(t.Id, out var uc) ? uc : 0
                };
            }).ToList();

            var dbTotal = dbItems.Count;
            var dbActive = dbItems.Count(t => t.IsActive);
            var dbSuspended = dbTotal - dbActive;
            var dbExpiringSoon = dbItems.Count(t => t.IsActive && t.ExpiresAt.HasValue && t.ExpiresAt.Value <= now.AddDays(7));

            return Ok(new
            {
                Metrics = new
                {
                    TotalTenants = dbTotal,
                    ActiveTenants = dbActive,
                    SuspendedTenants = dbSuspended,
                    ExpiringSoonTenants = dbExpiringSoon
                },
                Tenants = dbItems
            });
        }

        var total = SupportedTenants.Count;
        var active = SupportedTenants.Count(t => t.IsActive);
        var suspended = total - active;
        var expiringSoon = SupportedTenants.Count(t => t.IsActive && t.ExpiresAt <= DateTime.UtcNow.AddDays(7));

        var tenantsWithMetrics = SupportedTenants.Select(t => new
        {
            t.Id,
            t.Name,
            t.Slug,
            t.CountryCode,
            t.Currency,
            t.Plan,
            t.ExpiresAt,
            t.MaxBranches,
            t.MaxUsers,
            t.IsActive,
            Status = t.IsActive ? "active" : "suspended",
            BusinessPreset = t.BusinessPreset.ToString(),
            BusinessPresetName = BusinessPresetFactory.GetPresetArabicName(t.BusinessPreset),
            Features = t.Features,
            ActiveBranchesCount = t.Slug == "m" ? 3 : 1,
            ActiveUsersCount = EmployeeAccounts.Count(a => a.TenantSlug == t.Slug)
        }).ToList();

        return Ok(new
        {
            Metrics = new
            {
                TotalTenants = total,
                ActiveTenants = active,
                SuspendedTenants = suspended,
                ExpiringSoonTenants = expiringSoon
            },
            Tenants = tenantsWithMetrics
        });
    }

    public record CreateTenantRequest(
        string Name,
        string Slug,
        string CountryCode,
        string Currency,
        string Plan,
        string AdminFullName,
        string AdminUsername,
        string AdminPassword,
        int MaxBranches = 5,
        int MaxUsers = 20
    );

    [HttpPost("superadmin/tenants")]
    public ActionResult CreateTenant([FromBody] CreateTenantRequest req)
    {
        var cleanSlug = req.Slug.Trim().ToLower();
        if (SupportedTenants.Any(t => t.Slug.ToLower() == cleanSlug))
        {
            return BadRequest(new { Message = "رمز المنشأة (Slug) مستخدم مسبقاً، يرجى اختيار رمز آخر." });
        }

        var parsedPlan = PlanEntitlementsRegistry.ParsePlan(req.Plan, SubscriptionPlan.Pro);
        var planQuotas = PlanEntitlementsRegistry.GetQuotas(parsedPlan);

        var newTenant = new TenantRecord
        {
            Id = Guid.NewGuid().ToString(),
            Name = req.Name.Trim(),
            Slug = cleanSlug,
            CountryCode = string.IsNullOrWhiteSpace(req.CountryCode) ? "IQ" : req.CountryCode.ToUpper(),
            Currency = string.IsNullOrWhiteSpace(req.Currency) ? "IQD" : req.Currency.ToUpper(),
            Plan = PlanEntitlementsRegistry.ToCanonicalTierName(parsedPlan),
            ExpiresAt = DateTime.UtcNow.AddDays(30),
            MaxBranches = planQuotas.MaxBranches ?? 9999,
            MaxUsers = planQuotas.MaxUsers ?? 9999,
            IsActive = true,
            Features = PlanEntitlementsRegistry.SyncCompanyFeaturesForPlan(new CompanyFeatures(), parsedPlan)
        };

        SupportedTenants.Add(newTenant);

        // Seed First Admin User
        var firstAdmin = new UserAccountRecord
        {
            Id = $"USR-{Guid.NewGuid().ToString()[..8].ToUpper()}",
            FullName = req.AdminFullName.Trim(),
            Username = $"{req.AdminUsername.Trim().ToLower()}@{cleanSlug}",
            TenantSlug = cleanSlug,
            TenantName = newTenant.Name,
            DefaultWarehouseId = "WH-01",
            PasswordHash = req.AdminPassword,
            Email = $"{req.AdminUsername.Trim().ToLower()}@{cleanSlug}.zilox.com",
            Phone = "+964 770 000 0000",
            Role = UserRole.SuperAdmin,
            BranchId = "ALL",
            BranchName = "كافة الفروع والمستودعات",
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            Notes = "المدير الأول المنشأ آلياً مع تأسيس الشركة"
        };

        EmployeeAccounts.Add(firstAdmin);

        return Ok(new
        {
            Message = "تم إنشاء المنشأة وحساب مديرها والمستودع الافتراضي بنجاح.",
            Tenant = newTenant,
            AdminUser = firstAdmin
        });
    }

    [HttpPatch("superadmin/tenants/{id}/toggle-status")]
    public ActionResult ToggleTenantStatus(string id)
    {
        var tenant = SupportedTenants.FirstOrDefault(t => t.Id == id);
        if (tenant == null)
        {
            return NotFound(new { Message = "المنشأة غير موجودة." });
        }

        tenant.IsActive = !tenant.IsActive;

        return Ok(new
        {
            Message = tenant.IsActive ? "تم تفعيل المنشأة بنجاح." : "تم تعليق المنشأة فورياً (Kill Switch).",
            IsActive = tenant.IsActive
        });
    }

    public record UpdateQuotasRequest(int MaxBranches, int MaxUsers);

    [HttpPatch("superadmin/tenants/{id}/quotas")]
    public ActionResult UpdateQuotas(string id, [FromBody] UpdateQuotasRequest req)
    {
        var tenant = SupportedTenants.FirstOrDefault(t => t.Id == id);
        if (tenant == null)
        {
            return NotFound(new { Message = "المنشأة غير موجودة." });
        }

        if (req.MaxBranches > 0) tenant.MaxBranches = req.MaxBranches;
        if (req.MaxUsers > 0) tenant.MaxUsers = req.MaxUsers;

        return Ok(new
        {
            Message = "تم تحديث حصص المنشأة بنجاح.",
            tenant.MaxBranches,
            tenant.MaxUsers
        });
    }

    [AllowAnonymous]
    [HttpPost("complete-password-reset")]
    public async Task<ActionResult<LoginResponseDto>> CompletePasswordReset(
        [FromBody] CompletePasswordResetRequestDto request,
        CancellationToken ct)
    {
        if (request == null || string.IsNullOrWhiteSpace(request.Identifier) || string.IsNullOrWhiteSpace(request.ResetCodeOrCurrentPassword))
        {
            return BadRequest(new { success = false, errorCode = "ERR_INVALID_CREDENTIALS" });
        }

        var (isPwValid, pwErr, minLen) = AccountValidationHelper.ValidatePassword(
            request.NewPassword,
            AccountValidationHelper.DefaultMinPasswordLength);
        if (!isPwValid)
        {
            return BadRequest(new { success = false, errorCode = pwErr, details = new { minLength = minLen } });
        }

        var cleanInput = DigitNormalizer.ToLatinDigits(request.Identifier).Trim();
        var lowerInput = cleanInput.ToLowerInvariant();
        var compactPhoneInput = NormalizePhoneDigits(cleanInput);

        User? targetUser = null;
        if (lowerInput.Contains('@'))
        {
            var atIndex = lowerInput.LastIndexOf('@');
            var prefix = lowerInput[..atIndex].Trim();
            var slugCandidate = lowerInput[(atIndex + 1)..].Trim();
            var dbTenant = await _context.Tenants.IgnoreQueryFilters().AsNoTracking()
                .FirstOrDefaultAsync(t => t.Slug.ToLower() == slugCandidate, ct);
            if (dbTenant != null)
            {
                targetUser = await FindTenantUserByIdentifierAsync(dbTenant.Id, prefix, lowerInput, cleanInput, compactPhoneInput, ct);
            }
        }

        if (targetUser == null)
        {
            var candidates = await FindUsersAcrossTenantsAsync(lowerInput, cleanInput, compactPhoneInput, ct);
            targetUser = candidates.FirstOrDefault();
        }

        if (targetUser == null || !targetUser.IsActive)
        {
            return Unauthorized(new { success = false, errorCode = "ERR_INVALID_CREDENTIALS" });
        }

        var nowUtc = DateTime.UtcNow;
        var rawSecret = request.ResetCodeOrCurrentPassword.Trim();
        bool verifiedByResetToken = !string.IsNullOrEmpty(targetUser.PasswordResetTokenHash)
            && targetUser.PasswordResetExpiresAt > nowUtc
            && PasswordHasher.Verify(rawSecret, targetUser.PasswordResetTokenHash);

        bool verifiedByCurrentPassword = targetUser.MustChangePassword
            && (PasswordHasher.Verify(request.ResetCodeOrCurrentPassword, targetUser.PasswordHash)
                || PasswordHasher.Verify(AccountValidationHelper.NormalizePassword(request.ResetCodeOrCurrentPassword), targetUser.PasswordHash));

        if (!verifiedByResetToken && !verifiedByCurrentPassword)
        {
            return Unauthorized(new { success = false, errorCode = "ERR_RESET_CODE_INVALID_OR_EXPIRED" });
        }

        var cleanNewPassword = AccountValidationHelper.NormalizePassword(request.NewPassword);
        targetUser.PasswordHash = PasswordHasher.Hash(cleanNewPassword);
        targetUser.MustChangePassword = false;
        targetUser.PasswordResetTokenHash = null;
        targetUser.PasswordResetExpiresAt = null;
        targetUser.LastLoginAt = nowUtc;
        var rotatedStamp = Guid.NewGuid().ToString("N");
        targetUser.SecurityStamp = rotatedStamp;

        await using var tx = await _context.Database.BeginTransactionAsync(ct);
        _context.AuditLogs.Add(new AuditLog
        {
            TenantId = targetUser.TenantId,
            UserId = targetUser.Id.ToString(),
            Username = targetUser.Username,
            Action = "USER_COMPLETED_PASSWORD_RESET",
            EntityName = "users",
            EntityId = targetUser.Id.ToString(),
            Timestamp = DateTimeOffset.UtcNow
        });

        await _context.SaveChangesAsync(ct);

        if (_refreshTokenService != null)
        {
            await _refreshTokenService.RevokeAllForUserAsync(targetUser.Id, "PASSWORD_RESET", ct);
        }

        await tx.CommitAsync(ct);

        if (_sessionValidationService != null)
        {
            await _sessionValidationService.FinalizeUserInvalidationAsync(
                targetUser.Id,
                targetUser.IsActive,
                rotatedStamp,
                targetUser.TenantId,
                "ERR_SESSION_REVOKED",
                ct);
        }

        return await AuthenticateDbUserAsync(targetUser, targetUser.Tenant, cleanNewPassword, ct);
    }

    [Authorize]
    [HttpPost("superadmin/tenants/{id}/impersonate")]
    public async Task<ActionResult> ImpersonateTenant(
        string id,
        [FromBody] SupportSessionRequestDto? request,
        CancellationToken ct)
    {
        var role = User.FindFirst(ClaimTypes.Role)?.Value ?? User.FindFirst("role")?.Value;
        if (!string.Equals(role, nameof(UserRole.PlatformSuperAdmin), StringComparison.OrdinalIgnoreCase))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                errorCode = "ERR_FORBIDDEN_PERMISSION_DENIED"
            });
        }

        var dbTenant = Guid.TryParse(id, out var parsedTenantGuid)
            ? await _context.Tenants.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(t => t.Id == parsedTenantGuid, ct)
            : await _context.Tenants.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(t => t.Slug.ToLower() == id.ToLower(), ct);

        if (dbTenant == null)
        {
            return NotFound(new { success = false, errorCode = "ERR_TENANT_NOT_FOUND" });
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

            var activeTokens = await _context.TenantSupportTokens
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

        var dbAdmin = await _context.Users.IgnoreQueryFilters().AsNoTracking()
            .Where(u => u.TenantId == dbTenant.Id)
            .OrderBy(u => u.Role == UserRole.SuperAdmin ? 0 : 1)
            .FirstOrDefaultAsync(ct);

        var dbProfile = BuildUserProfile(dbAdmin?.Role ?? UserRole.SuperAdmin);
        if (dbAdmin != null)
        {
            dbProfile.Id = dbAdmin.Id.ToString();
            dbProfile.Username = $"{dbAdmin.Username}@{dbTenant.Slug}";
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

        _context.AuditLogs.Add(new AuditLog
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

        await _context.SaveChangesAsync(ct);

        var dbToken = GenerateJwtToken(
            dbProfile,
            _configuration,
            isSupportSession: true,
            supportTokenId: matchedSupportToken?.Id,
            lifetime: TimeSpan.FromMinutes(30));

        // Do not issue or keep a long-lived refresh cookie inside a 30-minute Read-Only support session
        _refreshTokenService?.ClearRefreshCookie(HttpContext);

        return Ok(new
        {
            success = true,
            token = dbToken,
            user = dbProfile,
            accessMode = "ReadOnly",
            expiresAt = matchedSupportToken?.ExpiresAt ?? now.AddMinutes(30)
        });
    }

    [AllowAnonymous]
    [HttpPost("send-verification-code")]
    [HttpPost("/api/auth/send-verification-code")]
    public async Task<ActionResult> SendVerificationCode(
        [FromBody] EmailOtpRequestDto request,
        CancellationToken ct = default)
    {
        if (_otpVerificationService is null)
        {
            return StatusCode(StatusCodes.Status500InternalServerError, new { success = false, errorCode = "ERR_UNKNOWN", domain = "AUTH" });
        }

        var cleanEmail = _otpVerificationService.NormalizeEmail(request?.Email);
        if (!_otpVerificationService.IsValidEmail(cleanEmail))
        {
            return BadRequest(new { success = false, errorCode = "ERR_STAFF_EMAIL_INVALID", domain = "AUTH" });
        }

        var candidates = await _context.Users
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(u => u.Tenant)
            .Where(u => u.Email != null && u.Email.ToLower() == cleanEmail)
            .ToListAsync(ct);

        var targetUser = candidates.FirstOrDefault(u =>
            u.IsActive && !u.EmailConfirmed && (u.Tenant == null || u.Tenant.IsActive));

        bool shouldSend = targetUser != null && candidates.Count == 1;
        var issueResult = await _otpVerificationService.IssueAndSendAsync(
            cleanEmail,
            OtpPurpose.EmailVerification,
            targetUser?.FullName,
            sendEmail: shouldSend,
            ct);

        if (!issueResult.Success)
        {
            if (issueResult.ErrorCode == "ERR_OTP_RATE_LIMITED")
            {
                return StatusCode(StatusCodes.Status429TooManyRequests, new
                {
                    success = false,
                    errorCode = "ERR_OTP_RATE_LIMITED",
                    domain = "AUTH",
                    retryAfterSeconds = issueResult.RetryAfterSeconds
                });
            }

            if (shouldSend)
            {
                return StatusCode(issueResult.HttpStatusCode, new
                {
                    success = false,
                    errorCode = issueResult.ErrorCode ?? "ERR_EMAIL_SEND_FAILED",
                    domain = "AUTH"
                });
            }
        }

        return Ok(new
        {
            success = true,
            domain = "AUTH",
            messageKey = "auth.otp.verificationCodeSent"
        });
    }

    [AllowAnonymous]
    [HttpPost("verify-email")]
    [HttpPost("/api/auth/verify-email")]
    public async Task<ActionResult<LoginResponseDto>> VerifyEmailOtp(
        [FromBody] VerifyEmailOtpRequestDto request,
        CancellationToken ct = default)
    {
        if (_otpVerificationService is null)
        {
            return StatusCode(StatusCodes.Status500InternalServerError, new { success = false, errorCode = "ERR_UNKNOWN", domain = "AUTH" });
        }

        var cleanEmail = _otpVerificationService.NormalizeEmail(request?.Email);
        if (!_otpVerificationService.IsValidEmail(cleanEmail))
        {
            return BadRequest(new { success = false, errorCode = "ERR_STAFF_EMAIL_INVALID", domain = "AUTH" });
        }

        var candidates = await _context.Users
            .IgnoreQueryFilters()
            .Include(u => u.Tenant)
            .Where(u => u.Email != null && u.Email.ToLower() == cleanEmail)
            .ToListAsync(ct);

        if (candidates.Count > 1)
        {
            return Conflict(new { success = false, errorCode = "ERR_AMBIGUOUS_EMAIL_ACCOUNT", domain = "AUTH" });
        }

        var verifyResult = await _otpVerificationService.VerifyAndConsumeAsync(
            cleanEmail,
            OtpPurpose.EmailVerification,
            request?.Code ?? string.Empty,
            ct);

        if (!verifyResult.Success)
        {
            return StatusCode(verifyResult.HttpStatusCode, new
            {
                success = false,
                errorCode = verifyResult.ErrorCode ?? "ERR_OTP_INVALID",
                domain = "AUTH",
                remainingAttempts = verifyResult.RemainingAttempts
            });
        }

        var targetUser = candidates.FirstOrDefault();
        if (targetUser == null)
        {
            return BadRequest(new { success = false, errorCode = "ERR_OTP_INVALID", domain = "AUTH" });
        }

        if (!targetUser.IsActive)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { success = false, errorCode = "ERR_ACCOUNT_INACTIVE", domain = "AUTH" });
        }

        if (targetUser.Tenant != null)
        {
            var tenantStatusError = ValidateTenantStatus(targetUser.Tenant);
            if (tenantStatusError != null) return tenantStatusError;
        }

        var nowUtc = DateTime.UtcNow;
        await using var tx = await _context.Database.BeginTransactionAsync(ct);
        targetUser.EmailConfirmed = true;
        targetUser.LastLoginAt = nowUtc;

        _context.AuditLogs.Add(new AuditLog
        {
            TenantId = targetUser.TenantId,
            UserId = targetUser.Id.ToString(),
            Username = targetUser.Username,
            Action = "USER_EMAIL_VERIFIED",
            EntityName = "users",
            EntityId = targetUser.Id.ToString(),
            Timestamp = DateTimeOffset.UtcNow
        });

        await _context.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return Ok(await IssueAuthenticatedSessionAsync(targetUser, targetUser.Tenant, ct));
    }

    [AllowAnonymous]
    [HttpPost("forgot-password")]
    [HttpPost("/api/auth/forgot-password")]
    public async Task<ActionResult> ForgotPassword(
        [FromBody] EmailOtpRequestDto request,
        CancellationToken ct = default)
    {
        if (_otpVerificationService is null)
        {
            return StatusCode(StatusCodes.Status500InternalServerError, new { success = false, errorCode = "ERR_UNKNOWN", domain = "AUTH" });
        }

        var cleanEmail = _otpVerificationService.NormalizeEmail(request?.Email);
        if (!_otpVerificationService.IsValidEmail(cleanEmail))
        {
            return BadRequest(new { success = false, errorCode = "ERR_STAFF_EMAIL_INVALID", domain = "AUTH" });
        }

        var candidates = await _context.Users
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(u => u.Tenant)
            .Where(u => u.Email != null && u.Email.ToLower() == cleanEmail && u.IsActive)
            .ToListAsync(ct);

        var eligibleUser = candidates.Count == 1 && (candidates[0].Tenant == null || candidates[0].Tenant.IsActive)
            ? candidates[0]
            : null;

        var issueResult = await _otpVerificationService.IssueAndSendAsync(
            cleanEmail,
            OtpPurpose.PasswordReset,
            eligibleUser?.FullName,
            sendEmail: eligibleUser != null,
            ct);

        if (!issueResult.Success)
        {
            if (issueResult.ErrorCode == "ERR_OTP_RATE_LIMITED")
            {
                return StatusCode(StatusCodes.Status429TooManyRequests, new
                {
                    success = false,
                    errorCode = "ERR_OTP_RATE_LIMITED",
                    domain = "AUTH",
                    retryAfterSeconds = issueResult.RetryAfterSeconds
                });
            }

            // Log SMTP/issue failure internally without disclosing whether the email is registered
            _logger?.LogError(
                "Password reset email dispatch failed for {Email} with code {ErrorCode}",
                cleanEmail,
                issueResult.ErrorCode);
        }

        return Ok(new
        {
            success = true,
            domain = "AUTH",
            messageKey = "auth.otp.resetCodeSent"
        });
    }

    [AllowAnonymous]
    [HttpPost("reset-password")]
    [HttpPost("/api/auth/reset-password")]
    public async Task<ActionResult> ResetPasswordWithOtp(
        [FromBody] ResetPasswordWithOtpRequestDto request,
        CancellationToken ct = default)
    {
        if (_otpVerificationService is null)
        {
            return StatusCode(StatusCodes.Status500InternalServerError, new { success = false, errorCode = "ERR_UNKNOWN", domain = "AUTH" });
        }

        var cleanEmail = _otpVerificationService.NormalizeEmail(request?.Email);
        if (!_otpVerificationService.IsValidEmail(cleanEmail))
        {
            return BadRequest(new { success = false, errorCode = "ERR_STAFF_EMAIL_INVALID", domain = "AUTH" });
        }

        var (isStrongPw, pwErr, minLen) = AccountValidationHelper.ValidateStrongPassword(request?.NewPassword);
        if (!isStrongPw)
        {
            return BadRequest(new
            {
                success = false,
                errorCode = pwErr ?? "ERR_PASSWORD_TOO_WEAK",
                domain = "AUTH",
                details = new { minLength = minLen }
            });
        }

        var candidates = await _context.Users
            .IgnoreQueryFilters()
            .Include(u => u.Tenant)
            .Where(u => u.Email != null && u.Email.ToLower() == cleanEmail)
            .ToListAsync(ct);

        if (candidates.Count > 1)
        {
            return Conflict(new { success = false, errorCode = "ERR_AMBIGUOUS_EMAIL_ACCOUNT", domain = "AUTH" });
        }

        var verifyResult = await _otpVerificationService.VerifyAndConsumeAsync(
            cleanEmail,
            OtpPurpose.PasswordReset,
            request?.Code ?? string.Empty,
            ct);

        if (!verifyResult.Success)
        {
            return StatusCode(verifyResult.HttpStatusCode, new
            {
                success = false,
                errorCode = verifyResult.ErrorCode ?? "ERR_OTP_INVALID",
                domain = "AUTH",
                remainingAttempts = verifyResult.RemainingAttempts
            });
        }

        var targetUser = candidates.FirstOrDefault();
        if (targetUser == null || !targetUser.IsActive)
        {
            return BadRequest(new { success = false, errorCode = "ERR_OTP_INVALID", domain = "AUTH" });
        }

        if (targetUser.Tenant != null && !targetUser.Tenant.IsActive)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { success = false, errorCode = "ERR_TENANT_SUSPENDED", domain = "AUTH" });
        }

        var cleanNewPassword = AccountValidationHelper.NormalizePassword(request?.NewPassword);
        var rotatedStamp = Guid.NewGuid().ToString("N");

        await using var tx = await _context.Database.BeginTransactionAsync(ct);
        targetUser.PasswordHash = PasswordHasher.Hash(cleanNewPassword);
        targetUser.MustChangePassword = false;
        targetUser.PasswordResetTokenHash = null;
        targetUser.PasswordResetExpiresAt = null;
        targetUser.EmailConfirmed = true;
        targetUser.SecurityStamp = rotatedStamp;

        _context.AuditLogs.Add(new AuditLog
        {
            TenantId = targetUser.TenantId,
            UserId = targetUser.Id.ToString(),
            Username = targetUser.Username,
            Action = "USER_PASSWORD_RESET_OTP",
            EntityName = "users",
            EntityId = targetUser.Id.ToString(),
            Timestamp = DateTimeOffset.UtcNow
        });

        await _context.SaveChangesAsync(ct);

        if (_refreshTokenService != null)
        {
            await _refreshTokenService.RevokeAllForUserAsync(targetUser.Id, "PASSWORD_RESET_OTP", ct);
        }

        await tx.CommitAsync(ct);

        if (_sessionValidationService != null)
        {
            await _sessionValidationService.FinalizeUserInvalidationAsync(
                targetUser.Id,
                targetUser.IsActive,
                rotatedStamp,
                targetUser.TenantId,
                "ERR_SESSION_REVOKED",
                ct);
        }

        return Ok(new
        {
            success = true,
            domain = "AUTH",
            messageKey = "auth.resetPassword.successNotice"
        });
    }
}

public sealed record EmailOtpRequestDto(string Email);

public sealed record VerifyEmailOtpRequestDto(string Email, string Code);

public sealed record ResetPasswordWithOtpRequestDto(string Email, string Code, string NewPassword);

public sealed record SupportSessionRequestDto(string? SupportCode);

public sealed record CompletePasswordResetRequestDto(
    string Identifier,
    string ResetCodeOrCurrentPassword,
    string NewPassword
);

public sealed record UpdateCurrentUserProfileRequestDto(
    string? FullName,
    string? AvatarUrl = null
);

public sealed record ChangeOwnPasswordRequestDto(
    string CurrentPassword,
    string NewPassword
);
