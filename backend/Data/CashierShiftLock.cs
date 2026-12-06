using System;
using System.Threading;
using System.Threading.Tasks;
using ERP.Warehouse.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace ERP.Warehouse.Api.Data;

/// <summary>
/// Holds a cashier shift open for the rest of the caller's transaction.
///
/// A document that puts money in or out of a shift's drawer (sale, petty expense, installment
/// collection) takes the shift row FOR SHARE inside its own transaction. Closing a shift takes the
/// same row FOR UPDATE, so the close waits for those documents to commit and counts them, and a
/// document that arrives after the close finds the shift closed and is rejected.
/// </summary>
public static class CashierShiftLock
{
    /// <summary>Returns false when the shift does not exist for the tenant or is no longer active.</summary>
    public static async Task<bool> LockActiveShiftForShareAsync(this AppDbContext context, Guid tenantId, Guid shiftId, CancellationToken ct = default)
    {
        var ids = await context.Database
            .SqlQuery<Guid>($@"SELECT id AS ""Value"" FROM cashier_shifts WHERE tenant_id = {tenantId} AND id = {shiftId} AND status = {CashierShiftStatuses.Active} FOR SHARE")
            .ToListAsync(ct);
        return ids.Count == 1;
    }
}
