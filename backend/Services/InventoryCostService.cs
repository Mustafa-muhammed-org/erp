using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace ERP.Warehouse.Api.Services;

/// <summary>
/// The outcome of one change to a product's moving weighted-average cost.
/// <see cref="OnHandBefore"/> is the tenant-wide quantity (all warehouses plus stock in transit
/// between warehouses) before the movement that caused the change.
/// </summary>
public sealed record InventoryCostChange(
    Guid ProductId,
    decimal OnHandBefore,
    decimal PreviousAverage,
    decimal NewAverage);

/// <summary>
/// A business-rule failure while changing a product's average cost. Callers translate it into
/// their own error result with <see cref="StatusCode"/>, <see cref="ErrorCode"/> and <see cref="Metadata"/>.
/// </summary>
public sealed class InventoryCostException : Exception
{
    public int StatusCode { get; }
    public string ErrorCode { get; }
    public string Domain { get; }
    public Dictionary<string, object>? Metadata { get; }

    public InventoryCostException(int statusCode, string errorCode, Dictionary<string, object>? metadata = null)
        : base(errorCode)
    {
        StatusCode = statusCode;
        ErrorCode = errorCode;
        Domain = "INVENTORY";
        Metadata = metadata;
    }
}

/// <summary>
/// The weighted-average formulas, kept free of database access so they can be tested directly.
/// Costs are kept at 4 decimals, rounded half away from zero.
/// </summary>
public static class WeightedAverageCost
{
    public const int Scale = 4;

    public static decimal Round(decimal value) => Math.Round(value, Scale, MidpointRounding.AwayFromZero);

    /// <summary>
    /// The average after receiving <paramref name="quantity"/> units at <paramref name="unitCost"/>.
    /// When nothing (or less than nothing) is on hand, the incoming cost becomes the average.
    /// </summary>
    public static decimal AfterReceipt(decimal onHand, decimal average, decimal quantity, decimal unitCost)
    {
        if (quantity <= 0m) throw new ArgumentOutOfRangeException(nameof(quantity), quantity, "Quantity must be positive.");
        if (unitCost < 0m) throw new ArgumentOutOfRangeException(nameof(unitCost), unitCost, "Unit cost cannot be negative.");

        if (onHand <= 0m)
        {
            return Round(unitCost);
        }

        return Round(((onHand * average) + (quantity * unitCost)) / (onHand + quantity));
    }

    /// <summary>
    /// The average after removing <paramref name="quantity"/> units at a specific cost (a purchase
    /// return or cancellation sends goods back at what they cost, not at the average).
    /// When nothing remains, the average is kept. Returns <c>null</c> when the removal is worth more
    /// than the stock on hand, which would leave a negative value.
    /// </summary>
    public static decimal? AfterRemovalAtCost(decimal onHand, decimal average, decimal quantity, decimal unitCost)
    {
        if (quantity <= 0m) throw new ArgumentOutOfRangeException(nameof(quantity), quantity, "Quantity must be positive.");
        if (unitCost < 0m) throw new ArgumentOutOfRangeException(nameof(unitCost), unitCost, "Unit cost cannot be negative.");

        var remaining = onHand - quantity;
        if (remaining <= 0m)
        {
            return Round(average);
        }

        var remainingValue = (onHand * average) - (quantity * unitCost);
        if (remainingValue < 0m)
        {
            return null;
        }

        return Round(remainingValue / remaining);
    }

    /// <summary>
    /// Landed unit cost of each purchase line: the line value, less its share of the bill discount,
    /// plus its share of the shipping cost, divided by its quantity. Shares are by line value; when
    /// every line is free (subtotal 0, so the discount is 0 too) shipping is shared by quantity.
    /// </summary>
    public static IReadOnlyList<decimal> LandedUnitCosts(
        IReadOnlyList<(decimal Quantity, decimal LineTotal)> lines,
        decimal billDiscount,
        decimal shippingCost)
    {
        if (billDiscount < 0m) throw new ArgumentOutOfRangeException(nameof(billDiscount), billDiscount, "Discount cannot be negative.");
        if (shippingCost < 0m) throw new ArgumentOutOfRangeException(nameof(shippingCost), shippingCost, "Shipping cannot be negative.");
        if (lines.Any(l => l.Quantity <= 0m)) throw new ArgumentOutOfRangeException(nameof(lines), "Every line quantity must be positive.");
        if (lines.Any(l => l.LineTotal < 0m)) throw new ArgumentOutOfRangeException(nameof(lines), "Line totals cannot be negative.");

        var subtotal = lines.Sum(l => l.LineTotal);
        if (billDiscount > subtotal) throw new ArgumentOutOfRangeException(nameof(billDiscount), billDiscount, "Discount cannot exceed the subtotal.");

        var result = new decimal[lines.Count];
        if (subtotal > 0m)
        {
            for (var i = 0; i < lines.Count; i++)
            {
                var share = lines[i].LineTotal / subtotal;
                var landedValue = lines[i].LineTotal - (billDiscount * share) + (shippingCost * share);
                result[i] = Round(landedValue / lines[i].Quantity);
            }
            return result;
        }

        var totalQuantity = lines.Sum(l => l.Quantity);
        for (var i = 0; i < lines.Count; i++)
        {
            var landedValue = totalQuantity > 0m ? shippingCost * (lines[i].Quantity / totalQuantity) : 0m;
            result[i] = Round(landedValue / lines[i].Quantity);
        }
        return result;
    }
}

