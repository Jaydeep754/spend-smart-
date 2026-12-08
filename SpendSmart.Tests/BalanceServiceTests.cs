using SpendSmart.Models;
using SpendSmart.Services;

namespace SpendSmart.Tests;

public sealed class BalanceServiceTests : IDisposable
{
    private readonly TestDb _db = new();
    public void Dispose() => _db.Dispose();

    private BalanceService CreateService(out Data.SpendSmartDbContext ctx)
    {
        ctx = _db.CreateContext();
        return new BalanceService(ctx, new AccountLockRegistry());
    }

    [Fact]
    public async Task GetBalance_is_opening_balance_plus_inflows_minus_outflows()
    {
        var user = _db.AddUser();
        var cat = _db.AddCategory();
        var acc = _db.AddAccount(user.Id, openingBalance: 1000m);
        _db.AddTransaction(user.Id, cat.Id, acc.Id, TransactionTypes.Income, 500m);
        _db.AddTransaction(user.Id, cat.Id, acc.Id, TransactionTypes.TransferIn, 200m);
        _db.AddTransaction(user.Id, cat.Id, acc.Id, TransactionTypes.Expense, 150m);
        _db.AddTransaction(user.Id, cat.Id, acc.Id, TransactionTypes.Investment, 300m);
        _db.AddTransaction(user.Id, cat.Id, acc.Id, TransactionTypes.TransferOut, 50m);

        var service = CreateService(out var ctx);
        using (ctx)
            Assert.Equal(1000m + 500m + 200m - 150m - 300m - 50m, await service.GetBalanceAsync(user.Id, acc.Id));
    }

    [Fact]
    public async Task GetBalance_ignores_other_accounts_and_other_users()
    {
        var user = _db.AddUser("a");
        var other = _db.AddUser("b");
        var cat = _db.AddCategory();
        var acc = _db.AddAccount(user.Id, 100m);
        var acc2 = _db.AddAccount(user.Id, 0m, "Second");
        _db.AddTransaction(user.Id, cat.Id, acc2.Id, TransactionTypes.Income, 999m);
        _db.AddTransaction(other.Id, cat.Id, acc.Id, TransactionTypes.Income, 777m); // wrong user, same account id
        _db.AddTransaction(user.Id, cat.Id, null, TransactionTypes.Income, 555m);    // no account

        var service = CreateService(out var ctx);
        using (ctx)
        {
            Assert.Equal(100m, await service.GetBalanceAsync(user.Id, acc.Id));
            // Another user asking for this account sees neither its opening balance nor its transactions.
            Assert.Equal(777m, await service.GetBalanceAsync(other.Id, acc.Id));
        }
    }

    [Fact]
    public async Task GetBalance_can_exclude_one_transaction()
    {
        var user = _db.AddUser();
        var cat = _db.AddCategory();
        var acc = _db.AddAccount(user.Id, 0m);
        _db.AddTransaction(user.Id, cat.Id, acc.Id, TransactionTypes.Income, 1000m);
        var expense = _db.AddTransaction(user.Id, cat.Id, acc.Id, TransactionTypes.Expense, 400m);

        var service = CreateService(out var ctx);
        using (ctx)
        {
            Assert.Equal(600m, await service.GetBalanceAsync(user.Id, acc.Id));
            Assert.Equal(1000m, await service.GetBalanceAsync(user.Id, acc.Id, excludeTransactionId: expense.Id));
        }
    }

    [Fact]
    public async Task GetBalance_of_unknown_account_is_zero()
    {
        var user = _db.AddUser();
        var service = CreateService(out var ctx);
        using (ctx)
            Assert.Equal(0m, await service.GetBalanceAsync(user.Id, 12345));
    }

    [Fact]
    public async Task GetFlows_groups_by_account_and_keeps_transfers_apart()
    {
        var user = _db.AddUser();
        var cat = _db.AddCategory();
        var a = _db.AddAccount(user.Id, 0m, "A");
        var b = _db.AddAccount(user.Id, 0m, "B");
        _db.AddTransaction(user.Id, cat.Id, a.Id, TransactionTypes.Income, 1000m);
        _db.AddTransaction(user.Id, cat.Id, a.Id, TransactionTypes.Expense, 100m);
        _db.AddTransaction(user.Id, cat.Id, a.Id, TransactionTypes.Investment, 200m);
        _db.AddTransaction(user.Id, cat.Id, a.Id, TransactionTypes.TransferOut, 300m);
        _db.AddTransaction(user.Id, cat.Id, b.Id, TransactionTypes.TransferIn, 300m);

        var service = CreateService(out var ctx);
        using (ctx)
        {
            var flows = await service.GetFlowsAsync(user.Id);

            Assert.Equal(new AccountFlow(1000m, 300m, 0m, 300m, 4), flows[a.Id]);
            Assert.Equal(400m, flows[a.Id].Net);
            Assert.Equal(new AccountFlow(0m, 0m, 300m, 0m, 1), flows[b.Id]);
            Assert.Equal(300m, flows[b.Id].Net);
        }
    }

