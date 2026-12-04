using Microsoft.EntityFrameworkCore;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;

namespace ERP.Warehouse.Api.Services;

public record CheckoutLoyaltyResult(
    decimal PointsEarned,
    decimal PointsRedeemed,
    decimal LoyaltyDiscountAmount,
    decimal RealizedProfit,
    decimal CustomerBalanceAfter
);

public interface ILoyaltyService
{
    Task<LoyaltySettingsDto> GetSettingsAsync(CancellationToken ct = default);
    Task<LoyaltySettingsDto> UpdateSettingsAsync(UpdateLoyaltySettingsRequestDto request, string actorName, CancellationToken ct = default);
    Task<LoyaltySettingsDto> ToggleSettingsAsync(ToggleLoyaltySettingsRequestDto request, string actorName, CancellationToken ct = default);
    Task<CustomerLoyaltySummaryDto?> GetCustomerLoyaltySummaryAsync(Guid customerId, CancellationToken ct = default);
    Task<List<LoyaltyTransactionDto>> GetTransactionsAsync(Guid? customerId = null, int limit = 100, CancellationToken ct = default);
    Task<LoyaltyTransactionDto> AdjustPointsManuallyAsync(LoyaltyManualAdjustmentDto request, string actorName, CancellationToken ct = default);
    Task ResetCustomerLoyaltyPinAsync(Guid customerId, string? temporaryPin, string actorName, CancellationToken ct = default);
    Task<LoyaltyNotificationDto> SendLoyaltyNotificationAsync(SendLoyaltyNotificationRequestDto request, string actorName, CancellationToken ct = default);
    Task<List<LoyaltyRecipientDto>> GetLoyaltyRecipientsAsync(CancellationToken ct = default);
    Task<SendLoyaltyCampaignResultDto> SendLoyaltyCampaignAsync(SendLoyaltyCampaignRequestDto request, string actorName, CancellationToken ct = default);

    Task<CheckoutLoyaltyResult> ApplyCheckoutLoyaltyInTransactionAsync(
        Customer customer,
        SalesInvoice invoice,
        decimal lineProfitsSum,
        decimal otherInvoiceDiscounts,
        decimal maxRedeemableCurrencyCap,
        decimal requestedRedeemPoints,
        string actorName,
        string? customerLoyaltyPin = null,
        string? applyPointsPolicy = null,
        CancellationToken ct = default);

    Task<decimal> UnlockFrozenPointsForInvoiceAsync(
        Guid invoiceId,
        Guid? installmentPlanId,
        string actorName,
        CancellationToken ct = default);

    Task<decimal> ReversePointsForReturnInTransactionAsync(
        SalesInvoice invoice,
        SalesInvoiceItem returnedItem,
        RmaReturnRequest rmaRecord,
        decimal returnedUnitCost,
        string actorName,
        CancellationToken ct = default);
}

public class LoyaltyService : ILoyaltyService
{
    private readonly AppDbContext _context;
    private readonly ITenantProvider _tenantProvider;
    private readonly IWebPushService? _webPushService;
    private readonly IAuditLogService? _auditLogService;
    private readonly IRealtimeEventPublisher? _realtimePublisher;

    public LoyaltyService(
        AppDbContext context,
        ITenantProvider tenantProvider,
        IWebPushService? webPushService = null,
        IAuditLogService? auditLogService = null,
        IRealtimeEventPublisher? realtimePublisher = null)
    {
        _context = context;
        _tenantProvider = tenantProvider;
        _webPushService = webPushService;
        _auditLogService = auditLogService;
        _realtimePublisher = realtimePublisher;
    }

