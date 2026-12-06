using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Npgsql;

namespace ERP.Warehouse.Api.Data;

/// <summary>
/// The single way the API applies its database schema at startup.
///
/// The SQL files in <c>database/</c> are embedded into this assembly at build time
/// (see the csproj), so a deployment cannot run without them.
///
/// 1. Empty database (no <c>warehouses</c> table): <see cref="BaselineScripts"/> run in one
///    transaction, so a failed first boot leaves the database empty rather than half built.
/// 2. Every script in <see cref="OrderedScripts"/> that is not yet recorded in
///    <c>schema_scripts_applied</c> runs in its own transaction together with its journal row,
///    so a script is either fully applied and recorded, or not applied at all.
///
/// Any failure throws <see cref="SchemaScriptException"/>: the API must not start on an
/// incomplete schema. A script that was already applied must never be edited; its checksum is
/// verified at every startup. Schema changes go into a new numbered script appended to
/// <see cref="OrderedScripts"/>.
/// </summary>
public static class SchemaScriptRunner
{
    public const string JournalTable = "schema_scripts_applied";

    // Serializes concurrent API instances that start against the same database.
    private const long AdvisoryLockKey = 7_349_216_550_118_204_011;
    private const int CommandTimeoutSeconds = 300;
    private const string ResourcePrefix = "schema/";

    /// <summary>Only for an empty database. Never journaled and never run again.</summary>
    public static readonly IReadOnlyList<string> BaselineScripts = new[]
    {
        "scripts/01_extensions.sql",
        "scripts/02_create_tables.sql",
        "scripts/03_triggers_and_rules.sql",
        "scripts/04_purchase_bills_fifo_and_supplier_ledgers.sql",
        "scripts/05_tenant_scoped_identity.sql",
        "scripts/06_saas_platform_isolation.sql",
        "scripts/07_public_self_service_onboarding.sql",
        "scripts/08_strict_multi_tenant_isolation_rls.sql",
        "scripts/09_granular_permissions_matrix.sql",
        "scripts/10_multi_tier_dispense_warehouse_queue.sql",
        "scripts/11_multi_tenant_presets_and_feature_flags.sql",
        "scripts/12_missing_core_business_modules.sql",
        "render_full_init.sql",
    };

    /// <summary>
    /// Applied once per database, in this order. Append new scripts at the end.
    /// Not listed on purpose: 14 (recreated global uq_customers_loyalty_member_code which collides across tenants after 45 and rewrote rows; its schema part is 70),
    /// 17 (deletes expense categories; its schema part is 68),
    /// 23 (covered by 63), 39 (narrowed sales_invoices_payment_method_check without 'COD' added by 57; its schema part is 71),
    /// 51 (moved stock without stock movements; its schema part is 58).
    /// </summary>
    public static readonly IReadOnlyList<string> OrderedScripts = new[]
    {
        "24_entity_model_alignment.sql",
        "62_startup_existing_db_reconciliation.sql",
        "13_profit_based_customer_loyalty.sql",
        "70_loyalty_rewards_schema_tenant_scoped.sql",
        "15_partners_and_profit_distribution.sql",
        "16_recurring_operating_expenses.sql",
        "18_recurring_budget_cap_and_treasury_ledger.sql",
        "19_serial_warranty_lifecycle.sql",
        "20_purchase_treasury_and_supplier_payments.sql",
        "22_warehouse_shelves.sql",
        "25_shelf_zone_and_status.sql",
        "26_warehouse_floor_plan.sql",
        "27_warehouse_floor_layout_dimensions.sql",
        "21_treasury_vouchers_and_accounts.sql",
        "28_treasury_account_details.sql",
        "29_purchase_stock_schema_alignment.sql",
        "30_cashier_shifts_and_automation.sql",
        "31_plan_entitlements_and_ui_visibility.sql",
        "32_superadmin_platform_billing_and_plans.sql",
        "33_vouchers_customer_supplier_ledger.sql",
        "34_tenant_scoped_unique_indexes.sql",
        "35_zero_trust_support_and_reset.sql",
        "36_white_label_loyalty_pwa.sql",
        "37_loyalty_pin_security.sql",
        "38_loyalty_push_subscriptions.sql",
        "71_expand_sales_invoice_payment_methods_with_cod.sql",
        "40_installment_loyalty_and_returns.sql",
        "41_tenant_scoped_customers_code.sql",
        "42_tenant_tax_settings.sql",
        "43_loyalty_rewards_catalog_toggle.sql",
        "44_defective_items_quarantine.sql",
        "45_tenant_sequences.sql",
        "46_user_refresh_tokens.sql",
        "47_security_stamp_revocation.sql",
        "48_otp_verifications.sql",
        "49_multi_branch_architecture.sql",
        "50_internal_store_stock_and_warehouse_links.sql",
        "58_warehouse_location_type_schema.sql",
        "52_categories_default_protection.sql",
        "53_staff_warehouse_scope_and_prep_slip.sql",
        "54_stock_count_drafts.sql",
        "55_dispatch_and_goods_receipt.sql",
        "56_opening_balances.sql",
        "57_unified_delivery_system.sql",
        "59_branch_payment_accounts.sql",
        "58_warehouse_fulfillment_returns.sql",
        "60_batch_and_expiry_tracking.sql",
        // 68 before 61: 61 adds a CHECK on expense_categories.monthly_budget_cap, which 68 creates on a fresh database.
        "68_expense_category_schema.sql",
        "61_operating_expenses_profitability_engine.sql",
        "63_platform_billing_and_audit_logs.sql",
        "64_reset_aware_immutability_triggers.sql",
        "65_refresh_tokens_and_otp.sql",
        "66_multi_branch_schema_and_backfill.sql",
        "67_internal_store_and_branch_warehouse_links.sql",
        "60_rma_invoice_item_link.sql",
        "69_purchase_bills_tenant_bill_number.sql",
        "72_repair_maintenance_module.sql",
        "73_installment_contracts_tenant_contract_number.sql",
        "74_treasury_transactions_cashier_shift.sql",
    };