    [Fact]
    public async Task GetFlows_net_matches_GetBalance_minus_opening()
    {
        var user = _db.AddUser();
        var cat = _db.AddCategory();
        var acc = _db.AddAccount(user.Id, 250m);
        _db.AddTransaction(user.Id, cat.Id, acc.Id, TransactionTypes.Income, 80m);
        _db.AddTransaction(user.Id, cat.Id, acc.Id, TransactionTypes.Expense, 30m);
        _db.AddTransaction(user.Id, cat.Id, acc.Id, TransactionTypes.TransferIn, 5m);

        var service = CreateService(out var ctx);
        using (ctx)
        {
            var flows = await service.GetFlowsAsync(user.Id);
            Assert.Equal(await service.GetBalanceAsync(user.Id, acc.Id) - 250m, flows[acc.Id].Net);
        }
    }

    [Fact]
    public async Task Balance_corrections_change_the_balance_but_not_income_or_spending()
    {
        var user = _db.AddUser();
        var cat = _db.AddCategory();
        var acc = _db.AddAccount(user.Id, 1000m);
        _db.AddTransaction(user.Id, cat.Id, acc.Id, TransactionTypes.AdjustmentIn, 200m);
        _db.AddTransaction(user.Id, cat.Id, acc.Id, TransactionTypes.AdjustmentOut, 50m);

        var service = CreateService(out var ctx);
        using (ctx)
        {
            Assert.Equal(1150m, await service.GetBalanceAsync(user.Id, acc.Id));
            var flow = (await service.GetFlowsAsync(user.Id))[acc.Id];
            Assert.Equal(new AccountFlow(0m, 0m, 0m, 0m, 2, 150m), flow);
            Assert.Equal(150m, flow.Net);
        }
    }

    [Theory]
    [InlineData(TransactionTypes.Income, 10, 10)]
    [InlineData(TransactionTypes.TransferIn, 10, 10)]
    [InlineData(TransactionTypes.Expense, 10, -10)]
    [InlineData(TransactionTypes.Investment, 10, -10)]
    [InlineData(TransactionTypes.TransferOut, 10, -10)]
    [InlineData(TransactionTypes.AdjustmentIn, 10, 10)]
    [InlineData(TransactionTypes.AdjustmentOut, 10, -10)]
    public void SignedAmount_uses_the_balance_sign(string type, int amount, int expected) =>
        Assert.Equal(expected, TransactionTypes.SignedAmount(type, amount));
}

public sealed class AccountLockRegistryTests
{
    [Fact]
    public async Task Second_lock_on_same_account_waits_until_first_is_released()
    {
        var registry = new AccountLockRegistry();
        var first = await registry.AcquireAsync(new[] { 1 });

        var second = registry.AcquireAsync(new[] { 1 });
        await Task.Delay(50);
        Assert.False(second.IsCompleted);

        first.Dispose();
        (await second.WaitAsync(TimeSpan.FromSeconds(5))).Dispose();
    }

    [Fact]
    public async Task Locks_on_different_accounts_do_not_block_each_other()
    {
        var registry = new AccountLockRegistry();
        using var first = await registry.AcquireAsync(new[] { 1 });
        var second = registry.AcquireAsync(new[] { 2 });
        Assert.True(second.IsCompleted);
        (await second).Dispose();
    }

    [Fact]
    public async Task Opposite_lock_orders_do_not_deadlock()
    {
        var registry = new AccountLockRegistry();
        var tasks = Enumerable.Range(0, 50).Select(i => Task.Run(async () =>
        {
            using var held = await registry.AcquireAsync(i % 2 == 0 ? new[] { 1, 2 } : new[] { 2, 1 });
            await Task.Yield();
        }));
        await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Disposing_twice_releases_only_once()
    {
        var registry = new AccountLockRegistry();
        var held = await registry.AcquireAsync(new[] { 7 });
        held.Dispose();
        held.Dispose();

        using var again = await registry.AcquireAsync(new[] { 7 });
        var blocked = registry.AcquireAsync(new[] { 7 });
        await Task.Delay(50);
        Assert.False(blocked.IsCompleted); // a double release would have let this through
        again.Dispose();
        (await blocked.WaitAsync(TimeSpan.FromSeconds(5))).Dispose();
    }

    [Fact]
    public async Task Duplicate_ids_in_one_request_are_locked_once()
    {
        var registry = new AccountLockRegistry();
        var held = registry.AcquireAsync(new[] { 3, 3 });
        (await held.WaitAsync(TimeSpan.FromSeconds(5))).Dispose();
    }
}
