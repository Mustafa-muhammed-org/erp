using System.Reflection;
using System.Text.Json;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Controllers;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace ERP.Warehouse.Tests;

public class TenantResetTests
{
    private sealed class StubTenantProvider : ITenantProvider
    {
        public Guid? CurrentTenantId { get; private set; } = Guid.NewGuid();
        public string? CurrentTenantSlug { get; private set; } = "test-tenant";
        public bool IsPlatformSuperAdmin => false;

        public void SetCurrentTenant(Guid tenantId, string? tenantSlug = null)
        {
            CurrentTenantId = tenantId;
            if (!string.IsNullOrWhiteSpace(tenantSlug)) CurrentTenantSlug = tenantSlug;
        }
    }

    private static string ResolveRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "backend", "ERP.Warehouse.Api.csproj")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        throw new InvalidOperationException("Repository root not found from test base directory.");
    }

    [Fact]
    public void EfModel_DeliveryAndCodForeignKeys_PreserveRestrictAndTenantIsolation()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=localhost;Database=erp_model_check;Username=postgres;Password=postgres")
            .Options;

        using var context = new AppDbContext(options, new StubTenantProvider());

        Assert.True(typeof(ITenantEntity).IsAssignableFrom(typeof(DeliveryShipment)));
        Assert.True(typeof(ITenantEntity).IsAssignableFrom(typeof(DeliveryShipmentItem)));
        Assert.True(typeof(ITenantEntity).IsAssignableFrom(typeof(DeliveryStatusLog)));
        Assert.True(typeof(ITenantEntity).IsAssignableFrom(typeof(DeliverySyncOutbox)));
        Assert.True(typeof(ITenantEntity).IsAssignableFrom(typeof(DriverCodSettlement)));

        var shipmentEntity = context.Model.FindEntityType(typeof(DeliveryShipment));
        Assert.NotNull(shipmentEntity);

        var salesInvoiceFk = shipmentEntity!.GetForeignKeys()
            .Single(fk => fk.PrincipalEntityType.ClrType == typeof(SalesInvoice));
        Assert.Equal(DeleteBehavior.Restrict, salesInvoiceFk.DeleteBehavior);

        var settlementFk = shipmentEntity.GetForeignKeys()
            .Single(fk => fk.PrincipalEntityType.ClrType == typeof(DriverCodSettlement));
        Assert.Equal(DeleteBehavior.Restrict, settlementFk.DeleteBehavior);

        var driverSettlementEntity = context.Model.FindEntityType(typeof(DriverCodSettlement));
        Assert.NotNull(driverSettlementEntity);
        var treasuryFk = driverSettlementEntity!.GetForeignKeys()
            .Single(fk => fk.PrincipalEntityType.ClrType == typeof(TreasuryTransaction));
        Assert.Equal(DeleteBehavior.Restrict, treasuryFk.DeleteBehavior);

        var itemEntity = context.Model.FindEntityType(typeof(DeliveryShipmentItem));
        Assert.Equal(DeleteBehavior.Restrict, itemEntity!.GetForeignKeys()
            .Single(fk => fk.PrincipalEntityType.ClrType == typeof(DeliveryShipment)).DeleteBehavior);

        var logEntity = context.Model.FindEntityType(typeof(DeliveryStatusLog));
        Assert.Equal(DeleteBehavior.Restrict, logEntity!.GetForeignKeys()
            .Single(fk => fk.PrincipalEntityType.ClrType == typeof(DeliveryShipment)).DeleteBehavior);

        var outboxEntity = context.Model.FindEntityType(typeof(DeliverySyncOutbox));
        Assert.Equal(DeleteBehavior.Restrict, outboxEntity!.GetForeignKeys()
            .Single(fk => fk.PrincipalEntityType.ClrType == typeof(DeliveryShipment)).DeleteBehavior);
    }

    [Fact]
    public void MapResetFailure_MapsRestrictAndImmutabilityCodesWithoutRawDbDetailLeak()
    {
        var restrictEx = new PostgresException(
            messageText: "update or delete on table \"sales_invoices\" violates foreign key constraint \"delivery_shipments_sales_invoice_id_fkey\"",
            severity: "ERROR",
            invariantSeverity: "ERROR",
            sqlState: PostgresErrorCodes.RestrictViolation,
            tableName: "delivery_shipments",
            constraintName: "delivery_shipments_sales_invoice_id_fkey");

        var (restrictCode, restrictMeta) = TenantResetService.MapResetFailure("delete_sales_invoices", restrictEx);
        Assert.Equal("ERR_RESET_DEPENDENCY_CONFLICT", restrictCode);
        Assert.Equal("delete_sales_invoices", restrictMeta["step"]);
        Assert.Equal("23001", restrictMeta["sqlState"]);
        Assert.Equal("delivery_shipments", restrictMeta["table"]);
        Assert.Equal("delivery_shipments_sales_invoice_id_fkey", restrictMeta["constraint"]);
        Assert.False(restrictMeta.ContainsKey("detail"));

        var fkEx = new PostgresException(
            messageText: "fk violation",
            severity: "ERROR",
            invariantSeverity: "ERROR",
            sqlState: PostgresErrorCodes.ForeignKeyViolation,
            tableName: "delivery_shipments",
            constraintName: "delivery_shipments_sales_invoice_id_fkey");
        var (fkCode, _) = TenantResetService.MapResetFailure("delete_sales_invoices", fkEx);
        Assert.Equal("ERR_RESET_DEPENDENCY_CONFLICT", fkCode);

        var immutabilityEx = new PostgresException(
            messageText: "ERR_LEDGER_IMMUTABLE",
            severity: "ERROR",
            invariantSeverity: "ERROR",
            sqlState: PostgresErrorCodes.RaiseException);
        var (immutCode, immutMeta) = TenantResetService.MapResetFailure("delete_treasury_transactions", immutabilityEx);
        Assert.Equal("ERR_RESET_IMMUTABILITY_BLOCKED", immutCode);
        Assert.Equal("P0001", immutMeta["sqlState"]);
        Assert.False(immutMeta.ContainsKey("detail"));

        var genericEx = new InvalidOperationException("internal error detail should stay in server logs");
        var (genericCode, genericMeta) = TenantResetService.MapResetFailure("commit_transaction", genericEx);
        Assert.Equal("ERR_TENANT_RESET_FAILED", genericCode);
        Assert.Equal(nameof(InvalidOperationException), genericMeta["sqlState"]);
        Assert.False(genericMeta.ContainsKey("detail"));
    }

    [Fact]
    public void SelectiveReset_DeletesDeliveryHierarchyBeforeSalesInvoicesAndWithinResetTransaction()
    {
        var servicePath = Path.Combine(ResolveRepoRoot(), "backend", "Services", "TenantResetService.cs");
        var source = File.ReadAllText(servicePath);

        int idxTx = source.IndexOf("erp.internal_system_reset", StringComparison.Ordinal);
        int idxOutbox = source.IndexOf("\"delete_delivery_sync_outbox\"", StringComparison.Ordinal);
        int idxLogs = source.IndexOf("\"delete_delivery_status_logs\"", StringComparison.Ordinal);
        int idxItems = source.IndexOf("\"delete_delivery_shipment_items\"", StringComparison.Ordinal);
        int idxShipments = source.IndexOf("\"delete_delivery_shipments\"", StringComparison.Ordinal);
        int idxInvoices = source.IndexOf("\"delete_sales_invoices\"", StringComparison.Ordinal);
        int idxUnlinkSettlements = source.IndexOf("\"unlink_driver_cod_settlements_from_treasury\"", StringComparison.Ordinal);
        int idxDeleteSettlements = source.IndexOf("\"delete_driver_cod_settlements\"", StringComparison.Ordinal);
        int idxTreasury = source.IndexOf("\"delete_treasury_transactions\"", StringComparison.Ordinal);
        int idxAudit = source.IndexOf("\"TENANT_SELECTIVE_RESET\"", StringComparison.Ordinal);
        int idxCommit = source.IndexOf("await transaction.CommitAsync(ct)", StringComparison.Ordinal);

        Assert.True(idxTx > 0);
        Assert.True(idxTx < idxOutbox);
        Assert.True(idxOutbox < idxLogs);
        Assert.True(idxLogs < idxItems);
        Assert.True(idxItems < idxShipments);
        Assert.True(idxShipments < idxInvoices);
        Assert.True(idxUnlinkSettlements > idxInvoices && idxUnlinkSettlements < idxDeleteSettlements);
        Assert.True(idxDeleteSettlements < idxTreasury);
        Assert.True(idxTreasury < idxAudit);
        Assert.True(idxAudit < idxCommit);
    }

    [Fact]
    public void ResetController_EnforcesSuperAdminAndSettingsManagePermission()
    {
        var controllerType = typeof(TenantResetController);
        var authorize = controllerType.GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(authorize);
        Assert.Equal("SuperAdmin", authorize!.Roles);

        var method = controllerType.GetMethod(nameof(TenantResetController.ResetData));
        Assert.NotNull(method);
        var perm = method!.GetCustomAttribute<HasPermissionAttribute>();
        Assert.NotNull(perm);
        Assert.Equal(Permissions.System.SettingsManage, perm!.Permission);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("ar")]
    public void ErrorLocales_ContainAllSelectiveResetSystemCodes(string locale)
    {
        var path = Path.Combine(ResolveRepoRoot(), "web-dashboard", "src", "locales", locale, "errors.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var systemErrors = doc.RootElement.GetProperty("ERR").GetProperty("SYSTEM");

        Assert.False(string.IsNullOrWhiteSpace(systemErrors.GetProperty("ERR_RESET_SELECTION_EMPTY").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(systemErrors.GetProperty("ERR_INVALID_PASSWORD").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(systemErrors.GetProperty("ERR_FORBIDDEN_ACTION").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(systemErrors.GetProperty("ERR_RESET_DEPENDENCY_CONFLICT").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(systemErrors.GetProperty("ERR_RESET_IMMUTABILITY_BLOCKED").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(systemErrors.GetProperty("ERR_TENANT_RESET_FAILED").GetString()));
    }
}