/// <summary>
/// Maintains <c>products.cost_price</c> as the moving weighted-average cost of the product across
/// the whole tenant. This service is the only writer of that column for products that have stock.
/// </summary>
public interface IInventoryCostService
{
    /// <summary>
    /// Updates the average for units coming in at <paramref name="unitCost"/>.
    /// Call it inside the caller's transaction, <b>before</b> the caller adds the quantity to
    /// <c>warehouse_stock</c> for this movement.
    /// </summary>
    Task<InventoryCostChange> ApplyInboundAsync(Guid tenantId, Guid productId, decimal quantity, decimal unitCost, CancellationToken ct = default);

    /// <summary>
    /// Updates the average for units leaving at a specific cost (purchase return or cancellation).
    /// Call it inside the caller's transaction, <b>before</b> the caller deducts the quantity.
    /// Throws <see cref="InventoryCostException"/> with <c>ERR_RETURN_COST_EXCEEDS_STOCK_VALUE</c>
    /// when the removal is worth more than the stock on hand.
    /// </summary>
    Task<InventoryCostChange> ApplyOutboundAtCostAsync(Guid tenantId, Guid productId, decimal quantity, decimal unitCost, CancellationToken ct = default);

    /// <summary>
    /// Sets the cost by hand. Allowed only when the tenant holds none of the product; otherwise
    /// throws <see cref="InventoryCostException"/> with <c>ERR_COST_CHANGE_REQUIRES_REVALUATION</c>.
    /// Call it inside the caller's transaction.
    /// </summary>
    Task<InventoryCostChange> SetManualCostAsync(Guid tenantId, Guid productId, decimal newCost, CancellationToken ct = default);
}

public sealed class InventoryCostService : IInventoryCostService
{
    private readonly AppDbContext _context;

    public InventoryCostService(AppDbContext context)
    {
        _context = context;
    }

    public async Task<InventoryCostChange> ApplyInboundAsync(Guid tenantId, Guid productId, decimal quantity, decimal unitCost, CancellationToken ct = default)
    {
        ValidateMovement(quantity, unitCost);
        var (average, tracked) = await LockAverageAsync(tenantId, productId, ct);
        var onHand = await GetOnHandAsync(tenantId, productId, tracked, ct);

        var newAverage = WeightedAverageCost.AfterReceipt(onHand, average, quantity, unitCost);
        await WriteAverageAsync(tenantId, productId, newAverage, tracked, ct);
        return new InventoryCostChange(productId, onHand, average, newAverage);
    }

    public async Task<InventoryCostChange> ApplyOutboundAtCostAsync(Guid tenantId, Guid productId, decimal quantity, decimal unitCost, CancellationToken ct = default)
    {
        ValidateMovement(quantity, unitCost);
        var (average, tracked) = await LockAverageAsync(tenantId, productId, ct);
        var onHand = await GetOnHandAsync(tenantId, productId, tracked, ct);

        var newAverage = WeightedAverageCost.AfterRemovalAtCost(onHand, average, quantity, unitCost);
        if (newAverage is null)
        {
            throw new InventoryCostException(StatusCodes.Status422UnprocessableEntity, "ERR_RETURN_COST_EXCEEDS_STOCK_VALUE",
                new Dictionary<string, object>
                {
                    ["productId"] = productId,
                    ["onHand"] = onHand,
                    ["averageCost"] = average,
                    ["quantity"] = quantity,
                    ["unitCost"] = unitCost
                });
        }

        await WriteAverageAsync(tenantId, productId, newAverage.Value, tracked, ct);
        return new InventoryCostChange(productId, onHand, average, newAverage.Value);
    }

    public async Task<InventoryCostChange> SetManualCostAsync(Guid tenantId, Guid productId, decimal newCost, CancellationToken ct = default)
    {
        if (newCost < 0m)
        {
            throw new InventoryCostException(StatusCodes.Status400BadRequest, "ERR_INVALID_COST_PRICE");
        }

        var (average, tracked) = await LockAverageAsync(tenantId, productId, ct);
        var onHand = await GetOnHandAsync(tenantId, productId, tracked, ct);
        if (onHand != 0m)
        {
            throw new InventoryCostException(StatusCodes.Status422UnprocessableEntity, "ERR_COST_CHANGE_REQUIRES_REVALUATION",
                new Dictionary<string, object>
                {
                    ["productId"] = productId,
                    ["onHand"] = onHand,
                    ["averageCost"] = average
                });
        }

        var rounded = WeightedAverageCost.Round(newCost);
        await WriteAverageAsync(tenantId, productId, rounded, tracked, ct);
        return new InventoryCostChange(productId, onHand, average, rounded);
    }

