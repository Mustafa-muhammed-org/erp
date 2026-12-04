using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;

namespace ERP.Warehouse.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/customers")]
[Route("api/v1/customers")]
public class CustomersController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly ILoyaltyService _loyaltyService;
    private readonly IAuditLogService _auditLogService;
    private readonly ITenantSequenceGenerator _sequenceGenerator;

    public CustomersController(
        AppDbContext context,
        ILoyaltyService loyaltyService,
        IAuditLogService auditLogService,
        ITenantSequenceGenerator sequenceGenerator)
    {
        _context = context;
        _loyaltyService = loyaltyService;
        _auditLogService = auditLogService;
        _sequenceGenerator = sequenceGenerator;
    }

    [HttpGet]
    public async Task<ActionResult<IEnumerable<object>>> GetCustomers([FromQuery] string? search)
    {
        var query = _context.Customers
            .AsNoTracking()
            .Where(c => c.IsActive)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            query = query.Where(c =>
                c.Name.ToLower().Contains(s) ||
                c.Code.ToLower().Contains(s) ||
                (c.Phone != null && c.Phone.ToLower().Contains(s)));
        }

        var items = await query
            .OrderByDescending(c => c.IsDefaultCashCustomer)
            .ThenByDescending(c => c.CreatedAt)
            .Take(200)
            .Select(c => new
            {
                c.Id,
                c.Code,
                c.Name,
                c.Phone,
                c.Email,
                c.CreditLimit,
                c.CurrentBalance,
                c.LoyaltyPointsBalance,
                c.LoyaltyMemberCode,
                c.LoyaltyCardToken,
                c.NormalizedPhone,
                c.IsDefaultCashCustomer,
                c.CreatedAt
            })
            .ToListAsync();

        return Ok(items);
    }

    [HttpGet("{id:guid}/ledger")]
    [HasPermission(Permissions.Sales.CustomersManage)]
    public async Task<IActionResult> GetCustomerLedger([FromRoute] Guid id, CancellationToken ct)
    {
        var tenantId = _context.CurrentTenantId;
        var customer = await _context.Customers
            .AsNoTracking()
            .FirstOrDefaultAsync(c =>
                c.Id == id &&
                c.IsActive &&
                (!tenantId.HasValue || c.TenantId == tenantId.Value), ct);

        if (customer == null)
        {
            return NotFound(new { errorCode = "ERR_CUSTOMER_NOT_FOUND" });
        }

        var ledgerEntries = await _context.CustomerLedgers
            .AsNoTracking()
            .Where(l => l.CustomerId == id && (!tenantId.HasValue || l.TenantId == tenantId.Value))
            .OrderByDescending(l => l.CreatedAt)
            .Take(200)
            .Select(l => new
            {
                l.Id,
                l.CustomerId,
                l.TransactionType,
                l.ReferenceId,
                l.ReferenceNumber,
                l.Debit,
                l.Credit,
                l.RunningBalance,
                l.Notes,
                l.CreatedAt
            })
            .ToListAsync(ct);

        var creditInvoices = await _context.SalesInvoices
            .AsNoTracking()
            .Where(si =>
                si.CustomerId == id &&
                (!tenantId.HasValue || si.TenantId == tenantId.Value) &&
                (si.PaymentMethod == "CREDIT" || si.PaymentStatus != "PAID"))
            .OrderByDescending(si => si.CreatedAt)
            .Take(100)
            .Select(si => new
            {
                si.Id,
                si.InvoiceNumber,
                si.TotalAmount,
                si.PaymentMethod,
                si.PaymentStatus,
                si.CreatedAt
            })
            .ToListAsync(ct);

        return Ok(new
        {
            success = true,
            customer = new
            {
                customer.Id,
                customer.Code,
                customer.Name,
                customer.Phone,
                customer.CreditLimit,
                customer.CurrentBalance
            },
            ledgerEntries,
            creditInvoices
        });
    }

    [HttpGet("by-member-code/{code}")]
    public async Task<ActionResult<ApiResponse<PosCustomerLookupDto>>> GetByMemberCode(
        [FromRoute] string code,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return NotFound(ApiResponse<PosCustomerLookupDto>.Fail("ERR_CUSTOMER_NOT_FOUND", "LOYALTY"));
        }

        var normCode = code.Trim().ToUpperInvariant();
        var customer = await _context.Customers
            .AsNoTracking()
            .FirstOrDefaultAsync(c =>
                c.IsActive &&
                !c.IsDefaultCashCustomer &&
                c.LoyaltyMemberCode != null &&
                c.LoyaltyMemberCode.ToUpper() == normCode, ct);

        if (customer == null)
        {
            return NotFound(ApiResponse<PosCustomerLookupDto>.Fail("ERR_CUSTOMER_NOT_FOUND", "LOYALTY"));
        }

        return Ok(ApiResponse<PosCustomerLookupDto>.Ok(new PosCustomerLookupDto
        {
            Id = customer.Id,
            Code = customer.Code,
            Name = customer.Name,
            Phone = customer.Phone,
            LoyaltyMemberCode = customer.LoyaltyMemberCode,
            LoyaltyCardToken = customer.LoyaltyCardToken,
            LoyaltyPointsBalance = customer.LoyaltyPointsBalance,
            CreditLimit = customer.CreditLimit,
            CurrentBalance = customer.CurrentBalance,
            IsDefaultCashCustomer = customer.IsDefaultCashCustomer
        }));
    }

    [HttpGet("{customerId:guid}/loyalty")]
    public async Task<ActionResult<CustomerLoyaltySummaryDto>> GetCustomerLoyalty(
        [FromRoute] Guid customerId,
        CancellationToken ct)
    {
        var summary = await _loyaltyService.GetCustomerLoyaltySummaryAsync(customerId, ct);
        if (summary == null)
        {
            return NotFound(new { errorCode = "ERR_CUSTOMER_NOT_FOUND" });
        }
        return Ok(summary);
    }

    internal static string NormalizeCustomerName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return string.Empty;
        var parts = name.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', parts).ToLowerInvariant();
    }

    internal static async Task<(string? ErrorCode, Customer? Duplicate)> FindDuplicateCustomerAsync(
        AppDbContext context,
        Guid tenantId,
        string trimmedName,
        string? normalizedPhone,
        Guid? excludeCustomerId,
        CancellationToken ct)
    {
        var candidates = await context.Customers
            .AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.IsActive && !c.IsDefaultCashCustomer)
            .Where(c => !excludeCustomerId.HasValue || c.Id != excludeCustomerId.Value)
            .ToListAsync(ct);

        if (!string.IsNullOrWhiteSpace(normalizedPhone))
        {
            var phoneMatch = candidates.FirstOrDefault(c =>
            {
                var existingNorm = !string.IsNullOrWhiteSpace(c.NormalizedPhone)
                    ? c.NormalizedPhone
                    : LoyaltyTokenHelper.NormalizePhone(c.Phone);
                return string.Equals(existingNorm, normalizedPhone, StringComparison.Ordinal);
            });
            if (phoneMatch != null)
            {
                return ("ERR_CUSTOMER_PHONE_EXISTS", phoneMatch);
            }
            return (null, null);
        }

        var normInputName = NormalizeCustomerName(trimmedName);
        if (!string.IsNullOrEmpty(normInputName))
        {
            var phonelessNameMatch = candidates.FirstOrDefault(c =>
            {
                var existingNormPhone = !string.IsNullOrWhiteSpace(c.NormalizedPhone)
                    ? c.NormalizedPhone
                    : LoyaltyTokenHelper.NormalizePhone(c.Phone);
                return string.IsNullOrWhiteSpace(existingNormPhone)
                    && string.IsNullOrWhiteSpace(c.Phone)
                    && string.Equals(NormalizeCustomerName(c.Name), normInputName, StringComparison.Ordinal);
            });
            if (phonelessNameMatch != null)
            {
                return ("ERR_CUSTOMER_NAME_EXISTS", phonelessNameMatch);
            }
        }

        return (null, null);
    }

    private static object ToExistingCustomerPayload(Customer duplicate) => new
    {
        duplicate.Id,
        duplicate.Code,
        duplicate.Name,
        duplicate.Phone,
        duplicate.CreditLimit,
        duplicate.CurrentBalance,
        duplicate.LoyaltyPointsBalance,
        duplicate.LoyaltyMemberCode,
        duplicate.LoyaltyCardToken,
        duplicate.NormalizedPhone,
        duplicate.IsDefaultCashCustomer,
        duplicate.CreatedAt
    };

    [HttpPost]
    [HasPermission(Permissions.Sales.CustomersManage)]
    public async Task<ActionResult<object>> CreateCustomer([FromBody] QuickCreateCustomerDto dto, CancellationToken ct)
    {
        var trimmedName = dto.Name?.Trim();
        if (string.IsNullOrWhiteSpace(trimmedName))
        {
            return BadRequest(new { success = false, errorCode = "ERR_CUSTOMER_NAME_REQUIRED", domain = "COMMON" });
        }

        var rawTenant = User.FindFirst("tenant_id")?.Value ?? User.FindFirst("TenantId")?.Value;
        Guid? tenantId = Guid.TryParse(rawTenant, out var parsedTenant) && parsedTenant != Guid.Empty
            ? parsedTenant
            : _context.CurrentTenantId;

        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return Unauthorized(new { success = false, errorCode = "ERR_TENANT_REQUIRED", domain = "COMMON" });
        }

        var now = DateTime.UtcNow;
        var trimmedPhone = string.IsNullOrWhiteSpace(dto.Phone) ? null : dto.Phone.Trim();
        var normalizedPhone = LoyaltyTokenHelper.NormalizePhone(trimmedPhone);

        var (dupError, dupCustomer) = await FindDuplicateCustomerAsync(
            _context,
            tenantId.Value,
            trimmedName,
            normalizedPhone,
            excludeCustomerId: null,
            ct);

        if (dupError != null && dupCustomer != null)
        {
            return Conflict(new
            {
                success = false,
                errorCode = dupError,
                domain = "CUSTOMER",
                existingCustomer = ToExistingCustomerPayload(dupCustomer)
            });
        }

        await using var tx = await _context.Database.BeginTransactionAsync(ct);

        var customerCode = !string.IsNullOrWhiteSpace(dto.Code) && !dto.Code.Trim().StartsWith("CUST-", StringComparison.OrdinalIgnoreCase)
            ? dto.Code.Trim().ToUpperInvariant()
            : await _sequenceGenerator.NextCodeAsync(tenantId.Value, SequenceEntityType.Customer, ct);

        var memberCode = !string.IsNullOrWhiteSpace(dto.LoyaltyMemberCode) && !dto.LoyaltyMemberCode.Trim().StartsWith("LOY-", StringComparison.OrdinalIgnoreCase)
            ? dto.LoyaltyMemberCode.Trim().ToUpperInvariant()
            : await _sequenceGenerator.NextCodeAsync(tenantId.Value, SequenceEntityType.LoyaltyCard, ct);

        var cardToken = !string.IsNullOrWhiteSpace(dto.LoyaltyCardToken)
            ? dto.LoyaltyCardToken.Trim()
            : LoyaltyTokenHelper.GenerateUrlSafeCardToken();

        var customer = new Customer
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId.Value,
            Code = customerCode,
            Name = trimmedName,
            Phone = trimmedPhone,
            NormalizedPhone = normalizedPhone,
            Email = dto.Email?.Trim(),
            CreditLimit = dto.CreditLimit ?? 0m,
            LoyaltyPointsBalance = dto.LoyaltyPointsBalance ?? 0.0000m,
            LoyaltyMemberCode = memberCode,
            LoyaltyCardToken = cardToken,
            IsDefaultCashCustomer = false,
            IsActive = true,
            CreatedBy = User.Identity?.Name ?? "System",
            CreatedAt = now,
            UpdatedAt = now
        };

        _context.Customers.Add(customer);
        _context.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId.Value,
            UserId = User.Identity?.Name ?? "System",
            Username = User.Identity?.Name ?? "System",
            Action = "CUSTOMER_CREATE",
            EntityName = "customers",
            EntityId = customer.Code,
            NewValues = System.Text.Json.JsonSerializer.Serialize(new
            {
                code = customer.Code,
                name = customer.Name,
                phone = customer.Phone,
                creditLimit = customer.CreditLimit,
                loyaltyMemberCode = customer.LoyaltyMemberCode
            }),
            Timestamp = now
        });
        await _context.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return Ok(new
        {
            customer.Id,
            customer.Code,
            customer.Name,
            customer.Phone,
            customer.CreditLimit,
            customer.CurrentBalance,
            customer.LoyaltyPointsBalance,
            customer.LoyaltyMemberCode,
            customer.LoyaltyCardToken,
            customer.NormalizedPhone,
            customer.IsDefaultCashCustomer,
            customer.CreatedAt
        });
    }

    [HttpPut("{id:guid}")]
    [HasPermission(Permissions.Sales.CustomersManage)]
    public async Task<ActionResult<object>> UpdateCustomer(
        [FromRoute] Guid id,
        [FromBody] QuickCreateCustomerDto dto,
        CancellationToken ct)
    {
        var trimmedName = dto.Name?.Trim();
        if (string.IsNullOrWhiteSpace(trimmedName))
        {
            return BadRequest(new { success = false, errorCode = "ERR_CUSTOMER_NAME_REQUIRED", domain = "COMMON" });
        }

        var rawTenant = User.FindFirst("tenant_id")?.Value ?? User.FindFirst("TenantId")?.Value;
        Guid? tenantId = Guid.TryParse(rawTenant, out var parsedTenant) && parsedTenant != Guid.Empty
            ? parsedTenant
            : _context.CurrentTenantId;

        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return Unauthorized(new { success = false, errorCode = "ERR_TENANT_REQUIRED", domain = "COMMON" });
        }

        var customer = await _context.Customers
            .FirstOrDefaultAsync(c => c.Id == id && c.TenantId == tenantId.Value && c.IsActive, ct);

        if (customer == null)
        {
            return NotFound(new { success = false, errorCode = "ERR_CUSTOMER_NOT_FOUND", domain = "CUSTOMER" });
        }

        var trimmedPhone = string.IsNullOrWhiteSpace(dto.Phone) ? null : dto.Phone.Trim();
        var normalizedPhone = LoyaltyTokenHelper.NormalizePhone(trimmedPhone);

        var (dupError, dupCustomer) = await FindDuplicateCustomerAsync(
            _context,
            tenantId.Value,
            trimmedName,
            normalizedPhone,
            excludeCustomerId: id,
            ct);

        if (dupError != null && dupCustomer != null)
        {
            return Conflict(new
            {
                success = false,
                errorCode = dupError,
                domain = "CUSTOMER",
                existingCustomer = ToExistingCustomerPayload(dupCustomer)
            });
        }

        var now = DateTime.UtcNow;
        var oldSnapshot = new
        {
            customer.Name,
            customer.Phone,
            customer.Email,
            customer.CreditLimit
        };

        customer.Name = trimmedName;
        customer.Phone = trimmedPhone;
        customer.NormalizedPhone = normalizedPhone;
        if (dto.Email != null) customer.Email = string.IsNullOrWhiteSpace(dto.Email) ? null : dto.Email.Trim();
        if (dto.CreditLimit.HasValue) customer.CreditLimit = Math.Max(0m, dto.CreditLimit.Value);
        customer.UpdatedAt = now;

        _auditLogService.QueueLog(
            action: "CUSTOMER_UPDATE",
            entityName: "customers",
            entityId: customer.Code,
            oldValues: oldSnapshot,
            newValues: new
            {
                customer.Name,
                customer.Phone,
                customer.Email,
                customer.CreditLimit
            },
            tenantIdOverride: tenantId.Value);

        await _context.SaveChangesAsync(ct);

        return Ok(new
        {
            customer.Id,
            customer.Code,
            customer.Name,
            customer.Phone,
            customer.CreditLimit,
            customer.CurrentBalance,
            customer.LoyaltyPointsBalance,
            customer.LoyaltyMemberCode,
            customer.LoyaltyCardToken,
            customer.NormalizedPhone,
            customer.IsDefaultCashCustomer,
            customer.CreatedAt
        });
    }

    [HttpPost("sync-loyalty-cards")]
    [HasPermission(Permissions.Sales.CustomersManage)]
    public async Task<ActionResult<ApiResponse<List<PosCustomerLookupDto>>>> SyncLoyaltyCards(
        [FromBody] List<QuickCreateCustomerDto> items,
        CancellationToken ct)
    {
        if (items == null || items.Count == 0)
        {
            return Ok(ApiResponse<List<PosCustomerLookupDto>>.Ok(new List<PosCustomerLookupDto>()));
        }

        var rawTenant = User.FindFirst("tenant_id")?.Value ?? User.FindFirst("TenantId")?.Value;
        Guid? tenantId = Guid.TryParse(rawTenant, out var parsedTenant) && parsedTenant != Guid.Empty
            ? parsedTenant
            : _context.CurrentTenantId;

        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return Unauthorized(ApiResponse<List<PosCustomerLookupDto>>.Fail("ERR_TENANT_REQUIRED", "CUSTOMER"));
        }

        var existing = await _context.Customers
            .Where(c => c.TenantId == tenantId.Value && c.IsActive && !c.IsDefaultCashCustomer)
            .ToListAsync(ct);

        var now = DateTime.UtcNow;
        var results = new List<PosCustomerLookupDto>();

        await using var tx = await _context.Database.BeginTransactionAsync(ct);

        foreach (var item in items.Take(200))
        {
            var trimmedName = item.Name?.Trim();
            if (string.IsNullOrWhiteSpace(trimmedName)) continue;
            var trimmedPhone = string.IsNullOrWhiteSpace(item.Phone) ? null : item.Phone.Trim();
            var normPhone = LoyaltyTokenHelper.NormalizePhone(trimmedPhone);
            var normName = NormalizeCustomerName(trimmedName);

            var matched = existing.FirstOrDefault(c =>
                (item.Id.HasValue && c.Id == item.Id.Value) ||
                (!string.IsNullOrWhiteSpace(item.LoyaltyCardToken) && c.LoyaltyCardToken == item.LoyaltyCardToken.Trim()) ||
                (!string.IsNullOrWhiteSpace(item.LoyaltyMemberCode) && string.Equals(c.LoyaltyMemberCode, item.LoyaltyMemberCode.Trim(), StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(normPhone) && string.Equals(c.NormalizedPhone ?? LoyaltyTokenHelper.NormalizePhone(c.Phone), normPhone, StringComparison.Ordinal)) ||
                (string.IsNullOrWhiteSpace(normPhone) && string.IsNullOrWhiteSpace(c.Phone) && string.IsNullOrWhiteSpace(c.NormalizedPhone) && string.Equals(NormalizeCustomerName(c.Name), normName, StringComparison.Ordinal)) ||
                (!string.IsNullOrWhiteSpace(item.Code) && string.Equals(c.Code, item.Code.Trim(), StringComparison.OrdinalIgnoreCase)));

            if (matched != null)
            {
                if (string.IsNullOrWhiteSpace(matched.LoyaltyMemberCode))
                {
                    matched.LoyaltyMemberCode = !string.IsNullOrWhiteSpace(item.LoyaltyMemberCode)
                        ? item.LoyaltyMemberCode.Trim().ToUpperInvariant()
                        : await _sequenceGenerator.NextCodeAsync(tenantId.Value, SequenceEntityType.LoyaltyCard, ct);
                }
                if (string.IsNullOrWhiteSpace(matched.LoyaltyCardToken))
                {
                    matched.LoyaltyCardToken = !string.IsNullOrWhiteSpace(item.LoyaltyCardToken)
                        ? item.LoyaltyCardToken.Trim()
                        : LoyaltyTokenHelper.GenerateUrlSafeCardToken();
                }
                if (!string.IsNullOrWhiteSpace(normPhone) && string.IsNullOrWhiteSpace(matched.NormalizedPhone))
                {
                    matched.NormalizedPhone = normPhone;
                }
            }
            else
            {
                var customerCode = !string.IsNullOrWhiteSpace(item.Code) && !item.Code.Trim().StartsWith("CUST-", StringComparison.OrdinalIgnoreCase)
                    ? item.Code.Trim().ToUpperInvariant()
                    : await _sequenceGenerator.NextCodeAsync(tenantId.Value, SequenceEntityType.Customer, ct);
                var loyaltyCode = !string.IsNullOrWhiteSpace(item.LoyaltyMemberCode)
                    ? item.LoyaltyMemberCode.Trim().ToUpperInvariant()
                    : await _sequenceGenerator.NextCodeAsync(tenantId.Value, SequenceEntityType.LoyaltyCard, ct);

                matched = new Customer
                {
                    Id = item.Id.HasValue && item.Id.Value != Guid.Empty ? item.Id.Value : Guid.NewGuid(),
                    TenantId = tenantId.Value,
                    Code = customerCode,
                    Name = trimmedName,
                    Phone = trimmedPhone,
                    NormalizedPhone = normPhone,
                    Email = item.Email?.Trim(),
                    CreditLimit = item.CreditLimit ?? 0m,
                    LoyaltyPointsBalance = item.LoyaltyPointsBalance ?? 0.0000m,
                    LoyaltyMemberCode = loyaltyCode,
                    LoyaltyCardToken = !string.IsNullOrWhiteSpace(item.LoyaltyCardToken)
                        ? item.LoyaltyCardToken.Trim()
                        : LoyaltyTokenHelper.GenerateUrlSafeCardToken(),
                    IsDefaultCashCustomer = false,
                    IsActive = true,
                    CreatedBy = User.Identity?.Name ?? "Sync",
                    CreatedAt = now,
                    UpdatedAt = now
                };
                _context.Customers.Add(matched);
                existing.Add(matched);
                _auditLogService.QueueLog(
                    action: "CUSTOMER_CREATE",
                    entityName: "customers",
                    entityId: matched.Id.ToString(),
                    oldValues: null,
                    newValues: new
                    {
                        code = matched.Code,
                        name = matched.Name,
                        phone = matched.Phone,
                        creditLimit = matched.CreditLimit
                    },
                    tenantIdOverride: tenantId.Value);
            }

            results.Add(new PosCustomerLookupDto
            {
                Id = matched.Id,
                Code = matched.Code,
                Name = matched.Name,
                Phone = matched.Phone,
                LoyaltyMemberCode = matched.LoyaltyMemberCode,
                LoyaltyCardToken = matched.LoyaltyCardToken,
                LoyaltyPointsBalance = matched.LoyaltyPointsBalance,
                CreditLimit = matched.CreditLimit,
                CurrentBalance = matched.CurrentBalance,
                IsDefaultCashCustomer = matched.IsDefaultCashCustomer
            });
        }

        await _context.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Ok(ApiResponse<List<PosCustomerLookupDto>>.Ok(results));
    }
}

public class QuickCreateCustomerDto
{
    public Guid? Id { get; set; }
    public string? Code { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public decimal? CreditLimit { get; set; }
    public decimal? LoyaltyPointsBalance { get; set; }
    public string? LoyaltyMemberCode { get; set; }
    public string? LoyaltyCardToken { get; set; }
}
