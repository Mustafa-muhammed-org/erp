using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;
using Erp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ERP.Warehouse.Api.Services;

/// <summary>
/// A payment method or its treasury account is not usable. Carries a specific error code and
/// the HTTP status the controller should return. Thrown before or inside the sale transaction,
/// so the sale is rolled back and nothing is written.
/// </summary>
public sealed class PaymentAccountException : ApplicationException
{
    public PaymentAccountException(string errorCode, int statusCode)
        : base(errorCode)
    {
        ErrorCode = errorCode;
        StatusCode = statusCode;
    }

    public string ErrorCode { get; }
    public int StatusCode { get; }
}

/// <summary>
/// The payment methods a sale can use, their accepted spellings, and which treasury account
/// kind may receive each one.
/// </summary>
public static class SalePaymentMethods
{
    public const string Cash = "CASH";
    public const string Card = "CARD";
    public const string BankTransfer = "BANK_TRANSFER";
    public const string ZainCash = "ZAIN_CASH";
    public const string QiCard = "QI_CARD";
    public const string Credit = "CREDIT";
    public const string Installment = "INSTALLMENT";
    public const string Cod = "COD";

    /// <summary>Methods whose money enters a treasury account at the moment of the sale or payment.</summary>
    public static readonly IReadOnlySet<string> TreasuryMethods =
        new HashSet<string>(StringComparer.Ordinal) { Cash, Card, BankTransfer, ZainCash, QiCard };

    /// <summary>
    /// Returns the canonical method, or null when the value is unknown or does not say which
    /// account receives the money (for example "WALLET" or "ELECTRONIC": which wallet?).
    /// An empty value means cash, as the request DTOs have always defaulted.
    /// </summary>
    public static string? Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return Cash;
        }

        return raw.Trim().ToUpperInvariant() switch
        {
            "CASH" => Cash,
            "CARD" or "CREDIT_CARD" => Card,
            "BANK_TRANSFER" => BankTransfer,
            "ZAIN_CASH" or "ZAINCASH" => ZainCash,
            "QI_CARD" or "QICARD" => QiCard,
            "CREDIT" or "CUSTOMER_ACCOUNT_DEBIT" => Credit,
            "INSTALLMENT" => Installment,
            "COD" => Cod,
            _ => null
        };
    }

    private enum AccountKind { Cash, Bank, Wallet, Unknown }

    private static AccountKind KindOf(CashBox account) =>
        (account.AccountType ?? string.Empty).Trim().ToUpperInvariant() switch
        {
            "CASHBOX" or "CASH" => AccountKind.Cash,
            "BANKACCOUNT" or "BANK" => AccountKind.Bank,
            "DIGITALWALLET" or "WALLET" => AccountKind.Wallet,
            _ => AccountKind.Unknown
        };

    /// <summary>Whether an account of this type may receive money paid with this method.</summary>
    public static bool AccountAcceptsMethod(CashBox account, string canonicalMethod)
    {
        var kind = KindOf(account);
        return canonicalMethod switch
        {
            Cash => kind == AccountKind.Cash,
            Card or BankTransfer => kind == AccountKind.Bank,
            ZainCash => kind == AccountKind.Wallet,
            QiCard => kind is AccountKind.Bank or AccountKind.Wallet,
            _ => false
        };
    }

    /// <summary>The branch column that holds the account for this method.</summary>
    public static Guid? ConfiguredAccountId(Branch branch, string canonicalMethod) => canonicalMethod switch
    {
        Cash => branch.DefaultCashBoxId,
        Card => branch.CardAccountId,
        BankTransfer => branch.BankTransferAccountId,
        ZainCash => branch.ZainCashAccountId,
        QiCard => branch.QiCardAccountId,
        _ => null
    };
}

public interface IPaymentAccountResolver
{
    /// <summary>
    /// Normalizes the requested method and checks it is allowed for the tenant's country
    /// (read from the tenant record, never from a request header). COD is accepted only when
    /// <paramref name="allowCod"/> is true. Throws <see cref="PaymentAccountException"/>.
    /// </summary>
    Task<string> NormalizeAndAuthorizeAsync(string? rawMethod, Guid tenantId, bool allowCod, CancellationToken ct = default);

    /// <summary>
    /// Returns the treasury account configured on the branch for this method, locked with
    /// FOR UPDATE inside the caller's transaction. Never picks another account.
    /// Throws <see cref="PaymentAccountException"/> when none is configured or it is unusable.
    /// </summary>
    Task<CashBox> ResolveAndLockAsync(Guid tenantId, Guid branchId, string canonicalMethod, CancellationToken ct = default);

    /// <summary>
    /// Same checks as <see cref="ResolveAndLockAsync"/> without locking, so a sale can be
    /// rejected before it opens a shift, locks stock or writes anything.
    /// </summary>
    Task EnsureConfiguredAsync(Guid tenantId, Guid branchId, string canonicalMethod, CancellationToken ct = default);

    /// <summary>
    /// Checks that an account may be configured on a branch for a method: same tenant, active,
    /// same branch or tenant-wide, base currency, and an account type that fits the method.
    /// Throws <see cref="PaymentAccountException"/>.
    /// </summary>
    Task ValidateAccountForBranchAsync(Guid tenantId, Guid branchId, string canonicalMethod, Guid cashBoxId, CancellationToken ct = default);
}

public sealed class PaymentAccountResolver : IPaymentAccountResolver
{
    private readonly AppDbContext _context;

    public PaymentAccountResolver(AppDbContext context)
    {
        _context = context;
    }

