using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using SpendSmart.Data;
using SpendSmart.Models;

namespace SpendSmart.Services;

/// <summary>Per-account money flow. Transfers are kept apart from real income/expense.</summary>
/// <param name="Adjustment">Net of balance corrections (AdjustmentIn minus AdjustmentOut).</param>
public sealed record AccountFlow(decimal Inflow, decimal Outflow, decimal TransferIn, decimal TransferOut, int Count, decimal Adjustment = 0m)
{
    public static readonly AccountFlow Empty = new(0m, 0m, 0m, 0m, 0);
    public decimal Net => Inflow + TransferIn - Outflow - TransferOut + Adjustment;
}

public interface IBalanceService
{
    /// <summary>Opening balance + all inflows - all outflows for one account.</summary>
    Task<decimal> GetBalanceAsync(int userId, int accountId, int? excludeTransactionId = null);

    /// <summary>Flows for every account of the user, computed in SQL (one query).</summary>
    Task<Dictionary<int, AccountFlow>> GetFlowsAsync(int userId);

    /// <summary>
    /// Serialises balance-check-then-write sequences on the given accounts so two quick
    /// submits cannot both pass the "sufficient funds" check. Dispose to release.
    /// </summary>
    Task<IDisposable> LockAccountsAsync(params int[] accountIds);
}

public sealed class BalanceService(SpendSmartDbContext db, AccountLockRegistry locks) : IBalanceService
{
    public async Task<decimal> GetBalanceAsync(int userId, int accountId, int? excludeTransactionId = null)
    {
        var opening = await db.CashAccounts
            .Where(a => a.Id == accountId && a.UserId == userId)
            .Select(a => (decimal?)a.OpeningBalance)
            .FirstOrDefaultAsync() ?? 0m;

        var net = await db.Transactions
            .Where(t => t.UserId == userId && t.CashAccountId == accountId &&
                        (excludeTransactionId == null || t.Id != excludeTransactionId))
            .SumAsync(t => (decimal?)(t.Type == TransactionTypes.Income || t.Type == TransactionTypes.TransferIn
                                      || t.Type == TransactionTypes.AdjustmentIn
                ? t.Amount
                : -t.Amount)) ?? 0m;

        return opening + net;
    }

    public async Task<Dictionary<int, AccountFlow>> GetFlowsAsync(int userId)
    {
        var rows = await db.Transactions
            .Where(t => t.UserId == userId && t.CashAccountId != null)
            .GroupBy(t => t.CashAccountId!.Value)
            .Select(g => new
            {
                AccountId = g.Key,
                Inflow = g.Sum(t => t.Type == TransactionTypes.Income ? t.Amount : 0m),
                Outflow = g.Sum(t => t.Type == TransactionTypes.Expense || t.Type == TransactionTypes.Investment ? t.Amount : 0m),
                TransferIn = g.Sum(t => t.Type == TransactionTypes.TransferIn ? t.Amount : 0m),
                TransferOut = g.Sum(t => t.Type == TransactionTypes.TransferOut ? t.Amount : 0m),
                Adjustment = g.Sum(t => t.Type == TransactionTypes.AdjustmentIn ? t.Amount
                    : t.Type == TransactionTypes.AdjustmentOut ? -t.Amount : 0m),
                Count = g.Count()
            })
            .ToListAsync();

        return rows.ToDictionary(r => r.AccountId,
            r => new AccountFlow(r.Inflow, r.Outflow, r.TransferIn, r.TransferOut, r.Count, r.Adjustment));
    }

    public Task<IDisposable> LockAccountsAsync(params int[] accountIds) => locks.AcquireAsync(accountIds);
}

/// <summary>
/// In-process async locks keyed by account id (singleton). Good for a single server instance;
/// if the app is ever scaled out to several servers this must become a database lock.
/// </summary>
public sealed class AccountLockRegistry
{
    private readonly ConcurrentDictionary<int, SemaphoreSlim> _locks = new();

    public async Task<IDisposable> AcquireAsync(IEnumerable<int> accountIds)
    {
        // Always lock in ascending order so two requests locking the same pair cannot deadlock.
        var ordered = accountIds.Distinct().OrderBy(x => x).ToArray();
        var acquired = new List<SemaphoreSlim>(ordered.Length);
        try
        {
            foreach (var id in ordered)
            {
                var sem = _locks.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));
                await sem.WaitAsync();
                acquired.Add(sem);
            }
        }
        catch
        {
            foreach (var sem in acquired) sem.Release();
            throw;
        }
        return new Releaser(acquired);
    }

    private sealed class Releaser(List<SemaphoreSlim> held) : IDisposable
    {
        private int _disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
            for (var i = held.Count - 1; i >= 0; i--) held[i].Release();
        }
    }
}
