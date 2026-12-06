using System;
using System.Threading;
using System.Threading.Tasks;
using ERP.Warehouse.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace ERP.Warehouse.Api.Data;

/// <summary>
/// Reads and writes <see cref="Customer.CurrentBalance"/> under a row lock inside the caller's transaction.
///
/// <c>FromSql("… FOR UPDATE")</c> is not enough when the customer is already tracked by the context:
/// EF returns the tracked instance and keeps its earlier values, so the balance would be computed
/// from a stale read. The committed value is therefore read from the locked row itself, and the new
/// value is always written, even when it happens to equal the stale tracked value.
/// </summary>
public static class CustomerBalanceLock
{
    /// <summary>
    /// Locks the customer row and returns its committed balance. Throws <c>ERR_CUSTOMER_NOT_FOUND</c>
    /// when the row does not exist. A customer added by this same unit of work is not in the database
    /// yet, is visible to no one else, and returns its in-memory balance.
    /// </summary>
    public static async Task<decimal> LockBalanceAsync(this AppDbContext context, Customer customer, CancellationToken ct = default)
    {
        if (context.Entry(customer).State == EntityState.Added)
        {
            return customer.CurrentBalance;
        }

        var balances = await context.Database
            .SqlQuery<decimal>($@"SELECT current_balance AS ""Value"" FROM customers WHERE id = {customer.Id} FOR UPDATE")
            .ToListAsync(ct);
        if (balances.Count != 1)
        {
            throw new ApplicationException("ERR_CUSTOMER_NOT_FOUND");
        }
        return balances[0];
    }

    /// <summary>Sets the new balance and marks it modified so SaveChanges always writes it.</summary>
    public static void WriteBalance(this AppDbContext context, Customer customer, decimal newBalance)
    {
        customer.CurrentBalance = newBalance;
        customer.UpdatedAt = DateTime.UtcNow;
        var entry = context.Entry(customer);
        if (entry.State is EntityState.Unchanged or EntityState.Modified)
        {
            entry.Property(c => c.CurrentBalance).IsModified = true;
        }
    }
}