    public static void Apply(string connectionString, ILogger logger)
    {
        // Read every file first: a missing or unreadable script stops startup before anything runs.
        var baseline = BaselineScripts.Select(LoadEmbedded).ToList();
        var ordered = OrderedScripts.Select(name => LoadEmbedded("scripts/" + name)).ToList();

        using var conn = new NpgsqlConnection(connectionString);
        conn.Open();

        ApplyBaselineIfEmpty(conn, baseline, logger);
        EnsureJournal(conn);

        var recorded = ReadJournal(conn);
        foreach (var script in ordered)
        {
            if (recorded.TryGetValue(script.Name, out var checksum) && checksum != script.Checksum)
            {
                throw new SchemaScriptException(script.Name,
                    $"Schema script {script.Name} was changed after it was applied to this database " +
                    $"(recorded checksum {checksum}, current file {script.Checksum}). Applied scripts must not be edited; " +
                    "add a new numbered script instead.");
            }
        }

        var appliedNow = 0;
        foreach (var script in ordered)
        {
            if (recorded.ContainsKey(script.Name)) continue;
            if (ApplyOne(conn, script, logger)) appliedNow++;
        }

        logger.LogInformation(
            "Schema scripts: {Applied} applied now, {Total} recorded in {Journal}.",
            appliedNow, ReadJournal(conn).Count, JournalTable);
    }

    private static void ApplyBaselineIfEmpty(NpgsqlConnection conn, IReadOnlyList<SqlScript> baseline, ILogger logger)
    {
        using var tx = conn.BeginTransaction();
        LockForTransaction(conn, tx);
        if (TableExists(conn, tx, "warehouses"))
        {
            tx.Commit();
            return;
        }

        logger.LogInformation("Empty database: applying the baseline schema ({Count} files) in one transaction.", baseline.Count);
        foreach (var script in baseline)
        {
            Run(conn, tx, script);
        }
        tx.Commit();
        logger.LogInformation("Baseline schema applied.");
    }

