using Microsoft.EntityFrameworkCore;
using SpendSmart.Models;
using SpendSmart.Services;

namespace SpendSmart.Tests;

public sealed class BalanceCorrectionServiceTests : IDisposable
{
    private static readonly DateTime Today = new(2026, 12, 5);
    private readonly TestDb _db = new();
    public void Dispose() => _db.Dispose();

    private async Task<BalanceCorrectionResult> CorrectAsync(int userId, int accountId, decimal actual, string? note = null)
    {
        await using var ctx = _db.CreateContext();
        var service = new BalanceCorrectionService(ctx, new BalanceService(ctx, new AccountLockRegistry()));
        return await service.CorrectAsync(userId, accountId, actual, note, Today);
    }

    private async Task<decimal> BalanceAsync(int userId, int accountId)
    {
        await using var ctx = _db.CreateContext();
        return await new BalanceService(ctx, new AccountLockRegistry()).GetBalanceAsync(userId, accountId);
    }

    [Fact]
    public async Task Less_money_than_recorded_adds_an_AdjustmentOut_for_the_difference()
    {
        var user = _db.AddUser();
        var cat = _db.AddCategory();
        var acc = _db.AddAccount(user.Id, openingBalance: 5000m);
        _db.AddTransaction(user.Id, cat.Id, acc.Id, TransactionTypes.Expense, 1200m, new DateTime(2026, 11, 20));

        var result = await CorrectAsync(user.Id, acc.Id, 3450m, "forgot some chai");

        Assert.True(result.Succeeded);
        Assert.Equal(3800m, result.RecordedBalance);
        Assert.Equal(-350m, result.Difference);
        Assert.Equal(3450m, await BalanceAsync(user.Id, acc.Id));

        await using var ctx = _db.CreateContext();
        var adj = await ctx.Transactions.Include(t => t.Category).SingleAsync(t => t.Type == TransactionTypes.AdjustmentOut);
        Assert.Equal(350m, adj.Amount);
        Assert.Equal(Today, adj.TransactionDate);
        Assert.Contains("forgot some chai", adj.Remarks);
        Assert.Equal(BalanceCorrectionService.CategoryName, adj.Category.Name);
        Assert.False(adj.Category.IsActive); // never offered in income/expense pickers
    }

    [Fact]
    public async Task More_money_than_recorded_adds_an_AdjustmentIn()
    {
        var user = _db.AddUser();
        var acc = _db.AddAccount(user.Id, openingBalance: 100m);

        var result = await CorrectAsync(user.Id, acc.Id, 2100m);

        Assert.Equal(2000m, result.Difference);
        Assert.Equal(TransactionTypes.AdjustmentIn, result.Adjustment!.Type);
        Assert.Equal(2100m, await BalanceAsync(user.Id, acc.Id));
    }

    [Fact]
    public async Task Opening_balance_and_earlier_transactions_are_not_changed()
    {
        var user = _db.AddUser();
        var cat = _db.AddCategory();
        var acc = _db.AddAccount(user.Id, openingBalance: 5000m);
        var expense = _db.AddTransaction(user.Id, cat.Id, acc.Id, TransactionTypes.Expense, 1000m);

        await CorrectAsync(user.Id, acc.Id, 10m);

        await using var ctx = _db.CreateContext();
        Assert.Equal(5000m, (await ctx.CashAccounts.SingleAsync()).OpeningBalance);
        var stillThere = await ctx.Transactions.SingleAsync(t => t.Id == expense.Id);
        Assert.Equal(1000m, stillThere.Amount);
        Assert.Equal(TransactionTypes.Expense, stillThere.Type);
    }

    [Fact]
    public async Task Matching_balance_records_nothing()
    {
        var user = _db.AddUser();
        var acc = _db.AddAccount(user.Id, openingBalance: 700m);

        var result = await CorrectAsync(user.Id, acc.Id, 700m);

        Assert.True(result.Succeeded);
        Assert.Null(result.Adjustment);
        await using var ctx = _db.CreateContext();
        Assert.Empty(ctx.Transactions);
    }

    [Fact]
    public async Task Negative_actual_balance_is_rejected()
    {
        var user = _db.AddUser();
        var acc = _db.AddAccount(user.Id, 100m);

        var result = await CorrectAsync(user.Id, acc.Id, -1m);

        Assert.False(result.Succeeded);
        await using var ctx = _db.CreateContext();
        Assert.Empty(ctx.Transactions);
    }

    [Fact]
    public async Task Another_users_account_or_an_inactive_account_is_rejected()
    {
        var owner = _db.AddUser("owner");
        var intruder = _db.AddUser("intruder");
        var acc = _db.AddAccount(owner.Id, 100m);
        var closed = _db.AddAccount(owner.Id, 100m, "Closed", isActive: false);

        Assert.False((await CorrectAsync(intruder.Id, acc.Id, 999m)).Succeeded);
        Assert.False((await CorrectAsync(owner.Id, closed.Id, 999m)).Succeeded);
        await using var ctx = _db.CreateContext();
        Assert.Empty(ctx.Transactions);
    }

    [Fact]
    public async Task Repeated_corrections_reuse_one_category_and_add_up()
    {
        var user = _db.AddUser();
        var acc = _db.AddAccount(user.Id, 1000m);

        await CorrectAsync(user.Id, acc.Id, 900m);
        await CorrectAsync(user.Id, acc.Id, 950m);

        Assert.Equal(950m, await BalanceAsync(user.Id, acc.Id));
        await using var ctx = _db.CreateContext();
        Assert.Equal(1, await ctx.Categories.CountAsync(c => c.Name == BalanceCorrectionService.CategoryName));
        Assert.Equal(2, await ctx.Transactions.CountAsync());
    }
}
