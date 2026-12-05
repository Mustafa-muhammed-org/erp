using System.Reflection;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Controllers;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ERP.Warehouse.Tests;

public class PartnerTreasuryTests
{
    private sealed class FixedTenantProvider : ITenantProvider
    {
        public Guid? CurrentTenantId { get; private set; } = Guid.NewGuid();
        public string? CurrentTenantSlug { get; private set; } = "test-tenant";
        public bool IsPlatformSuperAdmin => false;

        public void SetCurrentTenant(Guid tenantId, string? tenantSlug = null)
        {
            CurrentTenantId = tenantId;
            CurrentTenantSlug = tenantSlug;
        }
    }

    // Port 1 has no database: if validation let the request reach the database, the call would
    // fail with a connection error instead of the expected domain error.
    private static AppDbContext UnreachableDb(ITenantProvider tenantProvider) =>
        new(new DbContextOptionsBuilder<AppDbContext>()
                .UseNpgsql("Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=1")
                .Options,
            tenantProvider);

    [Theory]
    [InlineData(PartnerTransactionTypes.Withdrawal, null)]
    [InlineData(PartnerTransactionTypes.ProfitPayout, null)]
    [InlineData(PartnerTransactionTypes.CapitalInjection, "00000000-0000-0000-0000-000000000000")]
    public async Task RecordTransaction_WithTreasury_RequiresAnExplicitCashBox(string txType, string? cashBoxId)
    {
        var tenantProvider = new FixedTenantProvider();
        await using var db = UnreachableDb(tenantProvider);
        var service = new PartnersService(db, tenantProvider, sequenceGenerator: null!, branchContext: null!);

        var ex = await Assert.ThrowsAsync<PartnerDomainException>(() => service.RecordTransactionAsync(
            Guid.NewGuid(),
            new RecordPartnerTransactionRequestDto
            {
                TransactionType = txType,
                Amount = 1000m,
                DeductFromTreasury = true,
                CashBoxId = cashBoxId is null ? null : Guid.Parse(cashBoxId)
            },
            "tester"));

        Assert.Equal("ERR_TREASURY_ACCOUNT_REQUIRED", ex.ErrorCode);
        Assert.Equal(400, ex.StatusCode);
    }

    [Theory]
    [InlineData(typeof(ExpensesController), nameof(ExpensesController.VoidVoucher), Permissions.Treasury.ExpensesApprove)]
    [InlineData(typeof(FinanceController), nameof(FinanceController.GetTreasuryAccounts), Permissions.Treasury.AccountsView)]
    public void TreasuryEndpoints_DeclareTheirPermission(Type controller, string action, string permission)
    {
        var method = controller.GetMethod(action, BindingFlags.Public | BindingFlags.Instance)
            ?? throw new InvalidOperationException($"{controller.Name}.{action} not found");

        var declared = method.GetCustomAttributes<HasPermissionAttribute>().Select(a => a.Permission).ToList();

        Assert.Contains(permission, declared);
    }
}