    public async Task<string> NormalizeAndAuthorizeAsync(string? rawMethod, Guid tenantId, bool allowCod, CancellationToken ct = default)
    {
        var canonical = SalePaymentMethods.Normalize(rawMethod)
            ?? throw new PaymentAccountException("ERR_PAYMENT_METHOD_NOT_SUPPORTED", StatusCodes.Status400BadRequest);

        if (canonical == SalePaymentMethods.Cod)
        {
            return allowCod
                ? canonical
                : throw new PaymentAccountException("ERR_PAYMENT_METHOD_NOT_SUPPORTED", StatusCodes.Status400BadRequest);
        }

        var countryCode = await _context.Tenants
            .AsNoTracking()
            .Where(t => t.Id == tenantId)
            .Select(t => t.CountryCode)
            .FirstOrDefaultAsync(ct)
            ?? throw new PaymentAccountException("ERR_TENANT_REQUIRED", StatusCodes.Status401Unauthorized);

        if (!PaymentMethodsRegistry.IsMethodAllowedForCountry(canonical, countryCode))
        {
            throw new PaymentAccountException("ERR_PAYMENT_METHOD_NOT_SUPPORTED_IN_REGION", StatusCodes.Status400BadRequest);
        }

        return canonical;
    }

    public Task<CashBox> ResolveAndLockAsync(Guid tenantId, Guid branchId, string canonicalMethod, CancellationToken ct = default)
        => LoadConfiguredAccountAsync(tenantId, branchId, canonicalMethod, lockRow: true, ct);

    public Task EnsureConfiguredAsync(Guid tenantId, Guid branchId, string canonicalMethod, CancellationToken ct = default)
        => LoadConfiguredAccountAsync(tenantId, branchId, canonicalMethod, lockRow: false, ct);

    private async Task<CashBox> LoadConfiguredAccountAsync(Guid tenantId, Guid branchId, string canonicalMethod, bool lockRow, CancellationToken ct)
    {
        if (!SalePaymentMethods.TreasuryMethods.Contains(canonicalMethod))
        {
            throw new PaymentAccountException("ERR_PAYMENT_METHOD_NOT_SUPPORTED", StatusCodes.Status400BadRequest);
        }

        var branch = await _context.Branches
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == branchId && b.TenantId == tenantId, ct)
            ?? throw new PaymentAccountException("ERR_BRANCH_NOT_FOUND", StatusCodes.Status404NotFound);

        var accountId = SalePaymentMethods.ConfiguredAccountId(branch, canonicalMethod);
        if (!accountId.HasValue || accountId.Value == Guid.Empty)
        {
            throw new PaymentAccountException("ERR_PAYMENT_METHOD_ACCOUNT_NOT_CONFIGURED", StatusCodes.Status422UnprocessableEntity);
        }

        var account = lockRow
            ? await _context.CashBoxes
                .FromSqlInterpolated($@"SELECT * FROM cash_boxes WHERE id = {accountId.Value} AND tenant_id = {tenantId} FOR UPDATE")
                .FirstOrDefaultAsync(ct)
            : await _context.CashBoxes
                .AsNoTracking()
                .FirstOrDefaultAsync(cb => cb.Id == accountId.Value && cb.TenantId == tenantId, ct);

        if (account == null)
        {
            throw new PaymentAccountException("ERR_PAYMENT_METHOD_ACCOUNT_NOT_CONFIGURED", StatusCodes.Status422UnprocessableEntity);
        }

        await EnsureUsableAsync(account, tenantId, branchId, canonicalMethod, ct);
        return account;
    }

    public async Task ValidateAccountForBranchAsync(Guid tenantId, Guid branchId, string canonicalMethod, Guid cashBoxId, CancellationToken ct = default)
    {
        if (!SalePaymentMethods.TreasuryMethods.Contains(canonicalMethod))
        {
            throw new PaymentAccountException("ERR_PAYMENT_METHOD_NOT_SUPPORTED", StatusCodes.Status400BadRequest);
        }

        var account = await _context.CashBoxes
            .AsNoTracking()
            .FirstOrDefaultAsync(cb => cb.Id == cashBoxId && cb.TenantId == tenantId, ct)
            ?? throw new PaymentAccountException("ERR_PAYMENT_ACCOUNT_NOT_FOUND", StatusCodes.Status404NotFound);

        await EnsureUsableAsync(account, tenantId, branchId, canonicalMethod, ct);
    }

    private async Task EnsureUsableAsync(CashBox account, Guid tenantId, Guid branchId, string canonicalMethod, CancellationToken ct)
    {
        if (!account.IsActive)
        {
            throw new PaymentAccountException("ERR_PAYMENT_ACCOUNT_INACTIVE", StatusCodes.Status422UnprocessableEntity);
        }

        if (account.BranchId.HasValue && account.BranchId.Value != branchId)
        {
            throw new PaymentAccountException("ERR_PAYMENT_ACCOUNT_BRANCH_MISMATCH", StatusCodes.Status422UnprocessableEntity);
        }

        if (!SalePaymentMethods.AccountAcceptsMethod(account, canonicalMethod))
        {
            throw new PaymentAccountException("ERR_PAYMENT_ACCOUNT_TYPE_MISMATCH", StatusCodes.Status422UnprocessableEntity);
        }

        // Invoices carry no currency of their own: they are in the tenant's base currency.
        // Money in another currency must not be added 1:1 to an account in that currency.
        var baseCurrency = await _context.Tenants
            .AsNoTracking()
            .Where(t => t.Id == tenantId)
            .Select(t => t.Currency)
            .FirstOrDefaultAsync(ct);

        if (string.IsNullOrWhiteSpace(baseCurrency) ||
            !string.Equals(account.Currency?.Trim(), baseCurrency.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            throw new PaymentAccountException("ERR_PAYMENT_ACCOUNT_CURRENCY_MISMATCH", StatusCodes.Status422UnprocessableEntity);
        }
    }
}
