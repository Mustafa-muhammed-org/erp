using System.Security.Claims;
using System.Text.Json;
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
[Route("api/treasury")]
[Route("api/v1/treasury")]
public class TreasuryController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly ITenantPlanService _planService;
    private readonly ILogger<TreasuryController> _logger;
    private readonly ITenantSequenceGenerator _sequenceGenerator;
    private readonly IBranchContextService _branchContext;
    private readonly IRealtimeEventPublisher? _realtimePublisher;

    private static readonly HashSet<string> ValidCurrencies = new(StringComparer.OrdinalIgnoreCase)
    {
        "IQD",
        "USD"
    };

    public TreasuryController(
        AppDbContext context,
        ITenantPlanService planService,
        ILogger<TreasuryController> logger,
        ITenantSequenceGenerator sequenceGenerator,
        IBranchContextService branchContext,
        IRealtimeEventPublisher? realtimePublisher = null)
    {
        _context = context;
        _planService = planService;
        _logger = logger;
        _sequenceGenerator = sequenceGenerator;
        _branchContext = branchContext;
        _realtimePublisher = realtimePublisher;
    }

    private string CurrentActorName =>
        User.FindFirst(ClaimTypes.Name)?.Value
        ?? User.FindFirst("username")?.Value
        ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value
        ?? "System";

    private (Guid? TenantId, bool IsPlatformAdmin) GetVerifiedCallerScope()
    {
        if (User?.Identity?.IsAuthenticated != true)
            return (null, false);

        var isPlatformAdmin =
            User.IsInRole("PlatformSuperAdmin") ||
            User.HasClaim(ClaimTypes.Role, "PlatformSuperAdmin") ||
            User.HasClaim("role", "PlatformSuperAdmin");

        var claimTenant = User.FindFirst("tenant_id")?.Value ?? User.FindFirst("TenantId")?.Value;
        Guid? tenantId = Guid.TryParse(claimTenant, out var parsed) && parsed != Guid.Empty ? parsed : null;
        return (tenantId, isPlatformAdmin);
    }

    private static (string CanonicalType, string Subtype)? NormalizeAccountTypeAndSubtype(string? rawType)
    {
        var trimmed = (rawType ?? "CASH").Trim().ToUpperInvariant();
        return trimmed switch
        {
            "CASH" or "CASHBOX" => ("Cashbox", "CASH"),
            "ZAINCASH" => ("DigitalWallet", "ZAINCASH"),
            "WALLET" or "DIGITALWALLET" => ("DigitalWallet", "ZAINCASH"),
            "QICARD" => ("BankAccount", "QICARD"),
            "BANK" or "BANKACCOUNT" => ("BankAccount", "BANK"),
            _ => null
        };
    }

    // =========================================================================
    // 1. Vouchers (Receipt / Payment / Transfers / Ledger)
    // =========================================================================

    [HttpGet("vouchers")]
    [HasPermission(Permissions.Treasury.AccountsView)]
    public async Task<IActionResult> GetVouchers(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] string? type = null,
        [FromQuery] Guid? accountId = null,
        [FromQuery] string? search = null,
        [FromQuery] Guid? branchId = null)
    {
        var (callerTenantId, isPlatformAdmin) = GetVerifiedCallerScope();
        if (!callerTenantId.HasValue && !isPlatformAdmin)
        {
            return Unauthorized(new { errorCode = "ERR_TENANT_REQUIRED" });
        }

        var branchAccess = await _branchContext.ResolveBranchContextAsync(branchId, requireSingleBranch: false);
        if (!branchAccess.Success)
        {
            return StatusCode(branchAccess.HttpStatusCode, new
            {
                success = false,
                errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                domain = branchAccess.Domain ?? "BRANCH"
            });
        }

        var tenantId = callerTenantId ?? _context.CurrentTenantId;
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var query = _context.TreasuryTransactions
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(tt => !tenantId.HasValue || tt.TenantId == tenantId.Value)
            .Include(tt => tt.CashBox)
            .Include(tt => tt.Supplier)
            .Include(tt => tt.Customer)
            .AsQueryable();

        if (branchAccess.EffectiveBranchId.HasValue)
        {
            var filterBranchId = branchAccess.EffectiveBranchId.Value;
            query = query.Where(tt =>
                tt.BranchId == filterBranchId ||
                (tt.BranchId == null && tt.CashBox != null && tt.CashBox.BranchId == filterBranchId));
        }
        else if (!branchAccess.AllBranchesAllowed)
        {
            var allowedIds = branchAccess.AllowedBranchIds;
            query = query.Where(tt =>
                (tt.BranchId.HasValue && allowedIds.Contains(tt.BranchId.Value)) ||
                (tt.BranchId == null && tt.CashBox != null && tt.CashBox.BranchId.HasValue && allowedIds.Contains(tt.CashBox.BranchId.Value)));
        }

        if (accountId.HasValue && accountId.Value != Guid.Empty)
        {
            query = query.Where(tt => tt.CashBoxId == accountId.Value);
        }

        if (!string.IsNullOrWhiteSpace(type) && !string.Equals(type, "ALL", StringComparison.OrdinalIgnoreCase))
        {
            var normType = type.Trim().ToUpperInvariant();
            if (normType == "TRANSFER")
            {
                query = query.Where(tt => tt.TransactionType == "TRANSFER_OUT" || tt.TransactionType == "TRANSFER_IN");
            }
            else
            {
                query = query.Where(tt => tt.TransactionType.ToUpper() == normType);
            }
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(tt =>
                (tt.ReferenceNumber != null && tt.ReferenceNumber.ToLower().Contains(term)) ||
                (tt.PartyName != null && tt.PartyName.ToLower().Contains(term)) ||
                (tt.Notes != null && tt.Notes.ToLower().Contains(term)) ||
                (tt.CashBox != null && tt.CashBox.Name.ToLower().Contains(term)) ||
                (tt.Supplier != null && tt.Supplier.CompanyName.ToLower().Contains(term)) ||
                (tt.Customer != null && tt.Customer.Name.ToLower().Contains(term)));
        }

        var totalCount = await query.CountAsync();
        var items = await query
            .OrderByDescending(tt => tt.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(tt => new
            {
                tt.Id,
                tt.CashBoxId,
                CashBoxName = tt.CashBox != null ? tt.CashBox.Name : string.Empty,
                CashBoxCode = tt.CashBox != null ? tt.CashBox.Code : string.Empty,
                AccountType = tt.CashBox != null ? tt.CashBox.AccountType : "Cashbox",
                Currency = tt.CashBox != null ? tt.CashBox.Currency : "IQD",
                tt.TransactionType,
                tt.Amount,
                tt.BalanceAfter,
                tt.ReferenceNumber,
                PartyName = tt.PartyName ?? (tt.Customer != null ? tt.Customer.Name : (tt.Supplier != null ? tt.Supplier.CompanyName : null)),
                PartyType = tt.CustomerId != null ? "Customer" : (tt.SupplierId != null ? "Supplier" : "General"),
                tt.ExpenseVoucherId,
                tt.PurchaseBillId,
                tt.SupplierId,
                tt.CustomerId,
                tt.TransferGroupId,
                tt.VoucherDate,
                tt.Notes,
                tt.CreatedBy,
                tt.CreatedAt
            })
            .ToListAsync();

        return Ok(new
        {
            items,
            totalCount,
            page,
            pageSize
        });
    }

    private Task<CashBox?> LockActiveCashBoxAsync(Guid accountId, Guid? tenantId)
    {
        return tenantId.HasValue
            ? _context.CashBoxes
                .FromSqlInterpolated($@"
                    SELECT * FROM cash_boxes
                    WHERE id = {accountId} AND is_active = true AND tenant_id = {tenantId.Value}
                    FOR UPDATE")
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync()
            : _context.CashBoxes
                .FromSqlInterpolated($@"
                    SELECT * FROM cash_boxes
                    WHERE id = {accountId} AND is_active = true
                    FOR UPDATE")
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync();
    }

    private Task<Customer?> LockActiveCustomerAsync(Guid customerId, Guid? tenantId)
    {
        return tenantId.HasValue
            ? _context.Customers
                .FromSqlInterpolated($@"
                    SELECT * FROM customers
                    WHERE id = {customerId} AND is_active = true AND tenant_id = {tenantId.Value}
                    FOR UPDATE")
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync()
            : _context.Customers
                .FromSqlInterpolated($@"
                    SELECT * FROM customers
                    WHERE id = {customerId} AND is_active = true
                    FOR UPDATE")
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync();
    }

    private Task<Supplier?> LockActiveSupplierAsync(Guid supplierId, Guid? tenantId)
    {
        return tenantId.HasValue
            ? _context.Suppliers
                .FromSqlInterpolated($@"
                    SELECT * FROM suppliers
                    WHERE id = {supplierId} AND is_active = true AND tenant_id = {tenantId.Value}
                    FOR UPDATE")
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync()
            : _context.Suppliers
                .FromSqlInterpolated($@"
                    SELECT * FROM suppliers
                    WHERE id = {supplierId} AND is_active = true
                    FOR UPDATE")
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync();
    }

    [HttpPost("vouchers/receipt")]
    [HasPermission(Permissions.Treasury.VouchersManage)]
    public async Task<IActionResult> CreateReceiptVoucher([FromBody] TreasuryVoucherRequestDto dto)
    {
        var (callerTenantId, isPlatformAdmin) = GetVerifiedCallerScope();
        if (!callerTenantId.HasValue && !isPlatformAdmin)
        {
            return Unauthorized(new { errorCode = "ERR_TENANT_REQUIRED" });
        }

        var roundedAmount = Math.Round(dto.Amount, 4, MidpointRounding.AwayFromZero);
        if (roundedAmount <= 0m)
        {
            return BadRequest(new { errorCode = "ERR_INVALID_AMOUNT" });
        }

        if (dto.AccountId == Guid.Empty)
        {
            return BadRequest(new { errorCode = "ERR_TREASURY_ACCOUNT_REQUIRED" });
        }

        var normPartyType = (dto.PartyType ?? string.Empty).Trim();
        var wantsCustomer = string.Equals(normPartyType, "Customer", StringComparison.OrdinalIgnoreCase)
            || (dto.CustomerId.HasValue && dto.CustomerId.Value != Guid.Empty);

        if (wantsCustomer && (!dto.CustomerId.HasValue || dto.CustomerId.Value == Guid.Empty))
        {
            return BadRequest(new { errorCode = "ERR_CUSTOMER_REQUIRED" });
        }

        if (dto.CustomerId.HasValue && dto.CustomerId.Value != Guid.Empty && dto.SupplierId.HasValue && dto.SupplierId.Value != Guid.Empty)
        {
            return BadRequest(new { errorCode = "ERR_INVALID_VOUCHER_PARTY" });
        }

        var tenantId = callerTenantId ?? _context.CurrentTenantId;
        var actor = CurrentActorName;

        await using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            var cashBox = await LockActiveCashBoxAsync(dto.AccountId, tenantId);
            if (cashBox == null)
            {
                await transaction.RollbackAsync();
                return NotFound(new { errorCode = "ERR_TREASURY_ACCOUNT_NOT_FOUND" });
            }

            if (cashBox.BranchId.HasValue)
            {
                var branchAccess = await _branchContext.ResolveBranchContextAsync(cashBox.BranchId, requireSingleBranch: false);
                if (!branchAccess.Success)
                {
                    await transaction.RollbackAsync();
                    return StatusCode(branchAccess.HttpStatusCode, new
                    {
                        success = false,
                        errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                        domain = branchAccess.Domain ?? "BRANCH"
                    });
                }
            }

            Customer? customer = null;
            decimal? previousCustomerBalance = null;
            if (wantsCustomer)
            {
                customer = await LockActiveCustomerAsync(dto.CustomerId!.Value, tenantId);
                if (customer == null)
                {
                    await transaction.RollbackAsync();
                    return NotFound(new { errorCode = "ERR_CUSTOMER_NOT_FOUND" });
                }
                previousCustomerBalance = customer.CurrentBalance;
                // Overpayment is permitted per business rule: surplus becomes advance customer credit.
                customer.CurrentBalance = Math.Round(customer.CurrentBalance - roundedAmount, 4, MidpointRounding.AwayFromZero);
                customer.UpdatedAt = DateTime.UtcNow;
            }

            var previousBalance = cashBox.CurrentBalance;
            cashBox.CurrentBalance = Math.Round(cashBox.CurrentBalance + roundedAmount, 4, MidpointRounding.AwayFromZero);
            cashBox.UpdatedAt = DateTime.UtcNow;

            var seqTenantId = tenantId ?? cashBox.TenantId
                ?? throw new InvalidOperationException("ERR_TENANT_REQUIRED");
            var voucherNo = await _sequenceGenerator.NextCodeAsync(seqTenantId, SequenceEntityType.ReceiptVoucher);
            var voucherDate = dto.VoucherDate?.ToUniversalTime() ?? DateTimeOffset.UtcNow;
            var partyName = customer != null
                ? customer.Name
                : (string.IsNullOrWhiteSpace(dto.PartyName) ? null : dto.PartyName.Trim());
            var combinedNotes = BuildVoucherNotes(dto.Reference, dto.Notes);

            var entry = new TreasuryTransaction
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId ?? cashBox.TenantId,
                BranchId = cashBox.BranchId,
                CashBoxId = cashBox.Id,
                CustomerId = customer?.Id,
                TransactionType = "RECEIPT",
                Amount = roundedAmount,
                BalanceAfter = cashBox.CurrentBalance,
                ReferenceNumber = voucherNo,
                PartyName = partyName,
                VoucherDate = voucherDate,
                Notes = combinedNotes,
                CreatedBy = actor,
                CreatedAt = DateTimeOffset.UtcNow
            };

            _context.TreasuryTransactions.Add(entry);

            if (customer != null)
            {
                _context.CustomerLedgers.Add(new CustomerLedger
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId ?? cashBox.TenantId,
                    CustomerId = customer.Id,
                    TransactionType = "RECEIPT_VOUCHER",
                    ReferenceId = entry.Id,
                    ReferenceNumber = voucherNo,
                    Debit = 0.0000m,
                    Credit = roundedAmount,
                    RunningBalance = customer.CurrentBalance,
                    Notes = combinedNotes ?? $"{voucherNo} - {customer.Name}",
                    CreatedAt = DateTime.UtcNow
                });
            }

            _context.AuditLogs.Add(new AuditLog
            {
                TenantId = tenantId ?? cashBox.TenantId,
                UserId = actor,
                Username = actor,
                Action = "TREASURY_RECEIPT",
                EntityName = "treasury_transactions",
                EntityId = entry.Id.ToString(),
                OldValues = JsonSerializer.Serialize(new
                {
                    CashBoxBalance = previousBalance,
                    CustomerId = customer?.Id,
                    CustomerBalance = previousCustomerBalance
                }),
                NewValues = JsonSerializer.Serialize(new
                {
                    VoucherNo = voucherNo,
                    AccountId = cashBox.Id,
                    Amount = roundedAmount,
                    CashBoxBalance = cashBox.CurrentBalance,
                    CustomerId = customer?.Id,
                    CustomerBalance = customer?.CurrentBalance
                }),
                Timestamp = DateTimeOffset.UtcNow
            });

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            if (_realtimePublisher != null && seqTenantId != Guid.Empty)
            {
                await _realtimePublisher.PublishTenantEventAsync(seqTenantId, RealtimeEventTypes.InvoiceOrTreasuryUpdated, entry.Id.ToString());
            }

            return Ok(new
            {
                success = true,
                voucher = new
                {
                    entry.Id,
                    entry.CashBoxId,
                    CashBoxName = cashBox.Name,
                    CashBoxCode = cashBox.Code,
                    cashBox.AccountType,
                    cashBox.Currency,
                    entry.TransactionType,
                    entry.Amount,
                    entry.BalanceAfter,
                    entry.ReferenceNumber,
                    entry.PartyName,
                    PartyType = customer != null ? "Customer" : "General",
                    entry.CustomerId,
                    entry.SupplierId,
                    entry.VoucherDate,
                    entry.Notes,
                    entry.CreatedBy,
                    entry.CreatedAt
                },
                accountNewBalance = cashBox.CurrentBalance,
                customerNewBalance = customer?.CurrentBalance
            });
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            _logger.LogError(ex, "Failed to post receipt voucher");
            return StatusCode(500, new { errorCode = "ERR_TREASURY_VOUCHER_FAILED" });
        }
    }

    [HttpPost("vouchers/payment")]
    [HasPermission(Permissions.Treasury.VouchersManage)]
    public async Task<IActionResult> CreatePaymentVoucher([FromBody] TreasuryVoucherRequestDto dto)
    {
        var (callerTenantId, isPlatformAdmin) = GetVerifiedCallerScope();
        if (!callerTenantId.HasValue && !isPlatformAdmin)
        {
            return Unauthorized(new { errorCode = "ERR_TENANT_REQUIRED" });
        }

        var roundedAmount = Math.Round(dto.Amount, 4, MidpointRounding.AwayFromZero);
        if (roundedAmount <= 0m)
        {
            return BadRequest(new { errorCode = "ERR_INVALID_AMOUNT" });
        }

        if (dto.AccountId == Guid.Empty)
        {
            return BadRequest(new { errorCode = "ERR_TREASURY_ACCOUNT_REQUIRED" });
        }

        var normPartyType = (dto.PartyType ?? string.Empty).Trim();
        var wantsSupplier = string.Equals(normPartyType, "Supplier", StringComparison.OrdinalIgnoreCase)
            || (dto.SupplierId.HasValue && dto.SupplierId.Value != Guid.Empty);

        if (wantsSupplier && (!dto.SupplierId.HasValue || dto.SupplierId.Value == Guid.Empty))
        {
            return BadRequest(new { errorCode = "ERR_SUPPLIER_REQUIRED" });
        }

        if (dto.CustomerId.HasValue && dto.CustomerId.Value != Guid.Empty && dto.SupplierId.HasValue && dto.SupplierId.Value != Guid.Empty)
        {
            return BadRequest(new { errorCode = "ERR_INVALID_VOUCHER_PARTY" });
        }

        var tenantId = callerTenantId ?? _context.CurrentTenantId;
        var actor = CurrentActorName;

        await using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            var cashBox = await LockActiveCashBoxAsync(dto.AccountId, tenantId);
            if (cashBox == null)
            {
                await transaction.RollbackAsync();
                return NotFound(new { errorCode = "ERR_TREASURY_ACCOUNT_NOT_FOUND" });
            }

            if (cashBox.BranchId.HasValue)
            {
                var branchAccess = await _branchContext.ResolveBranchContextAsync(cashBox.BranchId, requireSingleBranch: false);
                if (!branchAccess.Success)
                {
                    await transaction.RollbackAsync();
                    return StatusCode(branchAccess.HttpStatusCode, new
                    {
                        success = false,
                        errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                        domain = branchAccess.Domain ?? "BRANCH"
                    });
                }
            }

            if (cashBox.CurrentBalance < roundedAmount)
            {
                await transaction.RollbackAsync();
                return BadRequest(new
                {
                    errorCode = "ERR_INSUFFICIENT_TREASURY_BALANCE",
                    availableBalance = cashBox.CurrentBalance,
                    requiredAmount = roundedAmount
                });
            }

            Supplier? supplier = null;
            decimal? previousSupplierBalance = null;
            if (wantsSupplier)
            {
                supplier = await LockActiveSupplierAsync(dto.SupplierId!.Value, tenantId);
                if (supplier == null)
                {
                    await transaction.RollbackAsync();
                    return NotFound(new { errorCode = "ERR_SUPPLIER_NOT_FOUND" });
                }

                if (roundedAmount > supplier.CurrentBalance)
                {
                    await transaction.RollbackAsync();
                    return BadRequest(new
                    {
                        errorCode = "ERR_PAYMENT_EXCEEDS_SUPPLIER_BALANCE",
                        currentBalance = supplier.CurrentBalance,
                        requestedAmount = roundedAmount
                    });
                }

                previousSupplierBalance = supplier.CurrentBalance;
                supplier.CurrentBalance = Math.Round(supplier.CurrentBalance - roundedAmount, 4, MidpointRounding.AwayFromZero);
                supplier.UpdatedAt = DateTime.UtcNow;
            }

            var previousBalance = cashBox.CurrentBalance;
            cashBox.CurrentBalance = Math.Round(cashBox.CurrentBalance - roundedAmount, 4, MidpointRounding.AwayFromZero);
            cashBox.UpdatedAt = DateTime.UtcNow;

            var seqTenantId = tenantId ?? cashBox.TenantId
                ?? throw new InvalidOperationException("ERR_TENANT_REQUIRED");
            var voucherNo = await _sequenceGenerator.NextCodeAsync(seqTenantId, SequenceEntityType.PaymentVoucher);
            var voucherDate = dto.VoucherDate?.ToUniversalTime() ?? DateTimeOffset.UtcNow;
            var partyName = supplier != null
                ? supplier.CompanyName
                : (string.IsNullOrWhiteSpace(dto.PartyName) ? null : dto.PartyName.Trim());
            var combinedNotes = BuildVoucherNotes(dto.Reference, dto.Notes);

            var entry = new TreasuryTransaction
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId ?? cashBox.TenantId,
                BranchId = cashBox.BranchId,
                CashBoxId = cashBox.Id,
                SupplierId = supplier?.Id,
                TransactionType = "PAYMENT",
                Amount = roundedAmount,
                BalanceAfter = cashBox.CurrentBalance,
                ReferenceNumber = voucherNo,
                PartyName = partyName,
                VoucherDate = voucherDate,
                Notes = combinedNotes,
                CreatedBy = actor,
                CreatedAt = DateTimeOffset.UtcNow
            };

            _context.TreasuryTransactions.Add(entry);

            if (supplier != null)
            {
                _context.SupplierLedgers.Add(new SupplierLedger
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId ?? cashBox.TenantId,
                    SupplierId = supplier.Id,
                    TransactionType = "PAYMENT_VOUCHER",
                    ReferenceId = entry.Id,
                    ReferenceNumber = voucherNo,
                    Debit = roundedAmount,
                    Credit = 0.0000m,
                    RunningBalance = supplier.CurrentBalance,
                    Notes = combinedNotes ?? $"{voucherNo} - {supplier.CompanyName}",
                    CreatedAt = DateTime.UtcNow
                });
            }

            _context.AuditLogs.Add(new AuditLog
            {
                TenantId = tenantId ?? cashBox.TenantId,
                UserId = actor,
                Username = actor,
                Action = "TREASURY_PAYMENT",
                EntityName = "treasury_transactions",
                EntityId = entry.Id.ToString(),
                OldValues = JsonSerializer.Serialize(new
                {
                    CashBoxBalance = previousBalance,
                    SupplierId = supplier?.Id,
                    SupplierBalance = previousSupplierBalance
                }),
                NewValues = JsonSerializer.Serialize(new
                {
                    VoucherNo = voucherNo,
                    AccountId = cashBox.Id,
                    Amount = roundedAmount,
                    CashBoxBalance = cashBox.CurrentBalance,
                    SupplierId = supplier?.Id,
                    SupplierBalance = supplier?.CurrentBalance
                }),
                Timestamp = DateTimeOffset.UtcNow
            });

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            if (_realtimePublisher != null && seqTenantId != Guid.Empty)
            {
                await _realtimePublisher.PublishTenantEventAsync(seqTenantId, RealtimeEventTypes.InvoiceOrTreasuryUpdated, entry.Id.ToString());
            }

            return Ok(new
            {
                success = true,
                voucher = new
                {
                    entry.Id,
                    entry.CashBoxId,
                    CashBoxName = cashBox.Name,
                    CashBoxCode = cashBox.Code,
                    cashBox.AccountType,
                    cashBox.Currency,
                    entry.TransactionType,
                    entry.Amount,
                    entry.BalanceAfter,
                    entry.ReferenceNumber,
                    entry.PartyName,
                    PartyType = supplier != null ? "Supplier" : "General",
                    entry.CustomerId,
                    entry.SupplierId,
                    entry.VoucherDate,
                    entry.Notes,
                    entry.CreatedBy,
                    entry.CreatedAt
                },
                accountNewBalance = cashBox.CurrentBalance,
                supplierNewBalance = supplier?.CurrentBalance
            });
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            _logger.LogError(ex, "Failed to post payment voucher");
            return StatusCode(500, new { errorCode = "ERR_TREASURY_VOUCHER_FAILED" });
        }
    }

    [HttpPost("transfers")]
    [HasPermission(Permissions.Treasury.VouchersManage)]
    public async Task<IActionResult> TransferFunds([FromBody] TreasuryTransferRequestDto dto)
    {
        var roundedAmount = Math.Round(dto.Amount, 4, MidpointRounding.AwayFromZero);
        if (roundedAmount <= 0m)
        {
            return BadRequest(new { errorCode = "ERR_INVALID_AMOUNT" });
        }

        if (dto.FromAccountId == Guid.Empty || dto.ToAccountId == Guid.Empty)
        {
            return BadRequest(new { errorCode = "ERR_TREASURY_ACCOUNT_REQUIRED" });
        }

        if (dto.FromAccountId == dto.ToAccountId)
        {
            return BadRequest(new { errorCode = "ERR_SAME_TREASURY_ACCOUNT" });
        }

        var tenantId = _context.CurrentTenantId;
        var actor = CurrentActorName;

        await using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            var orderedIds = new[] { dto.FromAccountId, dto.ToAccountId }.OrderBy(id => id).ToArray();
            var first = await LockActiveCashBoxAsync(orderedIds[0], tenantId);
            var second = await LockActiveCashBoxAsync(orderedIds[1], tenantId);
            var source = first?.Id == dto.FromAccountId ? first : second;
            var dest = first?.Id == dto.ToAccountId ? first : second;

            if (source == null || dest == null)
            {
                await transaction.RollbackAsync();
                return NotFound(new { errorCode = "ERR_TREASURY_ACCOUNT_NOT_FOUND" });
            }

            if (source.BranchId.HasValue)
            {
                var srcAccess = await _branchContext.ResolveBranchContextAsync(source.BranchId, requireSingleBranch: false);
                if (!srcAccess.Success)
                {
                    await transaction.RollbackAsync();
                    return StatusCode(srcAccess.HttpStatusCode, new
                    {
                        success = false,
                        errorCode = srcAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                        domain = srcAccess.Domain ?? "BRANCH"
                    });
                }
            }
            if (dest.BranchId.HasValue)
            {
                var destAccess = await _branchContext.ResolveBranchContextAsync(dest.BranchId, requireSingleBranch: false);
                if (!destAccess.Success)
                {
                    await transaction.RollbackAsync();
                    return StatusCode(destAccess.HttpStatusCode, new
                    {
                        success = false,
                        errorCode = destAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                        domain = destAccess.Domain ?? "BRANCH"
                    });
                }
            }

            bool sameCurrency = string.Equals(source.Currency, dest.Currency, StringComparison.OrdinalIgnoreCase);
            decimal effectiveRate = 1m;
            if (!sameCurrency)
            {
                if (!dto.ExchangeRate.HasValue || dto.ExchangeRate.Value <= 0m)
                {
                    await transaction.RollbackAsync();
                    return BadRequest(new { errorCode = "ERR_EXCHANGE_RATE_REQUIRED" });
                }
                effectiveRate = dto.ExchangeRate.Value;
            }

            if (source.CurrentBalance < roundedAmount)
            {
                await transaction.RollbackAsync();
                return BadRequest(new
                {
                    errorCode = "ERR_INSUFFICIENT_TREASURY_BALANCE",
                    availableBalance = source.CurrentBalance,
                    requiredAmount = roundedAmount
                });
            }

            var prevSourceBal = source.CurrentBalance;
            var prevDestBal = dest.CurrentBalance;
            var convertedAmount = Math.Round(roundedAmount * effectiveRate, 4, MidpointRounding.AwayFromZero);

            source.CurrentBalance = Math.Round(source.CurrentBalance - roundedAmount, 4, MidpointRounding.AwayFromZero);
            source.UpdatedAt = DateTime.UtcNow;

            dest.CurrentBalance = Math.Round(dest.CurrentBalance + convertedAmount, 4, MidpointRounding.AwayFromZero);
            dest.UpdatedAt = DateTime.UtcNow;

            var transferGroupId = Guid.NewGuid();
            var transferRef = $"TR-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
            var voucherDate = dto.VoucherDate?.ToUniversalTime() ?? DateTimeOffset.UtcNow;
            var combinedNotes = BuildVoucherNotes(dto.Reference, dto.Notes);

            _context.TreasuryTransactions.Add(new TreasuryTransaction
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                BranchId = source.BranchId,
                CashBoxId = source.Id,
                TransactionType = "TRANSFER_OUT",
                Amount = roundedAmount,
                BalanceAfter = source.CurrentBalance,
                ReferenceNumber = transferRef,
                PartyName = dest.Name,
                TransferGroupId = transferGroupId,
                VoucherDate = voucherDate,
                Notes = sameCurrency ? combinedNotes : $"{combinedNotes} [FX {source.Currency}->{dest.Currency} @ {effectiveRate}]".Trim(),
                CreatedBy = actor,
                CreatedAt = DateTimeOffset.UtcNow
            });

            _context.TreasuryTransactions.Add(new TreasuryTransaction
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                BranchId = dest.BranchId,
                CashBoxId = dest.Id,
                TransactionType = "TRANSFER_IN",
                Amount = convertedAmount,
                BalanceAfter = dest.CurrentBalance,
                ReferenceNumber = transferRef,
                PartyName = source.Name,
                TransferGroupId = transferGroupId,
                VoucherDate = voucherDate,
                Notes = sameCurrency ? combinedNotes : $"{combinedNotes} [FX {source.Currency}->{dest.Currency} @ {effectiveRate}]".Trim(),
                CreatedBy = actor,
                CreatedAt = DateTimeOffset.UtcNow
            });

            _context.AuditLogs.Add(new AuditLog
            {
                TenantId = tenantId,
                UserId = actor,
                Username = actor,
                Action = "TREASURY_TRANSFER",
                EntityName = "cash_boxes",
                EntityId = transferGroupId.ToString(),
                OldValues = JsonSerializer.Serialize(new { SourceBalance = prevSourceBal, DestBalance = prevDestBal }),
                NewValues = JsonSerializer.Serialize(new
                {
                    ReferenceNumber = transferRef,
                    FromAccountId = source.Id,
                    ToAccountId = dest.Id,
                    Amount = roundedAmount,
                    SourceBalance = source.CurrentBalance,
                    DestBalance = dest.CurrentBalance
                }),
                Timestamp = DateTimeOffset.UtcNow
            });

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            var trTenantId = tenantId ?? source.TenantId;
            if (_realtimePublisher != null && trTenantId.HasValue && trTenantId.Value != Guid.Empty)
            {
                await _realtimePublisher.PublishTenantEventAsync(trTenantId.Value, RealtimeEventTypes.InvoiceOrTreasuryUpdated, transferRef);
            }

            return Ok(new
            {
                success = true,
                transferRef,
                fromAccountId = source.Id,
                fromNewBalance = source.CurrentBalance,
                toAccountId = dest.Id,
                toNewBalance = dest.CurrentBalance
            });
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            _logger.LogError(ex, "Failed to transfer treasury funds");
            return StatusCode(500, new { errorCode = "ERR_TREASURY_TRANSFER_FAILED" });
        }
    }

    // =========================================================================
    // 2. Flexible Treasury Accounts CRUD (/api/treasury/accounts)
    // =========================================================================

    [HttpGet("accounts")]
    [HasPermission(Permissions.Treasury.AccountsView)]
    public async Task<IActionResult> GetAccounts(
        [FromQuery] bool includeInactive = false,
        [FromQuery] Guid? branchId = null,
        [FromQuery] bool allBranches = false)
    {
        var (callerTenantId, isPlatformAdmin) = GetVerifiedCallerScope();
        if (!callerTenantId.HasValue && !isPlatformAdmin)
        {
            return Unauthorized(new { errorCode = "ERR_TENANT_REQUIRED" });
        }

        var branchAccess = await _branchContext.ResolveBranchContextAsync(allBranches ? null : branchId, requireSingleBranch: false, allowAllBranchesMode: allBranches);
        if (!branchAccess.Success)
        {
            return StatusCode(branchAccess.HttpStatusCode, new
            {
                success = false,
                errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                domain = branchAccess.Domain ?? "BRANCH"
            });
        }

        if (allBranches && !branchAccess.AllBranchesAllowed)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                errorCode = "ERR_BRANCH_ACCESS_DENIED",
                domain = "BRANCH"
            });
        }

        var query = _context.CashBoxes
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(cb => !callerTenantId.HasValue || cb.TenantId == callerTenantId.Value);

        if (!allBranches)
        {
            if (branchAccess.EffectiveBranchId.HasValue)
            {
                var filterBranchId = branchAccess.EffectiveBranchId.Value;
                query = query.Where(cb => cb.BranchId == filterBranchId);
            }
            else if (!branchAccess.AllBranchesAllowed)
            {
                var allowedIds = branchAccess.AllowedBranchIds;
                query = query.Where(cb => cb.BranchId.HasValue && allowedIds.Contains(cb.BranchId.Value));
            }
        }

        if (!includeInactive)
        {
            query = query.Where(cb => cb.IsActive);
        }

        var branchNames = callerTenantId.HasValue
            ? await _context.Branches
                .AsNoTracking()
                .Where(b => b.TenantId == callerTenantId.Value)
                .ToDictionaryAsync(b => b.Id, b => b.Name)
            : new Dictionary<Guid, string>();

        var accounts = await query
            .OrderByDescending(cb => cb.IsDefaultPos)
            .ThenByDescending(cb => cb.IsActive)
            .ThenBy(cb => cb.Code)
            .Select(cb => new
            {
                cb.Id,
                cb.BranchId,
                BranchName = cb.BranchId.HasValue ? branchNames.GetValueOrDefault(cb.BranchId.Value, string.Empty) : string.Empty,
                cb.Code,
                cb.Name,
                cb.AccountType,
                cb.AccountSubtype,
                cb.Currency,
                cb.CurrentBalance,
                cb.WalletOrAccountNumber,
                cb.IsDefaultPos,
                cb.Notes,
                cb.IsActive,
                cb.CreatedAt,
                cb.UpdatedAt
            })
            .ToListAsync();

        return Ok(accounts);
    }

    [HttpPost("accounts")]
    [HasPermission(Permissions.Treasury.CashBoxesManage)]
    public async Task<IActionResult> CreateAccount([FromBody] CreateTreasuryAccountDto? dto)
    {
        if (dto == null || string.IsNullOrWhiteSpace(dto.Name))
        {
            return BadRequest(new { errorCode = "ERR_TREASURY_ACCOUNT_NAME_REQUIRED" });
        }

        var (callerTenantId, _) = GetVerifiedCallerScope();
        if (!callerTenantId.HasValue)
        {
            return Unauthorized(new { errorCode = "ERR_TENANT_REQUIRED" });
        }

        var tenantId = callerTenantId.Value;

        var branchAccess = await _branchContext.ResolveBranchContextAsync(dto.BranchId, requireSingleBranch: true);
        if (!branchAccess.Success || !branchAccess.EffectiveBranchId.HasValue)
        {
            return StatusCode(branchAccess.HttpStatusCode, new
            {
                success = false,
                errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_REQUIRED",
                domain = branchAccess.Domain ?? "BRANCH"
            });
        }
        var targetBranchId = branchAccess.EffectiveBranchId.Value;

        var typeResolution = NormalizeAccountTypeAndSubtype(dto.AccountType);
        if (!typeResolution.HasValue)
        {
            return BadRequest(new { errorCode = "ERR_INVALID_ACCOUNT_TYPE" });
        }

        var (normalizedType, accountSubtype) = typeResolution.Value;
        var currency = string.IsNullOrWhiteSpace(dto.Currency) ? "IQD" : dto.Currency.Trim().ToUpperInvariant();
        if (!ValidCurrencies.Contains(currency))
        {
            return BadRequest(new { errorCode = "ERR_INVALID_CURRENCY" });
        }

        var rawOpening = dto.OpeningBalance ?? dto.InitialBalance;
        var openingBalance = Math.Round(rawOpening, 4, MidpointRounding.AwayFromZero);
        if (openingBalance < 0m)
        {
            return BadRequest(new { errorCode = "ERR_INVALID_OPENING_BALANCE" });
        }

        var multiBoxCheck = await _planService.CheckFeatureAccessAsync(tenantId, PlanFeatureKeys.MultipleBanksAndCashboxes);
        if (!multiBoxCheck.IsAllowed)
        {
            var existingBoxesCount = await _context.CashBoxes
                .IgnoreQueryFilters()
                .CountAsync(cb => cb.IsActive && cb.TenantId == tenantId);

            if (normalizedType != "Cashbox" || existingBoxesCount >= 1)
            {
                return StatusCode(403, new
                {
                    success = false,
                    errorCode = "ERR_PLAN_FEATURE_LOCKED",
                    details = new
                    {
                        featureKey = multiBoxCheck.FeatureKey,
                        currentPlan = multiBoxCheck.CurrentPlan,
                        requiredPlan = multiBoxCheck.RequiredPlan
                    }
                });
            }
        }

        var actor = CurrentActorName;
        var cleanName = dto.Name.Trim();
        var cleanWalletOrAccountNumber = string.IsNullOrWhiteSpace(dto.WalletOrAccountNumber)
            ? null
            : dto.WalletOrAccountNumber.Trim();
        var cleanNotes = string.IsNullOrWhiteSpace(dto.Notes) ? null : dto.Notes.Trim();
        if (cleanNotes != null && cleanNotes.Length > 500)
        {
            cleanNotes = cleanNotes[..500];
        }

        await using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            var nameExists = await _context.CashBoxes
                .IgnoreQueryFilters()
                .AnyAsync(cb => cb.TenantId == tenantId && cb.Name.ToLower() == cleanName.ToLower());

            if (nameExists)
            {
                await transaction.RollbackAsync();
                return Conflict(new { errorCode = "ERR_DUPLICATE_ACCOUNT_NAME" });
            }

            string code;
            if (!string.IsNullOrWhiteSpace(dto.Code))
            {
                code = dto.Code.Trim().ToUpperInvariant();
                var exists = await _context.CashBoxes
                    .IgnoreQueryFilters()
                    .AnyAsync(cb => cb.TenantId == tenantId && cb.Code.ToUpper() == code);
                if (exists)
                {
                    await transaction.RollbackAsync();
                    return Conflict(new { errorCode = "ERR_TREASURY_ACCOUNT_CODE_EXISTS" });
                }
            }
            else
            {
                var prefix = accountSubtype switch
                {
                    "ZAINCASH" => "WAL",
                    "QICARD" => "QI",
                    "BANK" => "BNK",
                    _ => "CB"
                };
                var count = await _context.CashBoxes
                    .IgnoreQueryFilters()
                    .CountAsync(cb => cb.TenantId == tenantId);
                var seq = count + 1;
                do
                {
                    code = $"{prefix}-{seq:D2}";
                    seq++;
                } while (await _context.CashBoxes.IgnoreQueryFilters().AnyAsync(cb => cb.TenantId == tenantId && cb.Code.ToUpper() == code));
            }

            if (dto.IsDefaultPos)
            {
                await _context.CashBoxes
                    .IgnoreQueryFilters()
                    .Where(cb => cb.TenantId == tenantId && cb.IsDefaultPos)
                    .ExecuteUpdateAsync(s => s.SetProperty(cb => cb.IsDefaultPos, false));
            }

            var now = DateTime.UtcNow;
            var cashBox = new CashBox
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                BranchId = targetBranchId,
                Code = code,
                Name = cleanName,
                AccountType = normalizedType,
                AccountSubtype = accountSubtype,
                Currency = currency,
                CurrentBalance = openingBalance,
                WalletOrAccountNumber = cleanWalletOrAccountNumber,
                IsDefaultPos = dto.IsDefaultPos,
                Notes = cleanNotes,
                IsActive = true,
                CreatedAt = now,
                UpdatedAt = now
            };

            _context.CashBoxes.Add(cashBox);

            if (openingBalance > 0m)
            {
                var openingRef = $"OB-{code}-{now:yyyyMMdd}";
                _context.TreasuryTransactions.Add(new TreasuryTransaction
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    BranchId = targetBranchId,
                    CashBoxId = cashBox.Id,
                    TransactionType = "RECEIPT",
                    Amount = openingBalance,
                    BalanceAfter = openingBalance,
                    ReferenceNumber = openingRef,
                    PartyName = cashBox.Name,
                    VoucherDate = DateTimeOffset.UtcNow,
                    Notes = cleanNotes ?? openingRef,
                    CreatedBy = actor,
                    CreatedAt = DateTimeOffset.UtcNow
                });
            }

            _context.AuditLogs.Add(new AuditLog
            {
                TenantId = tenantId,
                UserId = actor,
                Username = actor,
                Action = "CREATE_TREASURY_ACC",
                EntityName = "cash_boxes",
                EntityId = cashBox.Id.ToString(),
                NewValues = JsonSerializer.Serialize(new
                {
                    cashBox.Code,
                    cashBox.Name,
                    cashBox.AccountType,
                    cashBox.AccountSubtype,
                    cashBox.Currency,
                    cashBox.CurrentBalance,
                    cashBox.IsDefaultPos
                }),
                Timestamp = DateTimeOffset.UtcNow
            });

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            if (_realtimePublisher != null)
            {
                await _realtimePublisher.PublishTenantEventAsync(tenantId, RealtimeEventTypes.InvoiceOrTreasuryUpdated, cashBox.Id.ToString());
            }

            return Ok(new
            {
                cashBox.Id,
                cashBox.BranchId,
                cashBox.Code,
                cashBox.Name,
                cashBox.AccountType,
                cashBox.AccountSubtype,
                cashBox.Currency,
                cashBox.CurrentBalance,
                cashBox.WalletOrAccountNumber,
                cashBox.IsDefaultPos,
                cashBox.Notes,
                cashBox.IsActive,
                cashBox.CreatedAt
            });
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            _logger.LogError(ex, "Failed to create treasury account");
            return StatusCode(500, new { errorCode = "ERR_TREASURY_ACCOUNT_SAVE_FAILED" });
        }
    }

    [HttpPut("accounts/{id:guid}")]
    [HasPermission(Permissions.Treasury.CashBoxesManage)]
    public async Task<IActionResult> UpdateAccount(Guid id, [FromBody] UpdateTreasuryAccountDto? dto)
    {
        if (dto == null || string.IsNullOrWhiteSpace(dto.Name))
        {
            return BadRequest(new { errorCode = "ERR_TREASURY_ACCOUNT_NAME_REQUIRED" });
        }

        var typeResolution = NormalizeAccountTypeAndSubtype(dto.AccountType);
        if (!typeResolution.HasValue)
        {
            return BadRequest(new { errorCode = "ERR_INVALID_ACCOUNT_TYPE" });
        }

        var (normalizedType, accountSubtype) = typeResolution.Value;
        var (callerTenantId, isPlatformAdmin) = GetVerifiedCallerScope();
        if (!callerTenantId.HasValue && !isPlatformAdmin)
        {
            return Unauthorized(new { errorCode = "ERR_TENANT_REQUIRED" });
        }

        await using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            var cashBox = await _context.CashBoxes
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(cb => cb.Id == id && (!callerTenantId.HasValue || cb.TenantId == callerTenantId.Value));

            if (cashBox == null)
            {
                await transaction.RollbackAsync();
                return NotFound(new { errorCode = "ERR_TREASURY_ACCOUNT_NOT_FOUND" });
            }

            if (cashBox.BranchId.HasValue)
            {
                var branchAccess = await _branchContext.ResolveBranchContextAsync(cashBox.BranchId, requireSingleBranch: false);
                if (!branchAccess.Success)
                {
                    await transaction.RollbackAsync();
                    return StatusCode(branchAccess.HttpStatusCode, new
                    {
                        success = false,
                        errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                        domain = branchAccess.Domain ?? "BRANCH"
                    });
                }
            }

            var targetTenantId = cashBox.TenantId;
            var cleanName = dto.Name.Trim();
            var nameExists = await _context.CashBoxes
                .IgnoreQueryFilters()
                .AnyAsync(cb =>
                    cb.Id != id &&
                    cb.TenantId == targetTenantId &&
                    cb.Name.ToLower() == cleanName.ToLower());

            if (nameExists)
            {
                await transaction.RollbackAsync();
                return Conflict(new { errorCode = "ERR_DUPLICATE_ACCOUNT_NAME" });
            }

            if (!string.IsNullOrWhiteSpace(dto.Currency))
            {
                var nextCurrency = dto.Currency.Trim().ToUpperInvariant();
                if (!ValidCurrencies.Contains(nextCurrency))
                {
                    await transaction.RollbackAsync();
                    return BadRequest(new { errorCode = "ERR_INVALID_CURRENCY" });
                }

                if (!string.Equals(cashBox.Currency, nextCurrency, StringComparison.OrdinalIgnoreCase))
                {
                    var hasLedgerOrBalance = cashBox.CurrentBalance != 0m || await _context.TreasuryTransactions
                        .IgnoreQueryFilters()
                        .AnyAsync(tt => tt.CashBoxId == cashBox.Id && tt.TenantId == targetTenantId);

                    if (hasLedgerOrBalance)
                    {
                        await transaction.RollbackAsync();
                        return BadRequest(new { errorCode = "ERR_CURRENCY_CHANGE_BLOCKED" });
                    }

                    cashBox.Currency = nextCurrency;
                }
            }

            if (dto.IsActive.HasValue && !dto.IsActive.Value && cashBox.IsActive)
            {
                var otherActiveCount = await _context.CashBoxes
                    .IgnoreQueryFilters()
                    .CountAsync(cb => cb.Id != id && cb.IsActive && cb.TenantId == targetTenantId);
                if (otherActiveCount == 0)
                {
                    await transaction.RollbackAsync();
                    return BadRequest(new { errorCode = "ERR_LAST_ACTIVE_TREASURY_ACCOUNT" });
                }
            }

            if (dto.IsDefaultPos == true && targetTenantId.HasValue)
            {
                await _context.CashBoxes
                    .IgnoreQueryFilters()
                    .Where(cb => cb.TenantId == targetTenantId && cb.Id != id && cb.IsDefaultPos)
                    .ExecuteUpdateAsync(s => s.SetProperty(cb => cb.IsDefaultPos, false));
            }

            cashBox.Name = cleanName;
            cashBox.AccountType = normalizedType;
            cashBox.AccountSubtype = accountSubtype;
            if (dto.WalletOrAccountNumber != null)
            {
                cashBox.WalletOrAccountNumber = string.IsNullOrWhiteSpace(dto.WalletOrAccountNumber)
                    ? null
                    : dto.WalletOrAccountNumber.Trim();
            }
            if (dto.IsDefaultPos.HasValue)
            {
                cashBox.IsDefaultPos = dto.IsDefaultPos.Value;
            }
            if (dto.Notes != null)
            {
                var trimmedNotes = dto.Notes.Trim();
                cashBox.Notes = string.IsNullOrEmpty(trimmedNotes)
                    ? null
                    : (trimmedNotes.Length > 500 ? trimmedNotes[..500] : trimmedNotes);
            }
            if (dto.IsActive.HasValue)
            {
                cashBox.IsActive = dto.IsActive.Value;
            }
            cashBox.UpdatedAt = DateTime.UtcNow;

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            var updAccountTenantId = targetTenantId ?? callerTenantId;
            if (_realtimePublisher != null && updAccountTenantId.HasValue && updAccountTenantId.Value != Guid.Empty)
            {
                await _realtimePublisher.PublishTenantEventAsync(updAccountTenantId.Value, RealtimeEventTypes.InvoiceOrTreasuryUpdated, cashBox.Id.ToString());
            }

            return Ok(new
            {
                cashBox.Id,
                cashBox.BranchId,
                cashBox.Code,
                cashBox.Name,
                cashBox.AccountType,
                cashBox.AccountSubtype,
                cashBox.Currency,
                cashBox.CurrentBalance,
                cashBox.WalletOrAccountNumber,
                cashBox.IsDefaultPos,
                cashBox.Notes,
                cashBox.IsActive,
                cashBox.UpdatedAt
            });
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            _logger.LogError(ex, "Failed to update treasury account {AccountId}", id);
            return StatusCode(500, new { errorCode = "ERR_TREASURY_ACCOUNT_SAVE_FAILED" });
        }
    }

    [HttpPatch("accounts/{id:guid}/toggle")]
    [HasPermission(Permissions.Treasury.CashBoxesManage)]
    public async Task<IActionResult> ToggleAccountActive(Guid id)
    {
        var (callerTenantId, isPlatformAdmin) = GetVerifiedCallerScope();
        if (!callerTenantId.HasValue && !isPlatformAdmin)
        {
            return Unauthorized(new { errorCode = "ERR_TENANT_REQUIRED" });
        }

        var cashBox = await _context.CashBoxes
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(cb => cb.Id == id && (!callerTenantId.HasValue || cb.TenantId == callerTenantId.Value));

        if (cashBox == null)
        {
            return NotFound(new { errorCode = "ERR_TREASURY_ACCOUNT_NOT_FOUND" });
        }

        if (cashBox.BranchId.HasValue)
        {
            var branchAccess = await _branchContext.ResolveBranchContextAsync(cashBox.BranchId, requireSingleBranch: false);
            if (!branchAccess.Success)
            {
                return StatusCode(branchAccess.HttpStatusCode, new
                {
                    success = false,
                    errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                    domain = branchAccess.Domain ?? "BRANCH"
                });
            }
        }

        if (cashBox.IsActive)
        {
            var otherActiveCount = await _context.CashBoxes
                .IgnoreQueryFilters()
                .CountAsync(cb => cb.Id != id && cb.IsActive && cb.TenantId == cashBox.TenantId);
            if (otherActiveCount == 0)
            {
                return BadRequest(new { errorCode = "ERR_LAST_ACTIVE_TREASURY_ACCOUNT" });
            }
        }

        cashBox.IsActive = !cashBox.IsActive;
        cashBox.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        return Ok(new
        {
            cashBox.Id,
            cashBox.Code,
            cashBox.Name,
            cashBox.AccountType,
            cashBox.AccountSubtype,
            cashBox.Currency,
            cashBox.CurrentBalance,
            cashBox.WalletOrAccountNumber,
            cashBox.IsDefaultPos,
            cashBox.Notes,
            cashBox.IsActive,
            cashBox.UpdatedAt
        });
    }

    [HttpDelete("accounts/{id:guid}")]
    [HasPermission(Permissions.Treasury.CashBoxesManage)]
    public async Task<IActionResult> DeactivateAccount(Guid id)
    {
        var (callerTenantId, isPlatformAdmin) = GetVerifiedCallerScope();
        if (!callerTenantId.HasValue && !isPlatformAdmin)
        {
            return Unauthorized(new { errorCode = "ERR_TENANT_REQUIRED" });
        }

        var cashBox = await _context.CashBoxes
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(cb => cb.Id == id && (!callerTenantId.HasValue || cb.TenantId == callerTenantId.Value));

        if (cashBox == null)
        {
            return NotFound(new { errorCode = "ERR_TREASURY_ACCOUNT_NOT_FOUND" });
        }

        if (cashBox.BranchId.HasValue)
        {
            var branchAccess = await _branchContext.ResolveBranchContextAsync(cashBox.BranchId, requireSingleBranch: false);
            if (!branchAccess.Success)
            {
                return StatusCode(branchAccess.HttpStatusCode, new
                {
                    success = false,
                    errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                    domain = branchAccess.Domain ?? "BRANCH"
                });
            }
        }

        var otherActiveCount = await _context.CashBoxes
            .IgnoreQueryFilters()
            .CountAsync(cb => cb.Id != id && cb.IsActive && cb.TenantId == cashBox.TenantId);
        if (otherActiveCount == 0)
        {
            return BadRequest(new { errorCode = "ERR_LAST_ACTIVE_TREASURY_ACCOUNT" });
        }

        cashBox.IsActive = false;
        cashBox.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        return Ok(new { success = true, id = cashBox.Id, isActive = cashBox.IsActive });
    }

    private static string? BuildVoucherNotes(string? reference, string? notes)
    {
        var cleanRef = string.IsNullOrWhiteSpace(reference) ? null : reference.Trim();
        var cleanNotes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        string? combined = (cleanRef, cleanNotes) switch
        {
            (not null, not null) => $"{cleanRef} — {cleanNotes}",
            (not null, null) => cleanRef,
            (null, not null) => cleanNotes,
            _ => null
        };
        if (combined != null && combined.Length > 500)
        {
            return combined[..500];
        }
        return combined;
    }
}
