using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.RegularExpressions;
using ERP.Warehouse.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace ERP.Warehouse.Api.Services;

public enum SequenceEntityType
{
    Product = 0,
    Invoice = 1,
    SalesReturn = 2,
    Customer = 3,
    LoyaltyCard = 4,
    ReceiptVoucher = 5,
    PaymentVoucher = 6,
    Warehouse = 7,
    Branch = 8,
    StockTransfer = 9,
    StockCount = 10,
    GoodsReceipt = 11,
    OpeningBalance = 12,
    DeliveryShipment = 13,
    DriverSettlement = 14,
    BatchLot = 15,
    PurchaseBill = 16,
    RepairTicket = 17,
    PurchaseReturn = 18,
    InstallmentContract = 19
}

public interface ITenantSequenceGenerator
{
    Task<string> NextCodeAsync(Guid tenantId, SequenceEntityType type, CancellationToken ct = default);
    Task<IReadOnlyList<string>> NextCodesAsync(Guid tenantId, SequenceEntityType type, int count, CancellationToken ct = default);
    Task<string> PeekNextCodeAsync(Guid tenantId, SequenceEntityType type, CancellationToken ct = default);
    Task<Dictionary<string, string>> PeekAllNextCodesAsync(Guid tenantId, CancellationToken ct = default);
}

public sealed class TenantSequenceGenerator : ITenantSequenceGenerator
{
    private sealed record SequenceMetadata(
        string EntityKey,
        string Prefix,
        long DefaultInitialLastNumber,
        int PaddingLength);

    private static readonly IReadOnlyDictionary<SequenceEntityType, SequenceMetadata> Registry =
        new Dictionary<SequenceEntityType, SequenceMetadata>
        {
            [SequenceEntityType.Product] = new("Product", "PRD-", 1000, 4),
            [SequenceEntityType.Invoice] = new("Invoice", "INV-", 1000, 4),
            [SequenceEntityType.SalesReturn] = new("SalesReturn", "RTN-", 1000, 4),
            [SequenceEntityType.Customer] = new("Customer", "CUS-", 1000, 4),
            [SequenceEntityType.LoyaltyCard] = new("LoyaltyCard", "LOY-", 1000, 4),
            [SequenceEntityType.ReceiptVoucher] = new("ReceiptVoucher", "REC-", 1000, 4),
            [SequenceEntityType.PaymentVoucher] = new("PaymentVoucher", "PAY-", 1000, 4),
            [SequenceEntityType.Warehouse] = new("Warehouse", "WH-", 0, 2),
            [SequenceEntityType.Branch] = new("Branch", "BR-", 0, 2),
            [SequenceEntityType.StockTransfer] = new("StockTransfer", "TRF-", 1000, 4),
            [SequenceEntityType.StockCount] = new("StockCount", "CNT-", 1000, 4),
            [SequenceEntityType.GoodsReceipt] = new("GoodsReceipt", "GRN-", 1000, 4),
            [SequenceEntityType.OpeningBalance] = new("OpeningBalance", "OB-", 1000, 4),
            [SequenceEntityType.DeliveryShipment] = new("DeliveryShipment", "DLV-", 1000, 4),
            [SequenceEntityType.DriverSettlement] = new("DriverSettlement", "STL-", 1000, 4),
            [SequenceEntityType.BatchLot] = new("BatchLot", "LOT-", 1000, 4),
            [SequenceEntityType.PurchaseBill] = new("PurchaseBill", "PUR-", 1000, 4),
            [SequenceEntityType.RepairTicket] = new("RepairTicket", "REP-", 1000, 4),
            [SequenceEntityType.PurchaseReturn] = new("PurchaseReturn", "PRT-", 1000, 4),
            [SequenceEntityType.InstallmentContract] = new("InstallmentContract", "INS-", 1000, 4)
        };

    private readonly AppDbContext _context;

    public TenantSequenceGenerator(AppDbContext context)
    {
        _context = context;
    }

