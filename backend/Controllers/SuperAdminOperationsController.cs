using System.Diagnostics;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;

namespace ERP.Warehouse.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/super-admin")]
[Route("api/v1/super-admin")]
public class SuperAdminOperationsController : ControllerBase
{
    private static readonly DateTime ProcessStartedAtUtc = DateTime.UtcNow;

    private readonly AppDbContext _dbContext;
    private readonly IFeatureGateService _featureGateService;
    private readonly IConnectionMultiplexer? _redis;
    private readonly ILogger<SuperAdminOperationsController> _logger;
    private readonly IRefreshTokenService? _refreshTokenService;
    private readonly ISessionValidationService? _sessionValidationService;

    public SuperAdminOperationsController(
        AppDbContext dbContext,
        IFeatureGateService featureGateService,
        ILogger<SuperAdminOperationsController> logger,
        IConnectionMultiplexer? redis = null,
        IRefreshTokenService? refreshTokenService = null,
        ISessionValidationService? sessionValidationService = null)
    {
        _dbContext = dbContext;
        _featureGateService = featureGateService;
        _logger = logger;
        _redis = redis;
        _refreshTokenService = refreshTokenService;
        _sessionValidationService = sessionValidationService;
    }

    private bool IsCallerPlatformSuperAdmin()
    {
        var role = User.FindFirst(ClaimTypes.Role)?.Value ?? User.FindFirst("role")?.Value;
        return string.Equals(role, nameof(UserRole.PlatformSuperAdmin), StringComparison.OrdinalIgnoreCase);
    }

    private string CallerActorName =>
        User.FindFirst("full_name")?.Value
        ?? User.FindFirst(ClaimTypes.Name)?.Value
        ?? "PlatformSuperAdmin";

    private ObjectResult ForbiddenResult() =>
        StatusCode(StatusCodes.Status403Forbidden, new
        {
            success = false,
            errorCode = "ERR_FORBIDDEN_PERMISSION_DENIED"
        });

    // ═══════════════════════════════════════════════════════════════════════════
    // PAGE 2 — Global Users Directory
    // ═══════════════════════════════════════════════════════════════════════════

    [HttpGet("users")]
    public async Task<ActionResult> GetGlobalUsers(CancellationToken ct)
    {
        if (!IsCallerPlatformSuperAdmin()) return ForbiddenResult();

        var users = await _dbContext.Users
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(u => u.Tenant)
            .OrderByDescending(u => u.CreatedAt)
            .ToListAsync(ct);

        var list = users.Select(u =>
        {
            var tenantSlug = u.Tenant?.Slug ?? string.Empty;
            var tenantName = u.Tenant?.Name ?? string.Empty;
            var displayUsername = !string.IsNullOrEmpty(tenantSlug) && !u.Username.Contains('@')
                ? $"{u.Username}@{tenantSlug}"
                : u.Username;

            return new
            {
                id = u.Id.ToString(),
                fullName = u.FullName,
                username = displayUsername,
                rawUsername = u.Username,
                phone = u.Phone ?? string.Empty,
                email = u.Email ?? string.Empty,
                role = u.Role.ToString(),
                tenantId = u.TenantId?.ToString() ?? string.Empty,
                tenantSlug,
                tenantName,
                branchId = u.BranchId,
                isActive = u.IsActive,
                createdAt = u.CreatedAt,
                lastLoginAt = u.LastLoginAt
            };
        }).ToList();

        return Ok(new
        {
            success = true,
            summary = new
            {
                totalUsers = list.Count,
                activeUsers = list.Count(x => x.isActive),
                ownersCount = list.Count(x => x.role == nameof(UserRole.SuperAdmin)),
                cashiersCount = list.Count(x => x.role == nameof(UserRole.Cashier))
            },
            users = list
        });
    }

    [HttpPost("users/{userId:guid}/issue-reset-token")]
    [HttpPost("users/{userId:guid}/reset-password")]
    public async Task<ActionResult> ResetGlobalUserPassword(
        [FromRoute] Guid userId,
        CancellationToken ct)
    {
        if (!IsCallerPlatformSuperAdmin()) return ForbiddenResult();

        var user = await _dbContext.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user == null)
        {
            return NotFound(new { success = false, errorCode = "ERR_USER_NOT_FOUND" });
        }