    private static void ValidateMovement(decimal quantity, decimal unitCost)
    {
        if (quantity <= 0m)
        {
            throw new InventoryCostException(StatusCodes.Status400BadRequest, "ERR_INVALID_QUANTITY");
        }
        if (unitCost < 0m)
        {
            throw new InventoryCostException(StatusCodes.Status400BadRequest, "ERR_INVALID_COST_PRICE");
        }
    }

    /// <summary>
    /// Locks the product row (<c>FOR UPDATE</c>) and reads the current average from the database,
    /// so concurrent receipts of one product are applied one after the other. A product created in
    /// this unit of work (not yet saved) has no row to lock and no stock in the database.
    /// </summary>
    private async Task<(decimal Average, EntityEntry<Product>? Tracked)> LockAverageAsync(Guid tenantId, Guid productId, CancellationToken ct)
    {
        if (_context.Database.CurrentTransaction == null)
        {
            throw new InvalidOperationException("Inventory cost changes must run inside the caller's database transaction.");
        }

        var tracked = _context.ChangeTracker.Entries<Product>().FirstOrDefault(e => e.Entity.Id == productId);
        if (tracked is { State: EntityState.Added })
        {
            if (tracked.Entity.TenantId.HasValue && tracked.Entity.TenantId.Value != tenantId)
            {
                throw new InventoryCostException(StatusCodes.Status404NotFound, "ERR_PRODUCT_NOT_FOUND");
            }
            return (tracked.Entity.CostPrice, tracked);
        }

        var rows = await _context.Database
            .SqlQuery<decimal>($@"SELECT cost_price AS ""Value"" FROM products WHERE id = {productId} AND tenant_id = {tenantId} FOR UPDATE")
            .ToListAsync(ct);
        if (rows.Count == 0)
        {
            throw new InventoryCostException(StatusCodes.Status404NotFound, "ERR_PRODUCT_NOT_FOUND");
        }

        return (rows[0], tracked);
    }

    /// <summary>
    /// Tenant-wide quantity: saved stock in every warehouse, plus stock in transit between
    /// warehouses, plus stock changes made in this unit of work that are not saved yet (for example
    /// an earlier line of the same document).
    /// </summary>
    private async Task<decimal> GetOnHandAsync(Guid tenantId, Guid productId, EntityEntry<Product>? tracked, CancellationToken ct)
    {
        decimal saved = 0m;
        if (tracked is not { State: EntityState.Added })
        {
            var inTransit = StockTransferStatuses.InTransit;
            var rows = await _context.Database
                .SqlQuery<decimal>($@"
                    SELECT COALESCE((SELECT SUM(ws.quantity) FROM warehouse_stock ws
                                     WHERE ws.tenant_id = {tenantId} AND ws.product_id = {productId}), 0)::numeric
                         + COALESCE((SELECT SUM(sti.quantity) FROM stock_transfer_items sti
                                     JOIN stock_transfers st ON st.id = sti.transfer_id
                                     WHERE st.tenant_id = {tenantId} AND st.status = {inTransit} AND sti.product_id = {productId}), 0)::numeric
                         AS ""Value""")
                .ToListAsync(ct);
            saved = rows[0];
        }

        decimal pending = 0m;
        foreach (var entry in _context.ChangeTracker.Entries<WarehouseStock>().Where(e => e.Entity.ProductId == productId))
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    pending += entry.Entity.Quantity;
                    break;
                case EntityState.Modified:
                    pending += entry.Entity.Quantity - entry.Property(s => s.Quantity).OriginalValue;
                    break;
                case EntityState.Deleted:
                    pending -= entry.Property(s => s.Quantity).OriginalValue;
                    break;
            }
        }

        return saved + pending;
    }

    private async Task WriteAverageAsync(Guid tenantId, Guid productId, decimal newAverage, EntityEntry<Product>? tracked, CancellationToken ct)
    {
        if (tracked is { State: EntityState.Added })
        {
            tracked.Entity.CostPrice = newAverage;
            return;
        }

        var nowUtc = DateTime.UtcNow;
        await _context.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE products SET cost_price = {newAverage}, updated_at = {nowUtc} WHERE id = {productId} AND tenant_id = {tenantId}",
            ct);

        if (tracked != null)
        {
            // Keep the tracked entity in step without making EF write the column a second time.
            var property = tracked.Property(p => p.CostPrice);
            property.CurrentValue = newAverage;
            property.OriginalValue = newAverage;
            property.IsModified = false;
        }
    }
}