    public async Task<string> NextCodeAsync(Guid tenantId, SequenceEntityType type, CancellationToken ct = default)
    {
        var codes = await NextCodesAsync(tenantId, type, 1, ct);
        return codes[0];
    }

    public async Task<IReadOnlyList<string>> NextCodesAsync(
        Guid tenantId,
        SequenceEntityType type,
        int count,
        CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty)
        {
            throw new InvalidOperationException("ERR_TENANT_REQUIRED");
        }

        if (count <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(count), "ERR_INVALID_SEQUENCE_COUNT");
        }

        if (!Registry.TryGetValue(type, out var meta))
        {
            throw new ArgumentOutOfRangeException(nameof(type), "ERR_INVALID_SEQUENCE_TYPE");
        }

        var hasAmbientTx = _context.Database.CurrentTransaction != null;
        IDbContextTransaction? ownedTx = null;
        if (!hasAmbientTx)
        {
            ownedTx = await _context.Database.BeginTransactionAsync(ct);
        }

        try
        {
            var conn = _context.Database.GetDbConnection();
            if (conn.State != ConnectionState.Open)
            {
                await conn.OpenAsync(ct);
            }

            var dbTx = _context.Database.CurrentTransaction?.GetDbTransaction();

            // 1. Acquire atomic row lock if sequence row already exists for (tenant_id, entity_key)
            (long CurrentLastNumber, string Prefix, int PaddingLength)? lockedRow =
                await LockSequenceRowAsync(conn, dbTx, tenantId, meta.EntityKey, ct);

            // 2. If missing, seed lazily using max existing suffix (safe under concurrency) and lock
            if (lockedRow == null)
            {
                var initialSeed = await ComputeInitialSeedAsync(tenantId, type, meta, ct);
                await EnsureSequenceRowAsync(conn, dbTx, tenantId, meta, initialSeed, ct);
                lockedRow = await LockSequenceRowAsync(conn, dbTx, tenantId, meta.EntityKey, ct);
            }

            if (lockedRow == null)
            {
                throw new InvalidOperationException("ERR_SEQUENCE_GENERATION_FAILED");
            }

            // 3. Increment atomically inside the locked transaction
            var startNumber = lockedRow.Value.CurrentLastNumber + 1;
            var newLastNumber = lockedRow.Value.CurrentLastNumber + count;

            await UpdateSequenceLastNumberAsync(conn, dbTx, tenantId, meta.EntityKey, newLastNumber, ct);

            if (ownedTx != null)
            {
                await ownedTx.CommitAsync(ct);
            }

            var effectivePrefix = string.IsNullOrEmpty(lockedRow.Value.Prefix)
                ? meta.Prefix
                : lockedRow.Value.Prefix;
            var effectivePadding = lockedRow.Value.PaddingLength > 0
                ? lockedRow.Value.PaddingLength
                : meta.PaddingLength;

            var generated = new List<string>(count);
            for (long n = startNumber; n <= newLastNumber; n++)
            {
                generated.Add(FormatCode(effectivePrefix, n, effectivePadding));
            }
            return generated;
        }
        catch
        {
            if (ownedTx != null)
            {
                await ownedTx.RollbackAsync(ct);
            }
            throw;
        }
        finally
        {
            if (ownedTx != null)
            {
                await ownedTx.DisposeAsync();
            }
        }
    }

    public async Task<string> PeekNextCodeAsync(Guid tenantId, SequenceEntityType type, CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty)
        {
            throw new InvalidOperationException("ERR_TENANT_REQUIRED");
        }

        if (!Registry.TryGetValue(type, out var meta))
        {
            throw new ArgumentOutOfRangeException(nameof(type), "ERR_INVALID_SEQUENCE_TYPE");
        }

        var existing = await _context.TenantSequences
            .AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.EntityKey == meta.EntityKey)
            .Select(s => new { s.LastNumber, s.Prefix, s.PaddingLength })
            .FirstOrDefaultAsync(ct);

        if (existing != null)
        {
            var effectivePrefix = string.IsNullOrEmpty(existing.Prefix) ? meta.Prefix : existing.Prefix;
            var effectivePadding = existing.PaddingLength > 0 ? existing.PaddingLength : meta.PaddingLength;
            return FormatCode(effectivePrefix, existing.LastNumber + 1, effectivePadding);
        }

        var seed = await ComputeInitialSeedAsync(tenantId, type, meta, ct);
        return FormatCode(meta.Prefix, seed + 1, meta.PaddingLength);
    }

    public async Task<Dictionary<string, string>> PeekAllNextCodesAsync(Guid tenantId, CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty)
        {
            throw new InvalidOperationException("ERR_TENANT_REQUIRED");
        }

        var rows = await _context.TenantSequences
            .AsNoTracking()
            .Where(s => s.TenantId == tenantId)
            .ToDictionaryAsync(s => s.EntityKey, StringComparer.Ordinal, ct);

        var result = new Dictionary<string, string>(Registry.Count, StringComparer.Ordinal);
        foreach (var (type, meta) in Registry)
        {
            if (rows.TryGetValue(meta.EntityKey, out var row))
            {
                var prefix = string.IsNullOrEmpty(row.Prefix) ? meta.Prefix : row.Prefix;
                var padding = row.PaddingLength > 0 ? row.PaddingLength : meta.PaddingLength;
                result[meta.EntityKey] = FormatCode(prefix, row.LastNumber + 1, padding);
            }
            else
            {
                var seed = await ComputeInitialSeedAsync(tenantId, type, meta, ct);
                result[meta.EntityKey] = FormatCode(meta.Prefix, seed + 1, meta.PaddingLength);
            }
        }

        return result;
    }

    public static string FormatCode(string prefix, long number, int paddingLength)
    {
        var fmt = "D" + paddingLength.ToString(CultureInfo.InvariantCulture);
        return string.Concat(prefix, number.ToString(fmt, CultureInfo.InvariantCulture));
    }

    private static async Task<(long CurrentLastNumber, string Prefix, int PaddingLength)?> LockSequenceRowAsync(
        DbConnection conn,
        DbTransaction? dbTx,
        Guid tenantId,
        string entityKey,
        CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = dbTx;
        cmd.CommandText = @"
            SELECT last_number, prefix, padding_length
            FROM tenant_sequences
            WHERE tenant_id = @tenantId AND entity_key = @entityKey
            FOR UPDATE";
        cmd.Parameters.Add(new NpgsqlParameter("@tenantId", tenantId));
        cmd.Parameters.Add(new NpgsqlParameter("@entityKey", entityKey));

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
        {
            return null;
        }

        var lastNumber = reader.GetInt64(0);
        var prefix = reader.GetString(1);
        var padding = reader.GetInt32(2);
        return (lastNumber, prefix, padding);
    }

    private static async Task EnsureSequenceRowAsync(
        DbConnection conn,
        DbTransaction? dbTx,
        Guid tenantId,
        SequenceMetadata meta,
        long initialSeed,
        CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = dbTx;
        cmd.CommandText = @"
            INSERT INTO tenant_sequences (
                id, tenant_id, entity_key, prefix, last_number, padding_length, created_at, updated_at
            )
            VALUES (
                @id, @tenantId, @entityKey, @prefix, @lastNumber, @paddingLength, NOW(), NOW()
            )
            ON CONFLICT (tenant_id, entity_key) DO NOTHING";
        cmd.Parameters.Add(new NpgsqlParameter("@id", Guid.NewGuid()));
        cmd.Parameters.Add(new NpgsqlParameter("@tenantId", tenantId));
        cmd.Parameters.Add(new NpgsqlParameter("@entityKey", meta.EntityKey));
        cmd.Parameters.Add(new NpgsqlParameter("@prefix", meta.Prefix));
        cmd.Parameters.Add(new NpgsqlParameter("@lastNumber", initialSeed));
        cmd.Parameters.Add(new NpgsqlParameter("@paddingLength", meta.PaddingLength));

        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task UpdateSequenceLastNumberAsync(
        DbConnection conn,
        DbTransaction? dbTx,
        Guid tenantId,
        string entityKey,
        long newLastNumber,
        CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = dbTx;
        cmd.CommandText = @"
            UPDATE tenant_sequences
            SET last_number = @newLastNumber,
                updated_at = NOW()
            WHERE tenant_id = @tenantId AND entity_key = @entityKey";
        cmd.Parameters.Add(new NpgsqlParameter("@newLastNumber", newLastNumber));
        cmd.Parameters.Add(new NpgsqlParameter("@tenantId", tenantId));
        cmd.Parameters.Add(new NpgsqlParameter("@entityKey", entityKey));

        await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task<long> ComputeInitialSeedAsync(
        Guid tenantId,
        SequenceEntityType type,
        SequenceMetadata meta,
        CancellationToken ct)
    {
        var prefix = meta.Prefix;
        var candidates = type switch
        {
            SequenceEntityType.Product => await _context.Products
                .IgnoreQueryFilters().AsNoTracking()
                .Where(p => p.TenantId == tenantId && p.Sku.StartsWith(prefix))
                .Select(p => p.Sku)
                .ToListAsync(ct),
            SequenceEntityType.Invoice => await _context.SalesInvoices
                .IgnoreQueryFilters().AsNoTracking()
                .Where(si => si.TenantId == tenantId && si.InvoiceNumber.StartsWith(prefix))
                .Select(si => si.InvoiceNumber)
                .ToListAsync(ct),
            SequenceEntityType.SalesReturn => await _context.RmaReturnRequests
                .IgnoreQueryFilters().AsNoTracking()
                .Where(r => r.TenantId == tenantId && r.RmaNumber.StartsWith(prefix))
                .Select(r => r.RmaNumber)
                .ToListAsync(ct),
            SequenceEntityType.Customer => await _context.Customers
                .IgnoreQueryFilters().AsNoTracking()
                .Where(c => c.TenantId == tenantId && c.Code.StartsWith(prefix))
                .Select(c => c.Code)
                .ToListAsync(ct),
            SequenceEntityType.LoyaltyCard => await _context.Customers
                .IgnoreQueryFilters().AsNoTracking()
                .Where(c => c.TenantId == tenantId && c.LoyaltyMemberCode != null && c.LoyaltyMemberCode.StartsWith(prefix))
                .Select(c => c.LoyaltyMemberCode!)
                .ToListAsync(ct),
            SequenceEntityType.ReceiptVoucher or SequenceEntityType.PaymentVoucher => await _context.TreasuryTransactions
                .IgnoreQueryFilters().AsNoTracking()
                .Where(tt => tt.TenantId == tenantId && tt.ReferenceNumber != null && tt.ReferenceNumber.StartsWith(prefix))
                .Select(tt => tt.ReferenceNumber!)
                .ToListAsync(ct),
            SequenceEntityType.Warehouse => await _context.Warehouses
                .IgnoreQueryFilters().AsNoTracking()
                .Where(w => w.TenantId == tenantId && w.Code.StartsWith(prefix))
                .Select(w => w.Code)
                .ToListAsync(ct),
            SequenceEntityType.Branch => await _context.Branches
                .IgnoreQueryFilters().AsNoTracking()
                .Where(b => b.TenantId == tenantId && b.Code.StartsWith(prefix))
                .Select(b => b.Code)
                .ToListAsync(ct),
            SequenceEntityType.StockTransfer => (await _context.StockTransfers
                .IgnoreQueryFilters().AsNoTracking()
                .Where(st => st.TenantId == tenantId && st.TransferNumber.StartsWith(prefix))
                .Select(st => st.TransferNumber)
                .ToListAsync(ct))
                .Concat(await _context.StockMovements
                    .IgnoreQueryFilters().AsNoTracking()
                    .Where(sm => sm.TenantId == tenantId && sm.ReferenceNumber != null && sm.ReferenceNumber.StartsWith(prefix))
                    .Select(sm => sm.ReferenceNumber!)
                    .ToListAsync(ct))
                .ToList(),
            SequenceEntityType.StockCount => await _context.StockCounts
                .IgnoreQueryFilters().AsNoTracking()
                .Where(sc => sc.TenantId == tenantId && sc.CountNumber.StartsWith(prefix))
                .Select(sc => sc.CountNumber)
                .ToListAsync(ct),
            SequenceEntityType.GoodsReceipt => await _context.GoodsReceiptOrders
                .IgnoreQueryFilters().AsNoTracking()
                .Where(gr => gr.TenantId == tenantId && gr.ReceiptNumber.StartsWith(prefix))
                .Select(gr => gr.ReceiptNumber)
                .ToListAsync(ct),
            SequenceEntityType.OpeningBalance => await _context.OpeningBalanceBatches
                .IgnoreQueryFilters().AsNoTracking()
                .Where(ob => ob.TenantId == tenantId && ob.ReferenceNumber.StartsWith(prefix))
                .Select(ob => ob.ReferenceNumber)
                .ToListAsync(ct),
            SequenceEntityType.DeliveryShipment => await _context.DeliveryShipments
                .IgnoreQueryFilters().AsNoTracking()
                .Where(ds => ds.TenantId == tenantId && ds.ShipmentNumber.StartsWith(prefix))
                .Select(ds => ds.ShipmentNumber)
                .ToListAsync(ct),
            SequenceEntityType.DriverSettlement => await _context.DriverCodSettlements
                .IgnoreQueryFilters().AsNoTracking()
                .Where(cs => cs.TenantId == tenantId && cs.SettlementNumber.StartsWith(prefix))
                .Select(cs => cs.SettlementNumber)
                .ToListAsync(ct),
            SequenceEntityType.BatchLot => await _context.InventoryBatches
                .IgnoreQueryFilters().AsNoTracking()
                .Where(b => b.TenantId == tenantId && b.BatchNumber.StartsWith(prefix))
                .Select(b => b.BatchNumber)
                .ToListAsync(ct),
            SequenceEntityType.PurchaseBill => await _context.PurchaseBills
                .IgnoreQueryFilters().AsNoTracking()
                .Where(pb => pb.TenantId == tenantId && pb.BillNumber.StartsWith(prefix))
                .Select(pb => pb.BillNumber)
                .ToListAsync(ct),
            SequenceEntityType.RepairTicket => await _context.RepairTickets
                .IgnoreQueryFilters().AsNoTracking()
                .Where(rt => rt.TenantId == tenantId && rt.TicketNumber.StartsWith(prefix))
                .Select(rt => rt.TicketNumber)
                .ToListAsync(ct),
            SequenceEntityType.PurchaseReturn => await _context.PurchaseReturns
                .IgnoreQueryFilters().AsNoTracking()
                .Where(pr => pr.TenantId == tenantId && pr.ReturnNumber.StartsWith(prefix))
                .Select(pr => pr.ReturnNumber)
                .ToListAsync(ct),
            SequenceEntityType.InstallmentContract => await _context.InstallmentContracts
                .IgnoreQueryFilters().AsNoTracking()
                .Where(ic => ic.TenantId == tenantId && ic.ContractNumber.StartsWith(prefix))
                .Select(ic => ic.ContractNumber)
                .ToListAsync(ct),
            _ => new List<string>()
        };

        long maxSuffix = meta.DefaultInitialLastNumber;
        var pattern = new Regex($"^{Regex.Escape(prefix)}([0-9]{{1,15}})$", RegexOptions.CultureInvariant);

        foreach (var candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            var match = pattern.Match(candidate.Trim());
            if (match.Success && long.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var num))
            {
                if (num > maxSuffix) maxSuffix = num;
            }
        }

        return maxSuffix;
    }
}