    private static void EnsureJournal(NpgsqlConnection conn)
    {
        using var tx = conn.BeginTransaction();
        LockForTransaction(conn, tx);
        using var cmd = new NpgsqlCommand($@"
            CREATE TABLE IF NOT EXISTS {JournalTable} (
                script_name varchar(200) PRIMARY KEY,
                checksum_sha256 char(64) NOT NULL,
                applied_at_utc timestamptz NOT NULL DEFAULT now(),
                duration_ms integer NOT NULL CHECK (duration_ms >= 0)
            );", conn, tx);
        cmd.ExecuteNonQuery();
        tx.Commit();
    }

    /// <returns>true when this call applied the script, false when another instance already had.</returns>
    private static bool ApplyOne(NpgsqlConnection conn, SqlScript script, ILogger logger)
    {
        using var tx = conn.BeginTransaction();
        LockForTransaction(conn, tx);

        using (var check = new NpgsqlCommand($"SELECT checksum_sha256 FROM {JournalTable} WHERE script_name = @name", conn, tx))
        {
            check.Parameters.AddWithValue("name", script.Name);
            var existing = check.ExecuteScalar() as string;
            if (existing != null)
            {
                if (existing != script.Checksum)
                {
                    throw new SchemaScriptException(script.Name,
                        $"Schema script {script.Name} was recorded by another instance with checksum {existing}, " +
                        $"but this build has {script.Checksum}.");
                }
                tx.Commit();
                return false;
            }
        }

        var watch = Stopwatch.StartNew();
        Run(conn, tx, script);
        watch.Stop();

        using (var record = new NpgsqlCommand(
            $"INSERT INTO {JournalTable} (script_name, checksum_sha256, applied_at_utc, duration_ms) VALUES (@name, @checksum, now(), @ms)",
            conn, tx))
        {
            record.Parameters.AddWithValue("name", script.Name);
            record.Parameters.AddWithValue("checksum", script.Checksum);
            record.Parameters.AddWithValue("ms", (int)watch.ElapsedMilliseconds);
            record.ExecuteNonQuery();
        }

        tx.Commit();
        logger.LogInformation("Applied schema script {Script} in {Ms} ms.", script.Name, watch.ElapsedMilliseconds);
        return true;
    }

    private static void Run(NpgsqlConnection conn, NpgsqlTransaction tx, SqlScript script)
    {
        try
        {
            // Npgsql command text, not EF's ExecuteSqlRaw: EF treats '{' and '}' as format placeholders.
            using var cmd = new NpgsqlCommand(script.Sql, conn, tx) { CommandTimeout = CommandTimeoutSeconds };
            cmd.ExecuteNonQuery();
        }
        catch (Exception ex)
        {
            throw new SchemaScriptException(script.Name, $"Schema script {script.Name} failed: {ex.Message}", ex);
        }
    }

    private static void LockForTransaction(NpgsqlConnection conn, NpgsqlTransaction tx)
    {
        using var cmd = new NpgsqlCommand("SELECT pg_advisory_xact_lock(@key)", conn, tx);
        cmd.Parameters.AddWithValue("key", AdvisoryLockKey);
        cmd.ExecuteNonQuery();
    }

    private static bool TableExists(NpgsqlConnection conn, NpgsqlTransaction tx, string table)
    {
        using var cmd = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = @table)",
            conn, tx);
        cmd.Parameters.AddWithValue("table", table);
        return cmd.ExecuteScalar() is true;
    }

    private static Dictionary<string, string> ReadJournal(NpgsqlConnection conn)
    {
        var rows = new Dictionary<string, string>(StringComparer.Ordinal);
        using var cmd = new NpgsqlCommand($"SELECT script_name, checksum_sha256 FROM {JournalTable}", conn);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            rows[reader.GetString(0)] = reader.GetString(1);
        }
        return rows;
    }

    private static SqlScript LoadEmbedded(string relativePath)
    {
        var resource = ResourcePrefix + relativePath;
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
            ?? throw new SchemaScriptException(relativePath,
                $"Schema script {relativePath} is not embedded in the API assembly (resource '{resource}').");
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        // Line endings depend on the git checkout; normalize so the checksum is the same everywhere.
        var sql = reader.ReadToEnd().Replace("\r\n", "\n");
        var checksum = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sql))).ToLowerInvariant();
        return new SqlScript(Path.GetFileName(relativePath), sql, checksum);
    }

    private sealed record SqlScript(string Name, string Sql, string Checksum);
}

public sealed class SchemaScriptException : Exception
{
    public string ScriptName { get; }

    public SchemaScriptException(string scriptName, string message, Exception? inner = null)
        : base(message, inner)
    {
        ScriptName = scriptName;
    }
}