    public async Task<LoyaltySettingsDto> GetSettingsAsync(CancellationToken ct = default)
    {
        var entity = await GetEffectiveSettingsEntityAsync(ct);
        var dto = MapSettingsToDto(entity);
        if (string.IsNullOrWhiteSpace(dto.PublicSlug) || string.IsNullOrWhiteSpace(dto.AppDisplayName))
        {
            var tenantId = _tenantProvider.CurrentTenantId;
            var tenant = tenantId.HasValue
                ? await _context.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId.Value, ct)
                : null;
            if (string.IsNullOrWhiteSpace(dto.PublicSlug))
            {
                dto.PublicSlug = BuildSlugCandidate(tenant?.Slug, tenant?.Name) ?? "store-loyalty";
            }
            if (string.IsNullOrWhiteSpace(dto.AppDisplayName))
            {
                dto.AppDisplayName = NormalizeAppDisplayName(null, tenant?.Name ?? "Store");
            }
            if (string.IsNullOrWhiteSpace(dto.LogoUrl) && !string.IsNullOrWhiteSpace(tenant?.LogoUrl))
            {
                dto.LogoUrl = tenant.LogoUrl;
            }
        }
        return dto;
    }

    public async Task<LoyaltySettingsDto> UpdateSettingsAsync(
        UpdateLoyaltySettingsRequestDto request,
        string actorName,
        CancellationToken ct = default)
    {
        if (request.ProfitUnitAmount <= 0m || request.PointsEarnedPerUnit < 0m ||
            request.PointsRedemptionUnit <= 0m || request.CurrencyValuePerUnit < 0m ||
            request.MinRedeemablePoints < 0m || (request.WelcomeBonusPoints ?? 10) < 0)
        {
            throw new ApplicationException("ERR_INVALID_LOYALTY_CONFIG");
        }

        var normalizedBrandHex = NormalizeHexColor(request.BrandColorHex);
        if (normalizedBrandHex == null)
        {
            throw new ApplicationException("ERR_INVALID_LOYALTY_CONFIG");
        }

        var tenantId = _tenantProvider.CurrentTenantId;
        var tenant = tenantId.HasValue
            ? await _context.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId.Value, ct)
            : null;

        var normalizedSlug = await ResolveUniqueSlugAsync(request.PublicSlug, tenant?.Slug, tenant?.Name, tenantId, ct);
        var displayName = NormalizeAppDisplayName(request.AppDisplayName, tenant?.Name ?? "Loyalty");

        var existing = await _context.LoyaltySettings
            .FirstOrDefaultAsync(ls => ls.TenantId == tenantId, ct);

        var now = DateTime.UtcNow;
        var prevIsEnabled = existing?.IsLoyaltyEnabled ?? true;
        var prevCatalogEnabled = existing?.IsRewardsCatalogEnabled ?? true;
        if (existing == null)
        {
            existing = new LoyaltySettings
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                IsLoyaltyEnabled = request.IsLoyaltyEnabled,
                IsRewardsCatalogEnabled = request.IsRewardsCatalogEnabled ?? true,
                ProfitUnitAmount = request.ProfitUnitAmount,
                PointsEarnedPerUnit = request.PointsEarnedPerUnit,
                PointsRedemptionUnit = request.PointsRedemptionUnit,
                CurrencyValuePerUnit = request.CurrencyValuePerUnit,
                MinRedeemablePoints = request.MinRedeemablePoints,
                PublicSlug = normalizedSlug,
                AppDisplayName = displayName,
                LogoUrl = string.IsNullOrWhiteSpace(request.LogoUrl) ? tenant?.LogoUrl : request.LogoUrl.Trim(),
                BrandColorHex = normalizedBrandHex,
                WelcomeBonusPoints = request.WelcomeBonusPoints ?? 10,
                RequirePinOnPosRedemption = request.RequirePinOnPosRedemption ?? true,
                InstallmentPointsPolicy = NormalizeInstallmentPolicy(request.InstallmentPointsPolicy),
                UpdatedBy = actorName,
                CreatedAt = now,
                UpdatedAt = now
            };
            _context.LoyaltySettings.Add(existing);
        }
        else
        {
            existing.IsLoyaltyEnabled = request.IsLoyaltyEnabled;
            if (request.IsRewardsCatalogEnabled.HasValue)
            {
                existing.IsRewardsCatalogEnabled = request.IsRewardsCatalogEnabled.Value;
            }
            existing.ProfitUnitAmount = request.ProfitUnitAmount;
            existing.PointsEarnedPerUnit = request.PointsEarnedPerUnit;
            existing.PointsRedemptionUnit = request.PointsRedemptionUnit;
            existing.CurrencyValuePerUnit = request.CurrencyValuePerUnit;
            existing.MinRedeemablePoints = request.MinRedeemablePoints;
            existing.PublicSlug = normalizedSlug;
            existing.AppDisplayName = displayName;
            existing.LogoUrl = request.LogoUrl != null ? (string.IsNullOrWhiteSpace(request.LogoUrl) ? null : request.LogoUrl.Trim()) : existing.LogoUrl;
            existing.BrandColorHex = normalizedBrandHex;
            existing.WelcomeBonusPoints = request.WelcomeBonusPoints ?? existing.WelcomeBonusPoints;
            if (request.RequirePinOnPosRedemption.HasValue)
            {
                existing.RequirePinOnPosRedemption = request.RequirePinOnPosRedemption.Value;
            }
            if (!string.IsNullOrWhiteSpace(request.InstallmentPointsPolicy))
            {
                existing.InstallmentPointsPolicy = NormalizeInstallmentPolicy(request.InstallmentPointsPolicy);
            }
            existing.UpdatedBy = actorName;
            existing.UpdatedAt = now;
        }

        var toggleChanged = prevIsEnabled != existing.IsLoyaltyEnabled || prevCatalogEnabled != existing.IsRewardsCatalogEnabled;
        _context.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            UserId = actorName,
            Username = actorName,
            Action = toggleChanged ? "LOYALTY_SETTINGS_TOGGLED" : "LOYALTY_SETTINGS_UPDATE",
            EntityName = "loyalty_settings",
            EntityId = existing.PublicSlug ?? existing.Id.ToString(),
            OldValues = toggleChanged ? System.Text.Json.JsonSerializer.Serialize(new
            {
                isEnabled = prevIsEnabled,
                isRewardsCatalogEnabled = prevCatalogEnabled
            }) : null,
            NewValues = System.Text.Json.JsonSerializer.Serialize(new
            {
                isLoyaltyEnabled = existing.IsLoyaltyEnabled,
                isRewardsCatalogEnabled = existing.IsRewardsCatalogEnabled,
                profitUnitAmount = existing.ProfitUnitAmount,
                pointsEarnedPerUnit = existing.PointsEarnedPerUnit,
                publicSlug = existing.PublicSlug,
                requirePinOnPosRedemption = existing.RequirePinOnPosRedemption
            }),
            Timestamp = now
        });

        await _context.SaveChangesAsync(ct);
        if (_realtimePublisher != null && tenantId.HasValue && tenantId.Value != Guid.Empty)
        {
            await _realtimePublisher.PublishTenantEventAsync(tenantId.Value, RealtimeEventTypes.LoyaltyUpdated, existing.PublicSlug, ct);
            await _realtimePublisher.PublishLoyaltyStoreEventAsync(tenantId.Value, existing.PublicSlug, ct);
        }
        return MapSettingsToDto(existing);
    }

    public async Task<LoyaltySettingsDto> ToggleSettingsAsync(
        ToggleLoyaltySettingsRequestDto request,
        string actorName,
        CancellationToken ct = default)
    {
        var tenantId = _tenantProvider.CurrentTenantId;
        await using var tx = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            var existing = await _context.LoyaltySettings
                .FirstOrDefaultAsync(ls => ls.TenantId == tenantId, ct);

            var now = DateTime.UtcNow;
            var prevIsEnabled = existing?.IsLoyaltyEnabled ?? true;
            var prevCatalogEnabled = existing?.IsRewardsCatalogEnabled ?? true;

            if (existing == null)
            {
                var tenant = tenantId.HasValue
                    ? await _context.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId.Value, ct)
                    : null;

                existing = new LoyaltySettings
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    IsLoyaltyEnabled = request.IsEnabled ?? true,
                    IsRewardsCatalogEnabled = request.IsRewardsCatalogEnabled ?? true,
                    PublicSlug = BuildSlugCandidate(tenant?.Slug, tenant?.Name) ?? "store-loyalty",
                    AppDisplayName = NormalizeAppDisplayName(null, tenant?.Name ?? "Store"),
                    LogoUrl = tenant?.LogoUrl,
                    UpdatedBy = actorName,
                    CreatedAt = now,
                    UpdatedAt = now
                };
                _context.LoyaltySettings.Add(existing);
            }
            else
            {
                if (request.IsEnabled.HasValue)
                {
                    existing.IsLoyaltyEnabled = request.IsEnabled.Value;
                }
                if (request.IsRewardsCatalogEnabled.HasValue)
                {
                    existing.IsRewardsCatalogEnabled = request.IsRewardsCatalogEnabled.Value;
                }
                existing.UpdatedBy = actorName;
                existing.UpdatedAt = now;
            }

            _context.AuditLogs.Add(new AuditLog
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                UserId = actorName,
                Username = actorName,
                Action = "LOYALTY_SETTINGS_TOGGLED",
                EntityName = "loyalty_settings",
                EntityId = existing.PublicSlug ?? existing.Id.ToString(),
                OldValues = System.Text.Json.JsonSerializer.Serialize(new
                {
                    isEnabled = prevIsEnabled,
                    isRewardsCatalogEnabled = prevCatalogEnabled
                }),
                NewValues = System.Text.Json.JsonSerializer.Serialize(new
                {
                    isEnabled = existing.IsLoyaltyEnabled,
                    isRewardsCatalogEnabled = existing.IsRewardsCatalogEnabled
                }),
                Timestamp = now
            });

            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            if (_realtimePublisher != null && tenantId.HasValue && tenantId.Value != Guid.Empty)
            {
                await _realtimePublisher.PublishTenantEventAsync(tenantId.Value, RealtimeEventTypes.LoyaltyUpdated, existing.PublicSlug, ct);
                await _realtimePublisher.PublishLoyaltyStoreEventAsync(tenantId.Value, existing.PublicSlug, ct);
            }
            return MapSettingsToDto(existing);
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
    }

    public async Task<CustomerLoyaltySummaryDto?> GetCustomerLoyaltySummaryAsync(Guid customerId, CancellationToken ct = default)
    {
        var customer = await _context.Customers
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == customerId && c.IsActive, ct);

        if (customer == null) return null;

        var settings = await GetEffectiveSettingsEntityAsync(ct);
        var txs = await GetTransactionsAsync(customerId, 100, ct);
        var currencyEquivalent = settings.PointsRedemptionUnit > 0m
            ? Math.Round((customer.LoyaltyPointsBalance / settings.PointsRedemptionUnit) * settings.CurrencyValuePerUnit, 4)
            : 0m;

        return new CustomerLoyaltySummaryDto
        {
            CustomerId = customer.Id,
            CustomerName = customer.Name,
            IsDefaultCashCustomer = customer.IsDefaultCashCustomer,
            LoyaltyPointsBalance = customer.LoyaltyPointsBalance,
            MinRedeemablePoints = settings.MinRedeemablePoints,
            CurrencyEquivalent = Math.Max(0m, currencyEquivalent),
            IsLoyaltyEnabled = settings.IsLoyaltyEnabled,
            IsEligibleToRedeem = settings.IsLoyaltyEnabled
                && !customer.IsDefaultCashCustomer
                && customer.LoyaltyPointsBalance >= settings.MinRedeemablePoints,
            Transactions = txs
        };
    }

    public async Task<List<LoyaltyTransactionDto>> GetTransactionsAsync(Guid? customerId = null, int limit = 100, CancellationToken ct = default)
    {
        var query = _context.LoyaltyTransactions
            .Include(lt => lt.Customer)
            .Include(lt => lt.Invoice)
            .Include(lt => lt.ReturnRequest)
            .AsNoTracking()
            .OrderByDescending(lt => lt.CreatedAt)
            .AsQueryable();

        if (customerId.HasValue && customerId.Value != Guid.Empty)
        {
            query = query.Where(lt => lt.CustomerId == customerId.Value);
        }

        return await query
            .Take(Math.Clamp(limit, 1, 500))
            .Select(lt => new LoyaltyTransactionDto
            {
                Id = lt.Id,
                CustomerId = lt.CustomerId,
                CustomerName = lt.Customer != null ? lt.Customer.Name : null,
                InvoiceId = lt.InvoiceId,
                InvoiceNumber = lt.Invoice != null ? lt.Invoice.InvoiceNumber : null,
                ReturnId = lt.ReturnId,
                RmaNumber = lt.ReturnRequest != null ? lt.ReturnRequest.RmaNumber : null,
                Type = lt.Type,
                PointsChange = lt.PointsChange,
                ProfitBasis = lt.ProfitBasis,
                BalanceAfter = lt.BalanceAfter,
                Notes = lt.Notes,
                CreatedBy = lt.CreatedBy,
                CreatedAt = lt.CreatedAt
            })
            .ToListAsync(ct);
    }

    public async Task<LoyaltyTransactionDto> AdjustPointsManuallyAsync(
        LoyaltyManualAdjustmentDto request,
        string actorName,
        CancellationToken ct = default)
    {
        var customer = await _context.Customers.FirstOrDefaultAsync(c => c.Id == request.CustomerId && c.IsActive, ct);
        if (customer == null)
        {
            throw new ApplicationException("ERR_CUSTOMER_NOT_FOUND");
        }
        if (customer.IsDefaultCashCustomer || string.Equals(customer.Code, "WALK-IN-CASH", StringComparison.OrdinalIgnoreCase))
        {
            throw new ApplicationException("ERR_LOYALTY_WALKIN_NOT_ALLOWED");
        }

        var now = DateTime.UtcNow;
        var previousBalance = customer.LoyaltyPointsBalance;
        customer.LoyaltyPointsBalance = Math.Round(customer.LoyaltyPointsBalance + request.PointsChange, 4);
        customer.UpdatedAt = now;

        var entry = new LoyaltyTransaction
        {
            Id = Guid.NewGuid(),
            TenantId = customer.TenantId ?? _tenantProvider.CurrentTenantId,
            CustomerId = customer.Id,
            Type = LoyaltyTransactionTypes.ManualAdjustment,
            PointsChange = Math.Round(request.PointsChange, 4),
            ProfitBasis = 0.0000m,
            BalanceAfter = customer.LoyaltyPointsBalance,
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? "Manual adjustment" : request.Notes.Trim(),
            CreatedBy = actorName,
            CreatedAt = now
        };

        _context.LoyaltyTransactions.Add(entry);
        _auditLogService?.QueueLog(
            action: "LOYALTY_POINTS_ADJUSTMENT",
            entityName: "customers",
            entityId: customer.Id.ToString(),
            oldValues: new { loyaltyPointsBalance = previousBalance },
            newValues: new
            {
                customerName = customer.Name,
                loyaltyPointsBalance = customer.LoyaltyPointsBalance,
                pointsChange = entry.PointsChange,
                notes = entry.Notes
            },
            tenantIdOverride: entry.TenantId,
            userIdOverride: actorName,
            usernameOverride: actorName);

        await _context.SaveChangesAsync(ct);

        var adjTenantId = customer.TenantId ?? _tenantProvider.CurrentTenantId;
        if (_realtimePublisher != null && adjTenantId.HasValue && adjTenantId.Value != Guid.Empty)
        {
            await _realtimePublisher.PublishTenantEventAsync(adjTenantId.Value, RealtimeEventTypes.LoyaltyUpdated, customer.Id.ToString(), ct);
            await _realtimePublisher.PublishLoyaltyCustomerEventAsync(adjTenantId.Value, customer.Id, entry.Id.ToString(), ct);
        }

        return new LoyaltyTransactionDto
        {
            Id = entry.Id,
            CustomerId = entry.CustomerId,
            CustomerName = customer.Name,
            Type = entry.Type,
            PointsChange = entry.PointsChange,
            ProfitBasis = entry.ProfitBasis,
            BalanceAfter = entry.BalanceAfter,
            Notes = entry.Notes,
            CreatedBy = entry.CreatedBy,
            CreatedAt = entry.CreatedAt
        };
    }

    public async Task<CheckoutLoyaltyResult> ApplyCheckoutLoyaltyInTransactionAsync(
        Customer customer,
        SalesInvoice invoice,
        decimal lineProfitsSum,
        decimal otherInvoiceDiscounts,
        decimal maxRedeemableCurrencyCap,
        decimal requestedRedeemPoints,
        string actorName,
        string? customerLoyaltyPin = null,
        string? applyPointsPolicy = null,
        CancellationToken ct = default)
    {
        var settings = await GetEffectiveSettingsEntityAsync(ct);
        var now = DateTime.UtcNow;
        bool isWalkIn = customer.IsDefaultCashCustomer || string.Equals(customer.Code, "WALK-IN-CASH", StringComparison.OrdinalIgnoreCase);

        decimal redeemedPoints = 0.0000m;
        decimal loyaltyDiscount = 0.0000m;

        // 1. Points Redemption (Atomic validation & deduction)
        if (requestedRedeemPoints > 0m)
        {
            if (!settings.IsLoyaltyEnabled)
            {
                throw new ApplicationException("ERR_LOYALTY_SYSTEM_DISABLED");
            }
            if (isWalkIn)
            {
                throw new ApplicationException("ERR_LOYALTY_WALKIN_NOT_ALLOWED");
            }
            if (settings.RequirePinOnPosRedemption && !string.IsNullOrEmpty(customer.LoyaltyPinHash))
            {
                if (customer.LoyaltyPinLockedUntil.HasValue && customer.LoyaltyPinLockedUntil.Value > DateTimeOffset.UtcNow)
                {
                    throw new ApplicationException("ERR_LOYALTY_PIN_LOCKED");
                }
                var normalizedPin = NormalizeWesternDigits(customerLoyaltyPin);
                if (string.IsNullOrWhiteSpace(normalizedPin))
                {
                    throw new ApplicationException("ERR_LOYALTY_PIN_REQUIRED");
                }
                if (normalizedPin.Length != 4 || !PasswordHasher.Verify(normalizedPin, customer.LoyaltyPinHash))
                {
                    throw new ApplicationException("ERR_INVALID_LOYALTY_PIN");
                }
            }
            if (customer.LoyaltyPointsBalance < settings.MinRedeemablePoints)
            {
                throw new ApplicationException("ERR_BELOW_MIN_REDEEM_POINTS");
            }
            if (requestedRedeemPoints > customer.LoyaltyPointsBalance)
            {
                throw new ApplicationException("ERR_INSUFFICIENT_LOYALTY_POINTS");
            }

            if (settings.PointsRedemptionUnit > 0m && settings.CurrencyValuePerUnit > 0m && maxRedeemableCurrencyCap > 0m)
            {
                var requestedDiscount = Math.Round((requestedRedeemPoints / settings.PointsRedemptionUnit) * settings.CurrencyValuePerUnit, 4);
                loyaltyDiscount = Math.Min(requestedDiscount, Math.Max(0m, maxRedeemableCurrencyCap));

                redeemedPoints = requestedDiscount > 0m && loyaltyDiscount < requestedDiscount
                    ? Math.Round((loyaltyDiscount / settings.CurrencyValuePerUnit) * settings.PointsRedemptionUnit, 4)
                    : Math.Round(requestedRedeemPoints, 4);

                redeemedPoints = Math.Min(redeemedPoints, customer.LoyaltyPointsBalance);

                if (redeemedPoints > 0m)
                {
                    customer.LoyaltyPointsBalance = Math.Round(customer.LoyaltyPointsBalance - redeemedPoints, 4);
                    customer.UpdatedAt = now;

                    _context.LoyaltyTransactions.Add(new LoyaltyTransaction
                    {
                        Id = Guid.NewGuid(),
                        TenantId = customer.TenantId ?? _tenantProvider.CurrentTenantId,
                        CustomerId = customer.Id,
                        InvoiceId = invoice.Id,
                        Type = LoyaltyTransactionTypes.Redeemed,
                        PointsChange = -redeemedPoints,
                        ProfitBasis = 0.0000m,
                        BalanceAfter = customer.LoyaltyPointsBalance,
                        Notes = $"Redeemed {redeemedPoints:0.##} pts for discount on {invoice.InvoiceNumber}",
                        CreatedBy = actorName,
                        CreatedAt = now
                    });
                }
            }
        }

        // 2. Profit-Based Points Earning (Strictly Actual Realized Profit, Registered Customers Only)
        decimal realizedProfit = Math.Round(Math.Max(0m, lineProfitsSum - otherInvoiceDiscounts - loyaltyDiscount), 4);
        decimal earnedPoints = 0.0000m;

        bool isDeferredPayment = string.Equals(invoice.PaymentMethod, "INSTALLMENT", StringComparison.OrdinalIgnoreCase)
            || string.Equals(invoice.PaymentMethod, "CREDIT", StringComparison.OrdinalIgnoreCase)
            || string.Equals(invoice.PaymentMethod, "CUSTOMER_ACCOUNT_DEBIT", StringComparison.OrdinalIgnoreCase);

        var effectivePolicy = !isDeferredPayment
            ? "Immediate"
            : (!string.IsNullOrWhiteSpace(applyPointsPolicy) && !string.Equals(applyPointsPolicy, "Default", StringComparison.OrdinalIgnoreCase)
                ? NormalizeInstallmentPolicy(applyPointsPolicy)
                : NormalizeInstallmentPolicy(settings.InstallmentPointsPolicy));

        if (settings.IsLoyaltyEnabled && !isWalkIn && effectivePolicy != "NoPoints" && realizedProfit > 0m && settings.ProfitUnitAmount > 0m && settings.PointsEarnedPerUnit > 0m)
        {
            earnedPoints = Math.Floor((realizedProfit / settings.ProfitUnitAmount) * settings.PointsEarnedPerUnit);
            if (earnedPoints > 0m)
            {
                bool freezePoints = effectivePolicy == "FreezeUntilPaid";
                if (freezePoints)
                {
                    customer.PendingLoyaltyPointsBalance = Math.Round(customer.PendingLoyaltyPointsBalance + earnedPoints, 4);
                }
                else
                {
                    customer.LoyaltyPointsBalance = Math.Round(customer.LoyaltyPointsBalance + earnedPoints, 4);
                }
                customer.UpdatedAt = now;

                _context.LoyaltyTransactions.Add(new LoyaltyTransaction
                {
                    Id = Guid.NewGuid(),
                    TenantId = customer.TenantId ?? _tenantProvider.CurrentTenantId,
                    CustomerId = customer.Id,
                    InvoiceId = invoice.Id,
                    Type = LoyaltyTransactionTypes.Earned,
                    PointsChange = earnedPoints,
                    ProfitBasis = realizedProfit,
                    BalanceAfter = customer.LoyaltyPointsBalance,
                    Status = freezePoints ? "FrozenPendingPayment" : "Active",
                    Notes = freezePoints
                        ? $"Frozen pending payoff for invoice {invoice.InvoiceNumber}"
                        : $"Earned from invoice {invoice.InvoiceNumber} realized profit",
                    CreatedBy = actorName,
                    CreatedAt = now.AddMilliseconds(1)
                });
            }
        }

        return new CheckoutLoyaltyResult(
            PointsEarned: earnedPoints,
            PointsRedeemed: redeemedPoints,
            LoyaltyDiscountAmount: loyaltyDiscount,
            RealizedProfit: realizedProfit,
            CustomerBalanceAfter: customer.LoyaltyPointsBalance
        );
    }

    public async Task<decimal> ReversePointsForReturnInTransactionAsync(
        SalesInvoice invoice,
        SalesInvoiceItem returnedItem,
        RmaReturnRequest rmaRecord,
        decimal returnedUnitCost,
        string actorName,
        CancellationToken ct = default)
    {
        if (!invoice.CustomerId.HasValue || invoice.CustomerId.Value == Guid.Empty || invoice.LoyaltyPointsEarned <= 0m)
        {
            return 0m;
        }

        // Idempotency check: never reverse the same RMA twice
        bool alreadyReversed = await _context.LoyaltyTransactions
            .AnyAsync(lt => lt.ReturnId == rmaRecord.Id && lt.Type == LoyaltyTransactionTypes.ReversedOnReturn, ct);
        if (alreadyReversed)
        {
            return 0m;
        }

        var customer = await _context.Customers
            .FirstOrDefaultAsync(c => c.Id == invoice.CustomerId.Value, ct);
        if (customer == null || customer.IsDefaultCashCustomer || string.Equals(customer.Code, "WALK-IN-CASH", StringComparison.OrdinalIgnoreCase))
        {
            return 0m;
        }

        var previouslyReversed = await _context.LoyaltyTransactions
            .Where(lt => lt.InvoiceId == invoice.Id && lt.Type == LoyaltyTransactionTypes.ReversedOnReturn)
            .SumAsync(lt => lt.PointsChange < 0 ? -lt.PointsChange : lt.PointsChange, ct);

        decimal remainingEarnedOnInvoice = Math.Max(0m, invoice.LoyaltyPointsEarned - previouslyReversed);
        if (remainingEarnedOnInvoice <= 0m)
        {
            return 0m;
        }

        var settings = await GetEffectiveSettingsEntityAsync(ct);

        decimal returnedLineProfit = Math.Round(Math.Max(0m, (returnedItem.UnitPrice - returnedUnitCost) * rmaRecord.ReturnQuantity), 4);
        decimal totalInvoiceLineProfit = invoice.Items.Sum(it =>
        {
            var cost = it.UnitCostPrice > 0m ? it.UnitCostPrice : (it.Id == returnedItem.Id ? returnedUnitCost : it.Product?.CostPrice ?? 0m);
            return Math.Max(0m, (it.UnitPrice - cost) * it.Quantity);
        });

        decimal proportionalProfitBasis = returnedLineProfit;
        if (totalInvoiceLineProfit > 0m && invoice.RealizedProfit > 0m && invoice.RealizedProfit < totalInvoiceLineProfit)
        {
            // Adjust proportionally if invoice-level discount / loyalty redemption reduced realized profit below gross line profit
            proportionalProfitBasis = Math.Round(returnedLineProfit * (invoice.RealizedProfit / totalInvoiceLineProfit), 4);
        }

        // Check if entire invoice is now returned so we eliminate rounding residue
        int totalSoldQty = invoice.Items.Sum(it => it.Quantity);
        int cumulativeReturnedQty = await _context.RmaReturnRequests
            .Where(r => (r.InvoiceId == invoice.Id || r.InvoiceNumber == invoice.InvoiceNumber)
                        && r.Decision != "REJECTED"
                        && (r.Decision == "APPROVED_RESTOCKED" || r.Id == rmaRecord.Id))
            .SumAsync(r => r.ReturnQuantity, ct);

        decimal pointsToReverse;
        if (totalSoldQty > 0 && cumulativeReturnedQty >= totalSoldQty)
        {
            pointsToReverse = remainingEarnedOnInvoice;
        }
        else if (totalInvoiceLineProfit > 0m)
        {
            pointsToReverse = Math.Floor((returnedLineProfit / totalInvoiceLineProfit) * invoice.LoyaltyPointsEarned);
            if (pointsToReverse <= 0m && settings.ProfitUnitAmount > 0m && settings.PointsEarnedPerUnit > 0m)
            {
                pointsToReverse = Math.Floor((proportionalProfitBasis / settings.ProfitUnitAmount) * settings.PointsEarnedPerUnit);
            }
            pointsToReverse = Math.Min(pointsToReverse, remainingEarnedOnInvoice);
        }
        else
        {
            pointsToReverse = 0m;
        }

        if (pointsToReverse <= 0m)
        {
            return 0m;
        }

        var now = DateTime.UtcNow;
        customer.LoyaltyPointsBalance = Math.Round(customer.LoyaltyPointsBalance - pointsToReverse, 4);
        customer.UpdatedAt = now;

        _context.LoyaltyTransactions.Add(new LoyaltyTransaction
        {
            Id = Guid.NewGuid(),
            TenantId = customer.TenantId ?? invoice.TenantId ?? _tenantProvider.CurrentTenantId,
            CustomerId = customer.Id,
            InvoiceId = invoice.Id,
            ReturnId = rmaRecord.Id,
            Type = LoyaltyTransactionTypes.ReversedOnReturn,
            PointsChange = -pointsToReverse,
            ProfitBasis = proportionalProfitBasis,
            BalanceAfter = customer.LoyaltyPointsBalance,
            Notes = $"Reversed on return {rmaRecord.RmaNumber} for invoice {invoice.InvoiceNumber}",
            CreatedBy = actorName,
            CreatedAt = now
        });

        return pointsToReverse;
    }

    private async Task<LoyaltySettings> GetEffectiveSettingsEntityAsync(CancellationToken ct)
    {
        var tenantId = _tenantProvider.CurrentTenantId;
        var entity = await _context.LoyaltySettings
            .AsNoTracking()
            .FirstOrDefaultAsync(ls => ls.TenantId == tenantId, ct);

        if (entity == null && tenantId.HasValue)
        {
            entity = await _context.LoyaltySettings
                .AsNoTracking()
                .FirstOrDefaultAsync(ls => ls.TenantId == null, ct);
        }

        return entity ?? new LoyaltySettings
        {
            TenantId = tenantId,
            IsLoyaltyEnabled = true,
            ProfitUnitAmount = 1000.0000m,
            PointsEarnedPerUnit = 10.0000m,
            PointsRedemptionUnit = 100.0000m,
            CurrencyValuePerUnit = 1000.0000m,
            MinRedeemablePoints = 500.0000m
        };
    }

    private static LoyaltySettingsDto MapSettingsToDto(LoyaltySettings entity) => new()
    {
        IsLoyaltyEnabled = entity.IsLoyaltyEnabled,
        IsRewardsCatalogEnabled = entity.IsRewardsCatalogEnabled,
        ProfitUnitAmount = entity.ProfitUnitAmount,
        PointsEarnedPerUnit = entity.PointsEarnedPerUnit,
        PointsRedemptionUnit = entity.PointsRedemptionUnit,
        CurrencyValuePerUnit = entity.CurrencyValuePerUnit,
        MinRedeemablePoints = entity.MinRedeemablePoints,
        PublicSlug = entity.PublicSlug,
        AppDisplayName = entity.AppDisplayName,
        LogoUrl = entity.LogoUrl,
        BrandColorHex = string.IsNullOrWhiteSpace(entity.BrandColorHex) ? "#2563EB" : entity.BrandColorHex,
        WelcomeBonusPoints = entity.WelcomeBonusPoints,
        RequirePinOnPosRedemption = entity.RequirePinOnPosRedemption,
        InstallmentPointsPolicy = NormalizeInstallmentPolicy(entity.InstallmentPointsPolicy),
        UpdatedAt = entity.UpdatedAt
    };

    private static string NormalizeInstallmentPolicy(string? raw) => raw?.Trim() switch
    {
        "NoPoints" => "NoPoints",
        "Immediate" => "Immediate",
        _ => "FreezeUntilPaid"
    };

    public async Task<decimal> UnlockFrozenPointsForInvoiceAsync(
        Guid invoiceId,
        Guid? installmentPlanId,
        string actorName,
        CancellationToken ct = default)
    {
        var frozenTxs = await _context.LoyaltyTransactions
            .Where(lt => lt.InvoiceId == invoiceId && lt.Status == "FrozenPendingPayment" && lt.PointsChange > 0m)
            .ToListAsync(ct);

        if (frozenTxs.Count == 0) return 0m;

        var customerId = frozenTxs[0].CustomerId;
        var customer = await _context.Customers.FirstOrDefaultAsync(c => c.Id == customerId && c.IsActive, ct);
        if (customer == null) return 0m;

        var totalUnlocked = frozenTxs.Sum(t => t.PointsChange);
        customer.PendingLoyaltyPointsBalance = Math.Max(0m, Math.Round(customer.PendingLoyaltyPointsBalance - totalUnlocked, 4));
        customer.LoyaltyPointsBalance = Math.Round(customer.LoyaltyPointsBalance + totalUnlocked, 4);
        customer.UpdatedAt = DateTime.UtcNow;

        foreach (var tx in frozenTxs)
        {
            tx.Status = "Active";
            tx.RelatedInstallmentPlanId = installmentPlanId ?? tx.RelatedInstallmentPlanId;
            tx.BalanceAfter = customer.LoyaltyPointsBalance;
        }

        // Send in-app + Web Push notification to the customer
        var tenantId = customer.TenantId ?? _tenantProvider.CurrentTenantId;
        var settings = await _context.LoyaltySettings.AsNoTracking()
            .FirstOrDefaultAsync(ls => ls.TenantId == tenantId, ct);
        var tenant = tenantId.HasValue
            ? await _context.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId.Value, ct)
            : null;
        var effectiveSlug = (!string.IsNullOrWhiteSpace(settings?.PublicSlug)
            ? settings!.PublicSlug!
            : tenant?.Slug ?? "store-loyalty").Trim().ToLowerInvariant();

        var notifTitle = tenant?.Name ?? "Loyalty";
        var notifBody = $"اكتمل سداد أقساطك! تم تفعيل {totalUnlocked:0.##} نقطة في رصيدك";
        _context.LoyaltyNotifications.Add(new LoyaltyNotification
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            CustomerId = customer.Id,
            PublicSlug = effectiveSlug,
            Title = notifTitle,
            Body = notifBody,
            IsRead = false,
            CreatedAt = DateTimeOffset.UtcNow
        });

        if (_webPushService != null && _webPushService.IsConfigured)
        {
            var subs = await _context.LoyaltyPushSubscriptions
                .IgnoreQueryFilters()
                .Where(s => s.TenantId == tenantId && s.CustomerId == customer.Id && s.IsActive)
                .ToListAsync(ct);
            var url = $"/l/{Uri.EscapeDataString(effectiveSlug)}";
            foreach (var sub in subs)
            {
                await _webPushService.SendAsync(sub, notifTitle, notifBody, url, ct);
            }
        }

        return totalUnlocked;
    }

    public async Task ResetCustomerLoyaltyPinAsync(
        Guid customerId,
        string? temporaryPin,
        string actorName,
        CancellationToken ct = default)
    {
        var customer = await _context.Customers
            .FirstOrDefaultAsync(c => c.Id == customerId && c.IsActive, ct)
            ?? throw new ApplicationException("ERR_CUSTOMER_NOT_FOUND");

        if (customer.IsDefaultCashCustomer)
        {
            throw new ApplicationException("ERR_LOYALTY_WALKIN_NOT_ALLOWED");
        }

        var normalizedTempPin = NormalizeWesternDigits(temporaryPin);
        if (!string.IsNullOrWhiteSpace(temporaryPin) && (normalizedTempPin.Length != 4 || !normalizedTempPin.All(char.IsDigit)))
        {
            throw new ApplicationException("ERR_INVALID_PIN_FORMAT");
        }

        customer.LoyaltyPinHash = string.IsNullOrEmpty(normalizedTempPin)
            ? null
            : PasswordHasher.Hash(normalizedTempPin);
        customer.LoyaltyFailedPinAttempts = 0;
        customer.LoyaltyPinLockedUntil = null;
        customer.UpdatedAt = DateTime.UtcNow;

        _context.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            TenantId = customer.TenantId ?? _tenantProvider.CurrentTenantId,
            UserId = actorName,
            Username = actorName,
            Action = "LOYALTY_PIN_RESET",
            EntityName = "customers",
            EntityId = customer.Id.ToString(),
            NewValues = System.Text.Json.JsonSerializer.Serialize(new
            {
                mode = string.IsNullOrEmpty(normalizedTempPin) ? "CLEARED" : "TEMPORARY_PIN_SET",
                customerName = customer.Name
            }),
            Timestamp = DateTime.UtcNow
        });

        await _context.SaveChangesAsync(ct);
    }

    public async Task<LoyaltyNotificationDto> SendLoyaltyNotificationAsync(
        SendLoyaltyNotificationRequestDto request,
        string actorName,
        CancellationToken ct = default)
    {
        var title = request.Title?.Trim() ?? string.Empty;
        var body = request.Body?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(body))
        {
            throw new ApplicationException("ERR_INVALID_NOTIFICATION_PAYLOAD");
        }

        var tenantId = _tenantProvider.CurrentTenantId;
        var settings = await _context.LoyaltySettings.AsNoTracking()
            .FirstOrDefaultAsync(ls => ls.TenantId == tenantId, ct);
        if (settings != null && !settings.IsLoyaltyEnabled)
        {
            throw new ApplicationException("ERR_LOYALTY_SYSTEM_DISABLED");
        }
        var tenant = tenantId.HasValue
            ? await _context.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId.Value, ct)
            : null;

        var effectiveSlug = (!string.IsNullOrWhiteSpace(settings?.PublicSlug)
            ? settings!.PublicSlug!
            : tenant?.Slug ?? "store-loyalty").Trim().ToLowerInvariant();

        string? targetCustomerName = null;
        if (request.CustomerId.HasValue && request.CustomerId.Value != Guid.Empty)
        {
            var targetCustomer = await _context.Customers.AsNoTracking()
                .Where(c => c.Id == request.CustomerId.Value && c.IsActive && !c.IsDefaultCashCustomer)
                .Select(c => new { c.Id, c.Name })
                .FirstOrDefaultAsync(ct);
            if (targetCustomer == null)
            {
                throw new ApplicationException("ERR_CUSTOMER_NOT_FOUND");
            }
            targetCustomerName = targetCustomer.Name;
        }

        var now = DateTimeOffset.UtcNow;
        var note = new LoyaltyNotification
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            CustomerId = request.CustomerId.HasValue && request.CustomerId.Value != Guid.Empty ? request.CustomerId.Value : null,
            PublicSlug = effectiveSlug,
            Title = title.Length > 200 ? title[..200] : title,
            Body = body.Length > 1000 ? body[..1000] : body,
            IsRead = false,
            CreatedAt = now
        };
        _context.LoyaltyNotifications.Add(note);

        _context.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            UserId = actorName,
            Username = actorName,
            Action = "LOYALTY_NOTIFICATION_SENT",
            EntityName = "loyalty_notifications",
            EntityId = note.Id.ToString(),
            NewValues = System.Text.Json.JsonSerializer.Serialize(new
            {
                title = note.Title,
                customerName = targetCustomerName,
                publicSlug = effectiveSlug
            }),
            Timestamp = DateTime.UtcNow
        });

        await _context.SaveChangesAsync(ct);

        int activeSubsCount = 0;
        int deliveredCount = 0;
        string? pushDiag = null;

        if (_webPushService == null || !_webPushService.IsConfigured)
        {
            pushDiag = "VAPID_NOT_CONFIGURED";
        }
        else
        {
            var subs = await _context.LoyaltyPushSubscriptions
                .IgnoreQueryFilters()
                .Where(s => s.TenantId == tenantId && s.IsActive && (!note.CustomerId.HasValue || s.CustomerId == note.CustomerId))
                .ToListAsync(ct);

            var validSubs = subs
                .Where(s => s.Endpoint.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
                            !string.IsNullOrWhiteSpace(s.P256dh) &&
                            !string.IsNullOrWhiteSpace(s.Auth))
                .ToList();

            foreach (var invalidSub in subs.Except(validSubs))
            {
                invalidSub.IsActive = false;
                invalidSub.UpdatedAt = DateTimeOffset.UtcNow;
            }

            activeSubsCount = validSubs.Count;
            if (validSubs.Count > 0)
            {
                var targetUrl = $"/l/{Uri.EscapeDataString(effectiveSlug)}";
                foreach (var sub in validSubs)
                {
                    var res = await _webPushService.SendAsync(sub, note.Title, note.Body, targetUrl, ct);
                    if (res.Success) deliveredCount++;
                    else if (pushDiag == null && !string.IsNullOrWhiteSpace(res.ErrorDetail)) pushDiag = res.ErrorDetail;
                }
            }
            if (subs.Count > 0)
            {
                await _context.SaveChangesAsync(ct);
            }
        }

        return new LoyaltyNotificationDto
        {
            Id = note.Id,
            Title = note.Title,
            Body = note.Body,
            IsRead = note.IsRead,
            CreatedAt = note.CreatedAt,
            ActivePushSubscriptions = activeSubsCount,
            PushDeliveredCount = deliveredCount,
            PushDiagnostic = pushDiag
        };
    }

    public async Task<List<LoyaltyRecipientDto>> GetLoyaltyRecipientsAsync(CancellationToken ct = default)
    {
        var tenantId = _tenantProvider.CurrentTenantId;
        var customers = await _context.Customers
            .AsNoTracking()
            .Where(c => c.IsActive && !c.IsDefaultCashCustomer && (!tenantId.HasValue || c.TenantId == tenantId.Value))
            .OrderBy(c => c.Name)
            .Select(c => new
            {
                c.Id,
                c.Name,
                c.Phone,
                c.LoyaltyPointsBalance
            })
            .ToListAsync(ct);

        var pushCustomerIds = await _context.LoyaltyPushSubscriptions
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(s =>
                s.TenantId == tenantId &&
                s.IsActive &&
                s.CustomerId.HasValue &&
                s.Endpoint.StartsWith("https://") &&
                s.P256dh != null &&
                s.Auth != null)
            .Select(s => s.CustomerId!.Value)
            .Distinct()
            .ToListAsync(ct);

        var pushSet = pushCustomerIds.ToHashSet();

        return customers.Select(c => new LoyaltyRecipientDto
        {
            Id = c.Id,
            FullName = c.Name,
            PhoneNumber = c.Phone,
            PointsBalance = c.LoyaltyPointsBalance,
            HasActivePushSubscription = pushSet.Contains(c.Id)
        }).ToList();
    }

    public async Task<SendLoyaltyCampaignResultDto> SendLoyaltyCampaignAsync(
        SendLoyaltyCampaignRequestDto request,
        string actorName,
        CancellationToken ct = default)
    {
        var title = request.Title?.Trim() ?? string.Empty;
        var body = request.Body?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(body))
        {
            throw new ApplicationException("ERR_INVALID_NOTIFICATION_PAYLOAD");
        }

        var tenantId = _tenantProvider.CurrentTenantId;
        var settings = await _context.LoyaltySettings.AsNoTracking()
            .FirstOrDefaultAsync(ls => ls.TenantId == tenantId, ct);
        if (settings != null && !settings.IsLoyaltyEnabled)
        {
            throw new ApplicationException("ERR_LOYALTY_SYSTEM_DISABLED");
        }
        var isExplicit = string.Equals(request.SelectionMode, "ExplicitSelection", StringComparison.OrdinalIgnoreCase);

        if (isExplicit && request.CustomerIds != null && request.CustomerIds.Count > 0)
        {
            var requestedIds = request.CustomerIds.Distinct().ToList();
            var ownedCount = await _context.Customers
                .AsNoTracking()
                .CountAsync(c => requestedIds.Contains(c.Id) && c.IsActive && !c.IsDefaultCashCustomer && (!tenantId.HasValue || c.TenantId == tenantId.Value), ct);
            if (ownedCount != requestedIds.Count)
            {
                throw new UnauthorizedAccessException("ERR_CROSS_TENANT_REFERENCE");
            }
        }

        var allMembers = await _context.Customers
            .AsNoTracking()
            .Where(c => c.IsActive && !c.IsDefaultCashCustomer && (!tenantId.HasValue || c.TenantId == tenantId.Value))
            .Select(c => new { c.Id, c.Name })
            .ToListAsync(ct);

        List<Guid> targetCustomerIds;
        if (isExplicit)
        {
            var includeSet = (request.CustomerIds ?? new List<Guid>()).ToHashSet();
            targetCustomerIds = allMembers.Where(m => includeSet.Contains(m.Id)).Select(m => m.Id).ToList();
        }
        else
        {
            var excludeSet = (request.ExcludedCustomerIds ?? new List<Guid>()).ToHashSet();
            targetCustomerIds = allMembers.Where(m => !excludeSet.Contains(m.Id)).Select(m => m.Id).ToList();
        }

        if (targetCustomerIds.Count == 0)
        {
            throw new ApplicationException("ERR_NO_RECIPIENTS_SELECTED");
        }

        var tenant = tenantId.HasValue
            ? await _context.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId.Value, ct)
            : null;
        var effectiveSlug = (!string.IsNullOrWhiteSpace(settings?.PublicSlug)
            ? settings!.PublicSlug!
            : tenant?.Slug ?? "store-loyalty").Trim().ToLowerInvariant();

        var safeTitle = title.Length > 200 ? title[..200] : title;
        var safeBody = body.Length > 1000 ? body[..1000] : body;
        var now = DateTimeOffset.UtcNow;

        await using var tx = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            foreach (var custId in targetCustomerIds)
            {
                _context.LoyaltyNotifications.Add(new LoyaltyNotification
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    CustomerId = custId,
                    PublicSlug = effectiveSlug,
                    Title = safeTitle,
                    Body = safeBody,
                    IsRead = false,
                    CreatedAt = now
                });
            }

            _context.AuditLogs.Add(new AuditLog
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                UserId = actorName,
                Username = actorName,
                Action = "LOYALTY_NOTIFICATION_SENT",
                EntityName = "loyalty_notifications",
                EntityId = effectiveSlug,
                NewValues = System.Text.Json.JsonSerializer.Serialize(new
                {
                    title = safeTitle,
                    selectionMode = isExplicit ? "ExplicitSelection" : "AllWithExclusions",
                    sentCount = targetCustomerIds.Count,
                    publicSlug = effectiveSlug
                }),
                Timestamp = DateTime.UtcNow
            });

            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }

        int activeSubsCount = 0;
        int deliveredCount = 0;
        string? pushDiag = null;

        if (_webPushService == null || !_webPushService.IsConfigured)
        {
            pushDiag = "VAPID_NOT_CONFIGURED";
        }
        else
        {
            var targetSet = targetCustomerIds.ToHashSet();
            var includeUnlinked = !isExplicit && (request.ExcludedCustomerIds == null || request.ExcludedCustomerIds.Count == 0);
            var subs = await _context.LoyaltyPushSubscriptions
                .IgnoreQueryFilters()
                .Where(s =>
                    s.TenantId == tenantId &&
                    s.IsActive &&
                    ((s.CustomerId.HasValue && targetSet.Contains(s.CustomerId.Value)) || (includeUnlinked && !s.CustomerId.HasValue)))
                .ToListAsync(ct);

            var validSubs = subs
                .Where(s => s.Endpoint.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
                            !string.IsNullOrWhiteSpace(s.P256dh) &&
                            !string.IsNullOrWhiteSpace(s.Auth))
                .ToList();

            foreach (var invalidSub in subs.Except(validSubs))
            {
                invalidSub.IsActive = false;
                invalidSub.UpdatedAt = DateTimeOffset.UtcNow;
            }

            activeSubsCount = validSubs.Count;
            if (validSubs.Count > 0)
            {
                var targetUrl = $"/l/{Uri.EscapeDataString(effectiveSlug)}";
                foreach (var sub in validSubs)
                {
                    var res = await _webPushService.SendAsync(sub, safeTitle, safeBody, targetUrl, ct);
                    if (res.Success) deliveredCount++;
                    else if (pushDiag == null && !string.IsNullOrWhiteSpace(res.ErrorDetail)) pushDiag = res.ErrorDetail;
                }
            }
            if (subs.Count > 0)
            {
                await _context.SaveChangesAsync(ct);
            }
        }

        return new SendLoyaltyCampaignResultDto
        {
            SentCount = targetCustomerIds.Count,
            ActivePushSubscriptions = activeSubsCount,
            PushDeliveredCount = deliveredCount,
            PushDiagnostic = pushDiag
        };
    }

    private static string NormalizeWesternDigits(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;
        Span<char> buf = stackalloc char[input.Length];
        int len = 0;
        foreach (var ch in input.Trim())
        {
            if (ch >= '0' && ch <= '9') { buf[len++] = ch; }
            else if (ch >= '\u0660' && ch <= '\u0669') { buf[len++] = (char)('0' + (ch - '\u0660')); }
            else if (ch >= '\u06F0' && ch <= '\u06F9') { buf[len++] = (char)('0' + (ch - '\u06F0')); }
        }
        return new string(buf[..len]);
    }

    private static string? NormalizeHexColor(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "#2563EB";
        var trimmed = raw.Trim();
        if (!trimmed.StartsWith('#')) trimmed = "#" + trimmed;
        if (trimmed.Length != 7) return null;
        for (int i = 1; i < trimmed.Length; i++)
        {
            var c = trimmed[i];
            var isHex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
            if (!isHex) return null;
        }
        return trimmed.ToUpperInvariant();
    }

    private static string NormalizeAppDisplayName(string? raw, string fallbackStoreName)
    {
        var source = string.IsNullOrWhiteSpace(raw) ? fallbackStoreName : raw.Trim();
        if (string.IsNullOrWhiteSpace(source)) source = "Loyalty";
        return source.Length <= 14 ? source : source[..14].TrimEnd();
    }

    private static string? BuildSlugCandidate(string? requestedSlug, string? fallback)
    {
        var raw = !string.IsNullOrWhiteSpace(requestedSlug) ? requestedSlug : fallback;
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var chars = raw.Trim().ToLowerInvariant()
            .Select(ch => (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') ? ch : '-')
            .ToArray();
        var collapsed = System.Text.RegularExpressions.Regex.Replace(new string(chars), "-+", "-").Trim('-');
        if (collapsed.Length > 64) collapsed = collapsed[..64].Trim('-');
        return string.IsNullOrWhiteSpace(collapsed) ? null : collapsed;
    }

    private async Task<string> ResolveUniqueSlugAsync(
        string? requestedSlug,
        string? tenantSlug,
        string? tenantName,
        Guid? tenantId,
        CancellationToken ct)
    {
        var baseSlug = BuildSlugCandidate(requestedSlug, tenantSlug)
            ?? BuildSlugCandidate(tenantName, null)
            ?? $"store-{tenantId?.ToString("N")[..6] ?? "main"}";

        var candidate = baseSlug;
        var suffix = 2;
        while (await _context.LoyaltySettings.AsNoTracking()
            .AnyAsync(ls => ls.PublicSlug == candidate && ls.TenantId != tenantId, ct))
        {
            candidate = $"{baseSlug}-{suffix}";
            suffix++;
        }
        return candidate;
    }
}