        var resetCode = System.Security.Cryptography.RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
        var expiresAt = DateTime.UtcNow.AddMinutes(15);

        await using var tx = await _dbContext.Database.BeginTransactionAsync(ct);

        user.PasswordResetTokenHash = PasswordHasher.Hash(resetCode);
        user.PasswordResetExpiresAt = expiresAt;
        user.MustChangePassword = true;
        var rotatedStamp = Guid.NewGuid().ToString("N");
        user.SecurityStamp = rotatedStamp;

        var adminId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "PlatformSuperAdmin";
        var adminName = User.Identity?.Name ?? "PlatformSuperAdmin";

        _dbContext.AuditLogs.Add(new AuditLog
        {
            TenantId = user.TenantId,
            UserId = adminId,
            Username = adminName,
            Action = "ADMIN_ISSUED_PASSWORD_RESET",
            EntityName = "users",
            EntityId = user.Id.ToString(),
            NewValues = System.Text.Json.JsonSerializer.Serialize(new { expiresAt, mustChangePassword = true }),
            Timestamp = DateTimeOffset.UtcNow
        });

        await _dbContext.SaveChangesAsync(ct);

        if (_refreshTokenService != null)
        {
            await _refreshTokenService.RevokeAllForUserAsync(user.Id, "ADMIN_PASSWORD_RESET_ISSUED", ct);
        }

        await tx.CommitAsync(ct);

        if (_sessionValidationService != null)
        {
            await _sessionValidationService.FinalizeUserInvalidationAsync(
                user.Id,
                user.IsActive,
                rotatedStamp,
                user.TenantId,
                "ERR_SESSION_REVOKED",
                ct);
        }

