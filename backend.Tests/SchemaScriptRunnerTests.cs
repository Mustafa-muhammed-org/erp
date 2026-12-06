using System.Reflection;
using System.Text;
using ERP.Warehouse.Api.Data;
using Xunit;

namespace ERP.Warehouse.Tests;

public class SchemaScriptRunnerTests
{
    private static readonly Assembly ApiAssembly = typeof(SchemaScriptRunner).Assembly;

    private static string ReadEmbeddedScript(string resourcePath)
    {
        var fullName = "schema/" + resourcePath;
        using var stream = ApiAssembly.GetManifestResourceStream(fullName);
        Assert.NotNull(stream);
        using var reader = new StreamReader(stream!, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    [Fact]
    public void AllConfiguredStartupScripts_AreEmbeddedInAssembly()
    {
        foreach (var path in SchemaScriptRunner.BaselineScripts)
        {
            var sql = ReadEmbeddedScript(path);
            Assert.False(string.IsNullOrWhiteSpace(sql), $"Baseline script {path} must not be empty.");
        }

        foreach (var name in SchemaScriptRunner.OrderedScripts)
        {
            var sql = ReadEmbeddedScript("scripts/" + name);
            Assert.False(string.IsNullOrWhiteSpace(sql), $"Ordered script {name} must not be empty.");
        }
    }

    [Fact]
    public void StartupSchema_UsesTenantScopedLoyaltyMemberCodeInsteadOfObsoleteGlobalIndex()
    {
        Assert.DoesNotContain("14_loyalty_rewards_store_and_digital_wallet.sql", SchemaScriptRunner.OrderedScripts);
        Assert.Contains("70_loyalty_rewards_schema_tenant_scoped.sql", SchemaScriptRunner.OrderedScripts);

        var script70 = ReadEmbeddedScript("scripts/70_loyalty_rewards_schema_tenant_scoped.sql");
        Assert.DoesNotContain("CREATE UNIQUE INDEX IF NOT EXISTS uq_customers_loyalty_member_code", script70);
        Assert.Contains("DROP INDEX IF EXISTS uq_customers_loyalty_member_code", script70);
        Assert.Contains("CREATE UNIQUE INDEX IF NOT EXISTS uq_customers_tenant_loyalty_member_code", script70);

        var fullInit = ReadEmbeddedScript("render_full_init.sql");
        Assert.DoesNotContain("CREATE UNIQUE INDEX IF NOT EXISTS uq_customers_loyalty_member_code", fullInit);
        Assert.Contains("CREATE UNIQUE INDEX IF NOT EXISTS uq_customers_tenant_loyalty_member_code", fullInit);
    }

    [Fact]
    public void StartupSchema_UsesPaymentMethodExpansionWithCodBeforeUnifiedDelivery()
    {
        Assert.DoesNotContain("39_expand_sales_invoice_payment_methods.sql", SchemaScriptRunner.OrderedScripts);
        Assert.Contains("71_expand_sales_invoice_payment_methods_with_cod.sql", SchemaScriptRunner.OrderedScripts);

        var script71 = ReadEmbeddedScript("scripts/71_expand_sales_invoice_payment_methods_with_cod.sql");
        Assert.Contains("'COD'", script71);
        Assert.Contains("'CASH'", script71);
        Assert.Contains("'DIGITAL_WALLET'", script71);
    }

    [Fact]
    public void StartupSchema_IncludesRepairWorkshopWithImmutabilityTriggers()
    {
        Assert.Contains("72_repair_maintenance_module.sql", SchemaScriptRunner.OrderedScripts);
        var script72 = ReadEmbeddedScript("scripts/72_repair_maintenance_module.sql");
        Assert.Contains("CREATE TABLE IF NOT EXISTS repair_tickets", script72);
        Assert.Contains("CREATE TABLE IF NOT EXISTS repair_ticket_parts", script72);
        Assert.Contains("fn_prevent_repair_part_mutation", script72);
        Assert.Contains("fn_prevent_delivered_repair_ticket_mutation", script72);
    }
}