        return Ok(new
        {
            success = true,
            userId = user.Id.ToString(),
            username = user.Username,
            resetCode,
            expiresAt
        });
    }

    [HttpPatch("users/{id:guid}/toggle-status")]
    public async Task<ActionResult> ToggleGlobalUserStatus([FromRoute] Guid id, CancellationToken ct)
    {
        if (!IsCallerPlatformSuperAdmin()) return ForbiddenResult();

        var user = await _dbContext.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user == null)
        {
            return NotFound(new { success = false, errorCode = "ERR_USER_NOT_FOUND" });
        }

        if (user.Role == UserRole.PlatformSuperAdmin)
        {
            return BadRequest(new { success = false, errorCode = "ERR_CANNOT_MODIFY_OWNER" });
        }

        await using var tx = await _dbContext.Database.BeginTransactionAsync(ct);

        user.IsActive = !user.IsActive;
        var rotatedStamp = Guid.NewGuid().ToString("N");
        user.SecurityStamp = rotatedStamp;
        await _dbContext.SaveChangesAsync(ct);

        if (!user.IsActive && _refreshTokenService != null)
        {
            await _refreshTokenService.RevokeAllForUserAsync(user.Id, "USER_SUSPENDED_BY_PLATFORM", ct);
        }

        await tx.CommitAsync(ct);

        if (!user.IsActive && _sessionValidationService != null)
        {
            await _sessionValidationService.FinalizeUserInvalidationAsync(
                user.Id,
                isActive: false,
                rotatedStamp,
                user.TenantId,
                "ERR_ACCOUNT_DISABLED",
                ct);
        }

        return Ok(new
        {
            success = true,
            userId = user.Id.ToString(),
            isActive = user.IsActive
        });
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // PAGE 3 — Plans & Entitlements Matrix Management
    // ═══════════════════════════════════════════════════════════════════════════

    private static List<PlatformPlanConfig> BuildDefaultPlanConfigs()
    {
        var tiers = new[]
        {
            (Key: "Starter", Plan: SubscriptionPlan.Starter, MIqd: 39000m, AIqd: 390000m, MUsd: 29m, AUsd: 290m),
            (Key: "Business", Plan: SubscriptionPlan.Pro, MIqd: 89000m, AIqd: 890000m, MUsd: 69m, AUsd: 690m),
            (Key: "Enterprise", Plan: SubscriptionPlan.Enterprise, MIqd: 169000m, AIqd: 1690000m, MUsd: 129m, AUsd: 1290m)
        };

        return tiers.Select(t =>
        {
            var quotas = PlanEntitlementsRegistry.GetQuotas(t.Plan);
            var included = PlanFeatureKeys.AllKeys
                .Where(k => PlanEntitlementsRegistry.IsEntitled(t.Plan, k))
                .ToList();

            return new PlatformPlanConfig
            {
                PlanKey = t.Key,
                MonthlyPriceIqd = t.MIqd,
                AnnualPriceIqd = t.AIqd,
                MonthlyPriceUsd = t.MUsd,
                AnnualPriceUsd = t.AUsd,
                MaxUsers = quotas.MaxUsers,
                MaxWarehouses = quotas.MaxWarehouses,
                MaxBranches = quotas.MaxBranches,
                MonthlyAiRequests = quotas.MonthlyAiRequests,
                IncludedFeatures = included,
                UpdatedAt = DateTime.UtcNow
            };
        }).ToList();
    }

    [HttpGet("plans")]
    public async Task<ActionResult> GetPlansCatalog(CancellationToken ct)
    {
        if (!IsCallerPlatformSuperAdmin()) return ForbiddenResult();

        var existing = await _dbContext.PlatformPlanConfigs.AsNoTracking().ToListAsync(ct);
        if (existing.Count < 3)
        {
            var defaults = BuildDefaultPlanConfigs();
            var existingKeys = existing.Select(x => x.PlanKey).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var missing = defaults.Where(d => !existingKeys.Contains(d.PlanKey)).ToList();
            if (missing.Count > 0)
            {
                await _dbContext.PlatformPlanConfigs.AddRangeAsync(missing, ct);
                await _dbContext.SaveChangesAsync(ct);
                existing = await _dbContext.PlatformPlanConfigs.AsNoTracking().ToListAsync(ct);
            }
        }

        var tenants = await _dbContext.Tenants.AsNoTracking().ToListAsync(ct);
        var subscriberCounts = tenants
            .GroupBy(t => PlanEntitlementsRegistry.ToCanonicalTierName(PlanEntitlementsRegistry.ResolveEffectivePlan(t)), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        var orderedKeys = new[] { "Starter", "Business", "Enterprise" };
        var plans = orderedKeys
            .Select(key => existing.FirstOrDefault(p => string.Equals(p.PlanKey, key, StringComparison.OrdinalIgnoreCase)))
            .Where(p => p != null)
            .Select(p => new
            {
                planKey = p!.PlanKey,
                monthlyPriceIqd = p.MonthlyPriceIqd,
                annualPriceIqd = p.AnnualPriceIqd,
                monthlyPriceUsd = p.MonthlyPriceUsd,
                annualPriceUsd = p.AnnualPriceUsd,
                maxUsers = p.MaxUsers,
                maxWarehouses = p.MaxWarehouses,
                maxBranches = p.MaxBranches,
                monthlyAiRequests = p.MonthlyAiRequests,
                includedFeatures = p.IncludedFeatures ?? new List<string>(),
                subscribersCount = subscriberCounts.TryGetValue(p.PlanKey, out var cnt) ? cnt : 0,
                updatedAt = p.UpdatedAt
            }).ToList();

        return Ok(new
        {
            success = true,
            availableFeatureKeys = PlanFeatureKeys.AllKeys,
            plans
        });
    }

    [HttpPut("plans/{planKey}")]
    public async Task<ActionResult> UpdatePlanConfig(
        [FromRoute] string planKey,
        [FromBody] UpdatePlatformPlanConfigRequestDto request,
        CancellationToken ct)
    {
        if (!IsCallerPlatformSuperAdmin()) return ForbiddenResult();

        var parsedPlan = PlanEntitlementsRegistry.ParsePlan(planKey, SubscriptionPlan.Pro);
        var canonicalKey = PlanEntitlementsRegistry.ToCanonicalTierName(parsedPlan);

        if (request == null || request.MonthlyPriceIqd < 0 || request.AnnualPriceIqd < 0 || request.MonthlyPriceUsd < 0 || request.AnnualPriceUsd < 0)
        {
            return BadRequest(new { success = false, errorCode = "ERR_INVALID_PAYLOAD" });
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(ct);
        try
        {
            var config = await _dbContext.PlatformPlanConfigs.FirstOrDefaultAsync(p => p.PlanKey == canonicalKey, ct);
            if (config == null)
            {
                config = BuildDefaultPlanConfigs().First(p => p.PlanKey == canonicalKey);
                await _dbContext.PlatformPlanConfigs.AddAsync(config, ct);
            }

            config.MonthlyPriceIqd = request.MonthlyPriceIqd;
            config.AnnualPriceIqd = request.AnnualPriceIqd;
            config.MonthlyPriceUsd = request.MonthlyPriceUsd;
            config.AnnualPriceUsd = request.AnnualPriceUsd;
            config.MaxUsers = parsedPlan == SubscriptionPlan.Enterprise && request.MaxUsers is null or <= 0 ? null : request.MaxUsers;
            config.MaxWarehouses = parsedPlan == SubscriptionPlan.Enterprise && request.MaxWarehouses is null or <= 0 ? null : request.MaxWarehouses;
            config.MaxBranches = parsedPlan == SubscriptionPlan.Enterprise && request.MaxBranches is null or <= 0 ? null : request.MaxBranches;
            config.MonthlyAiRequests = Math.Max(0, request.MonthlyAiRequests);

            if (parsedPlan == SubscriptionPlan.Enterprise)
            {
                // Enterprise Override Rule: all platform features stay included
                config.IncludedFeatures = PlanFeatureKeys.AllKeys.ToList();
            }
            else if (request.IncludedFeatures != null)
            {
                config.IncludedFeatures = request.IncludedFeatures
                    .Select(PlanEntitlementsRegistry.NormalizeFeatureKey)
                    .Where(k => PlanFeatureKeys.AllKeys.Contains(k, StringComparer.Ordinal))
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
            }
            config.UpdatedAt = DateTime.UtcNow;

            // Live-sync quotas to all tenants currently on this tier
            var matchingTenants = await _dbContext.Tenants
                .Where(t => t.PlanType == parsedPlan)
                .ToListAsync(ct);

            foreach (var tenant in matchingTenants)
            {
                if (config.MaxBranches.HasValue) tenant.MaxBranches = config.MaxBranches.Value;
                if (config.MaxUsers.HasValue) tenant.MaxUsers = config.MaxUsers.Value;
                PlanEntitlementsRegistry.ApplyPlanToTenant(tenant, parsedPlan);
            }

            await _dbContext.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            foreach (var tenant in matchingTenants)
            {
                await _featureGateService.InvalidateTenantCacheAsync(tenant.Id, tenant.Features);
            }

            return Ok(new
            {
                success = true,
                syncedTenantsCount = matchingTenants.Count,
                plan = new
                {
                    planKey = config.PlanKey,
                    monthlyPriceIqd = config.MonthlyPriceIqd,
                    annualPriceIqd = config.AnnualPriceIqd,
                    monthlyPriceUsd = config.MonthlyPriceUsd,
                    annualPriceUsd = config.AnnualPriceUsd,
                    maxUsers = config.MaxUsers,
                    maxWarehouses = config.MaxWarehouses,
                    maxBranches = config.MaxBranches,
                    monthlyAiRequests = config.MonthlyAiRequests,
                    includedFeatures = config.IncludedFeatures ?? new List<string>(),
                    updatedAt = config.UpdatedAt
                }
            });
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync(ct);
            _logger.LogError(ex, "Failed updating platform plan {PlanKey}", canonicalKey);
            return StatusCode(500, new { success = false, errorCode = "ERR_SUBSCRIPTION_UPDATE_FAILED" });
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // PAGE 4 — Platform Revenue & Billing
    // ═══════════════════════════════════════════════════════════════════════════

    [HttpGet("billing/summary")]
    public async Task<ActionResult> GetBillingSummary(CancellationToken ct)
    {
        if (!IsCallerPlatformSuperAdmin()) return ForbiddenResult();

        var now = DateTime.UtcNow;
        var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);

        var payments = await _dbContext.PlatformBillingPayments
            .AsNoTracking()
            .OrderByDescending(p => p.PaidAt)
            .Take(200)
            .ToListAsync(ct);

        var tenants = await _dbContext.Tenants.AsNoTracking().ToListAsync(ct);
        var activeSubscriptionsCount = tenants.Count(t => t.IsActive);

        var upcomingRenewals = tenants
            .Where(t =>
                t.IsActive &&
                t.BillingCycleType != BillingCycle.Lifetime &&
                (t.SubscriptionExpiresAt ?? t.ExpiresAt).HasValue &&
                (t.SubscriptionExpiresAt ?? t.ExpiresAt)!.Value <= now.AddDays(14))
            .OrderBy(t => t.SubscriptionExpiresAt ?? t.ExpiresAt)
            .Select(t => new
            {
                tenantId = t.Id.ToString(),
                tenantName = t.Name,
                slug = t.Slug,
                planTier = PlanEntitlementsRegistry.ToCanonicalTierName(PlanEntitlementsRegistry.ResolveEffectivePlan(t)),
                expiresAt = t.SubscriptionExpiresAt ?? t.ExpiresAt
            })
            .ToList();

        var monthlyIqd = payments
            .Where(p => p.PaidAt >= monthStart && string.Equals(p.Currency, "IQD", StringComparison.OrdinalIgnoreCase))
            .Sum(p => p.Amount);
        var monthlyUsd = payments
            .Where(p => p.PaidAt >= monthStart && string.Equals(p.Currency, "USD", StringComparison.OrdinalIgnoreCase))
            .Sum(p => p.Amount);

        return Ok(new
        {
            success = true,
            kpis = new
            {
                monthlyRevenueIqd = monthlyIqd,
                monthlyRevenueUsd = monthlyUsd,
                activeSubscriptionsCount,
                upcomingRenewalsCount = upcomingRenewals.Count
            },
            upcomingRenewals,
            payments = payments.Select(p => new
            {
                id = p.Id.ToString(),
                tenantId = p.TenantId.ToString(),
                tenantName = p.TenantName,
                planTier = p.PlanTier,
                billingCycle = p.BillingCycle,
                amount = p.Amount,
                currency = p.Currency,
                paymentMethod = p.PaymentMethod,
                receiptNumber = p.ReceiptNumber,
                notes = p.Notes ?? string.Empty,
                paidAt = p.PaidAt,
                recordedBy = p.RecordedBy ?? string.Empty
            })
        });
    }

    [HttpPost("billing/payments")]
    public async Task<ActionResult> RecordBillingPayment(
        [FromBody] RecordPlatformPaymentRequestDto request,
        CancellationToken ct)
    {
        if (!IsCallerPlatformSuperAdmin()) return ForbiddenResult();

        if (request == null || request.TenantId == Guid.Empty || request.Amount <= 0)
        {
            return BadRequest(new { success = false, errorCode = "ERR_INVALID_PAYMENT_PAYLOAD" });
        }

        var tenant = await _dbContext.Tenants.FirstOrDefaultAsync(t => t.Id == request.TenantId, ct);
        if (tenant == null)
        {
            return NotFound(new { success = false, errorCode = "ERR_TENANT_NOT_FOUND" });
        }

        var plan = PlanEntitlementsRegistry.ParsePlan(request.PlanTier, tenant.PlanType);
        var cycle = TenantPlanService.ParseBillingCycle(request.BillingCycle, BillingCycle.Monthly);
        var cleanCurrency = string.Equals(request.Currency, "USD", StringComparison.OrdinalIgnoreCase) ? "USD" : "IQD";
        var allowedMethods = new[] { "ZainCash", "QiCard", "Cash", "BankTransfer" };
        var cleanMethod = allowedMethods.FirstOrDefault(m => string.Equals(m, request.PaymentMethod?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "Cash";
        var receipt = string.IsNullOrWhiteSpace(request.ReceiptNumber)
            ? $"SUB-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..5].ToUpperInvariant()}"
            : request.ReceiptNumber.Trim();

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(ct);
        try
        {
            var payment = new PlatformBillingPayment
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
                TenantName = tenant.Name,
                PlanTier = PlanEntitlementsRegistry.ToCanonicalTierName(plan),
                BillingCycle = cycle.ToString(),
                Amount = request.Amount,
                Currency = cleanCurrency,
                PaymentMethod = cleanMethod,
                ReceiptNumber = receipt,
                Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
                PaidAt = DateTime.UtcNow,
                RecordedBy = CallerActorName,
                CreatedAt = DateTime.UtcNow
            };

            await _dbContext.PlatformBillingPayments.AddAsync(payment, ct);

            // Extend tenant subscription cleanly if requested
            if (request.RenewTenantSubscription)
            {
                var baseDate = (tenant.SubscriptionExpiresAt ?? tenant.ExpiresAt) > DateTime.UtcNow
                    ? (tenant.SubscriptionExpiresAt ?? tenant.ExpiresAt)!.Value
                    : DateTime.UtcNow;
                var nextExpiry = cycle == BillingCycle.Lifetime
                    ? (DateTime?)null
                    : cycle == BillingCycle.Annual
                        ? baseDate.AddYears(1)
                        : baseDate.AddMonths(1);
                tenant.IsActive = true;
                tenant.TrialEndsAt = null;
                PlanEntitlementsRegistry.ApplyPlanToTenant(tenant, plan, cycle, nextExpiry);
            }

            await _dbContext.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            if (request.RenewTenantSubscription)
            {
                await _featureGateService.InvalidateTenantCacheAsync(tenant.Id, tenant.Features);
            }

            return Created(string.Empty, new
            {
                success = true,
                payment = new
                {
                    id = payment.Id.ToString(),
                    tenantId = payment.TenantId.ToString(),
                    tenantName = payment.TenantName,
                    planTier = payment.PlanTier,
                    billingCycle = payment.BillingCycle,
                    amount = payment.Amount,
                    currency = payment.Currency,
                    paymentMethod = payment.PaymentMethod,
                    receiptNumber = payment.ReceiptNumber,
                    notes = payment.Notes ?? string.Empty,
                    paidAt = payment.PaidAt,
                    recordedBy = payment.RecordedBy ?? string.Empty
                }
            });
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync(ct);
            _logger.LogError(ex, "Failed recording platform payment for tenant {TenantId}", request.TenantId);
            return StatusCode(500, new { success = false, errorCode = "ERR_PAYMENT_RECORD_FAILED" });
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // PAGE 5 — System Health & Full Platform Backup
    // ═══════════════════════════════════════════════════════════════════════════

    [HttpGet("system-health")]
    public async Task<ActionResult> GetSystemHealth(CancellationToken ct)
    {
        if (!IsCallerPlatformSuperAdmin()) return ForbiddenResult();

        var dbHealthy = false;
        long dbLatencyMs = 0;
        long dbSizeBytes = 0;
        var sw = Stopwatch.StartNew();
        try
        {
            dbHealthy = await _dbContext.Database.CanConnectAsync(ct);
            sw.Stop();
            dbLatencyMs = sw.ElapsedMilliseconds;

            if (dbHealthy)
            {
                var conn = _dbContext.Database.GetDbConnection();
                var openedHere = conn.State != System.Data.ConnectionState.Open;
                if (openedHere)
                {
                    await _dbContext.Database.OpenConnectionAsync(ct);
                }
                try
                {
                    await using var cmd = conn.CreateCommand();
                    cmd.CommandText = "SELECT pg_database_size(current_database())";
                    var result = await cmd.ExecuteScalarAsync(ct);
                    if (result != null && result != DBNull.Value)
                    {
                        dbSizeBytes = Convert.ToInt64(result);
                    }
                }
                finally
                {
                    if (openedHere)
                    {
                        await _dbContext.Database.CloseConnectionAsync();
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "PostgreSQL health probe failed");
            dbHealthy = false;
        }

        var redisConfigured = _redis != null;
        var redisHealthy = false;
        long redisLatencyMs = 0;
        if (_redis != null)
        {
            try
            {
                var pingSw = Stopwatch.StartNew();
                var ping = await _redis.GetDatabase().PingAsync();
                pingSw.Stop();
                redisHealthy = _redis.IsConnected;
                redisLatencyMs = (long)Math.Round(ping.TotalMilliseconds);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Redis health probe failed");
            }
        }

        var activeTenantsCount = await _dbContext.Tenants.AsNoTracking().CountAsync(t => t.IsActive, ct);
        var totalTenantsCount = await _dbContext.Tenants.AsNoTracking().CountAsync(ct);
        var totalUsersCount = await _dbContext.Users.IgnoreQueryFilters().AsNoTracking().CountAsync(ct);
        var proc = Process.GetCurrentProcess();
        var memoryMb = Math.Round(proc.WorkingSet64 / (1024.0 * 1024.0), 1);
        var uptimeSeconds = (long)(DateTime.UtcNow - ProcessStartedAtUtc).TotalSeconds;

        return Ok(new
        {
            success = true,
            checkedAtUtc = DateTime.UtcNow,
            api = new
            {
                status = "healthy",
                uptimeSeconds,
                memoryMb,
                runtime = Environment.Version.ToString()
            },
            database = new
            {
                status = dbHealthy ? "healthy" : "unhealthy",
                latencyMs = dbLatencyMs,
                sizeBytes = dbSizeBytes,
                provider = "PostgreSQL"
            },
            redis = new
            {
                status = !redisConfigured ? "not_configured" : (redisHealthy ? "healthy" : "unhealthy"),
                configured = redisConfigured,
                latencyMs = redisLatencyMs
            },
            metrics = new
            {
                activeTenantsCount,
                totalTenantsCount,
                totalUsersCount
            }
        });
    }

    [HttpGet("backup/export")]
    public async Task<IActionResult> ExportPlatformBackup(CancellationToken ct)
    {
        if (!IsCallerPlatformSuperAdmin()) return ForbiddenResult();

        var tenants = await _dbContext.Tenants.AsNoTracking().OrderBy(t => t.CreatedAt).ToListAsync(ct);
        var users = await _dbContext.Users.IgnoreQueryFilters().AsNoTracking()
            .Select(u => new
            {
                u.Id,
                u.TenantId,
                u.Username,
                u.FullName,
                u.Email,
                u.Phone,
                Role = u.Role.ToString(),
                u.BranchId,
                u.IsActive,
                u.CreatedAt,
                u.LastLoginAt
            })
            .ToListAsync(ct);
        var plans = await _dbContext.PlatformPlanConfigs.AsNoTracking().ToListAsync(ct);
        var payments = await _dbContext.PlatformBillingPayments.AsNoTracking().OrderByDescending(p => p.PaidAt).ToListAsync(ct);

        var snapshot = new
        {
            exportedAtUtc = DateTime.UtcNow,
            exportedBy = CallerActorName,
            platformVersion = "ZiloX-Platform-Backup-v1",
            tenants,
            users,
            plans,
            payments
        };

        var json = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true });
        var bytes = Encoding.UTF8.GetBytes(json);
        var fileName = $"zilox-platform-backup-{DateTime.UtcNow:yyyyMMdd-HHmmss}.json";
        return File(bytes, "application/json; charset=utf-8", fileName);
    }
}

public sealed class UpdatePlatformPlanConfigRequestDto
{
    public decimal MonthlyPriceIqd { get; set; }
    public decimal AnnualPriceIqd { get; set; }
    public decimal MonthlyPriceUsd { get; set; }
    public decimal AnnualPriceUsd { get; set; }
    public int? MaxUsers { get; set; }
    public int? MaxWarehouses { get; set; }
    public int? MaxBranches { get; set; }
    public int MonthlyAiRequests { get; set; }
    public List<string>? IncludedFeatures { get; set; }
}

public sealed class RecordPlatformPaymentRequestDto
{
    public Guid TenantId { get; set; }
    public string? PlanTier { get; set; }
    public string? BillingCycle { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "IQD";
    public string PaymentMethod { get; set; } = "Cash";
    public string? ReceiptNumber { get; set; }
    public string? Notes { get; set; }
    public bool RenewTenantSubscription { get; set; } = true;
}
