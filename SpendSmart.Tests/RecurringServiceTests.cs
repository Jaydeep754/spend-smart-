using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SpendSmart.Models;
using SpendSmart.Services;

namespace SpendSmart.Tests;

public sealed class RecurringServiceTests : IDisposable
{
    private readonly TestDb _db = new();
    public void Dispose() => _db.Dispose();

    private async Task<int> RunAsync(int? userId = null)
    {
        await using var ctx = _db.CreateContext();
        var service = new RecurringService(ctx, NullLogger<RecurringService>.Instance);
        return userId is null ? await service.ProcessDueRulesAsync() : await service.ProcessDueRulesForUserAsync(userId.Value);
    }

    private RecurringTransaction AddRule(int userId, int categoryId, int? accountId, DateTime nextDue,
        decimal amount = 499m, string frequency = "Monthly", bool active = true, string name = "Netflix")
    {
        using var ctx = _db.CreateContext();
        var rule = new RecurringTransaction
        {
            UserId = userId, CategoryId = categoryId, CashAccountId = accountId, Name = name, Amount = amount,
            Frequency = frequency, NextDueDate = nextDue, IsActive = active
        };
        ctx.RecurringTransactions.Add(rule);
        ctx.SaveChanges();
        return rule;
    }

    [Theory]
    [InlineData("Daily", 2026, 1, 31, 2026, 2, 1)]
    [InlineData("Weekly", 2026, 1, 31, 2026, 2, 7)]
    [InlineData("Monthly", 2026, 1, 31, 2026, 2, 28)]
    [InlineData("Yearly", 2028, 2, 29, 2029, 2, 28)]
    [InlineData("Unknown", 2026, 3, 15, 2026, 4, 15)]
    public void CalculateNextDueDate(string frequency, int y, int m, int d, int ey, int em, int ed)
    {
        var service = new RecurringService(null!, NullLogger<RecurringService>.Instance);
        Assert.Equal(new DateTime(ey, em, ed), service.CalculateNextDueDate(new DateTime(y, m, d), frequency));
    }

    [Fact]
    public async Task Due_rule_posts_an_expense_on_its_account_and_advances_the_due_date()
    {
        var user = _db.AddUser();
        var cat = _db.AddCategory("Bills");
        var acc = _db.AddAccount(user.Id, 1000m);
        var due = DateTime.Today.AddDays(-1);
        var rule = AddRule(user.Id, cat.Id, acc.Id, due);

        Assert.Equal(1, await RunAsync());

        await using var ctx = _db.CreateContext();
        var tx = Assert.Single(ctx.Transactions);
        Assert.Equal(TransactionTypes.Expense, tx.Type);
        Assert.Equal(499m, tx.Amount);
        Assert.Equal(acc.Id, tx.CashAccountId);
        Assert.Equal(rule.Id, tx.RecurringTransactionId);
        Assert.Equal(due, tx.TransactionDate);

        var alert = Assert.Single(ctx.Alerts);
        Assert.Equal("Recurring", alert.Type);
        Assert.Equal(tx.Id, alert.RelatedTransactionId);

        Assert.Equal(due.AddMonths(1), ctx.RecurringTransactions.Single().NextDueDate);
    }

    [Fact]
    public async Task Running_twice_does_not_post_twice()
    {
        var user = _db.AddUser();
        var cat = _db.AddCategory();
        var acc = _db.AddAccount(user.Id);
        AddRule(user.Id, cat.Id, acc.Id, DateTime.Today);

        Assert.Equal(1, await RunAsync());
        Assert.Equal(0, await RunAsync());

        await using var ctx = _db.CreateContext();
        Assert.Single(ctx.Transactions);
    }

    [Fact]
    public async Task Future_and_inactive_rules_are_left_alone()
    {
        var user = _db.AddUser();
        var cat = _db.AddCategory();
        var acc = _db.AddAccount(user.Id);
        AddRule(user.Id, cat.Id, acc.Id, DateTime.Today.AddDays(1), name: "Future");
        AddRule(user.Id, cat.Id, acc.Id, DateTime.Today.AddDays(-3), active: false, name: "Paused");

        Assert.Equal(0, await RunAsync());

        await using var ctx = _db.CreateContext();
        Assert.Empty(ctx.Transactions);
        Assert.Empty(ctx.Alerts);
    }

    [Fact]
    public async Task Rule_without_account_uses_the_users_first_active_account()
    {
        var user = _db.AddUser();
        var cat = _db.AddCategory();
        _db.AddAccount(user.Id, name: "Closed", isActive: false);
        var first = _db.AddAccount(user.Id, name: "Main");
        _db.AddAccount(user.Id, name: "Other");
        AddRule(user.Id, cat.Id, null, DateTime.Today);

        Assert.Equal(1, await RunAsync());

        await using var ctx = _db.CreateContext();
        Assert.Equal(first.Id, ctx.Transactions.Single().CashAccountId);
        Assert.Equal(first.Id, ctx.RecurringTransactions.Single().CashAccountId);
    }

    [Fact]
    public async Task Rule_for_a_user_with_no_account_creates_a_cash_wallet()
    {
        var user = _db.AddUser();
        var cat = _db.AddCategory();
        AddRule(user.Id, cat.Id, null, DateTime.Today);

        Assert.Equal(1, await RunAsync());

        await using var ctx = _db.CreateContext();
        var wallet = Assert.Single(ctx.CashAccounts);
        Assert.Equal("Cash Wallet", wallet.Name);
        Assert.Equal(wallet.Id, ctx.Transactions.Single().CashAccountId);
    }

    [Fact]
    public async Task ProcessDueRulesForUser_only_touches_that_user()
    {
        var alice = _db.AddUser("alice");
        var bob = _db.AddUser("bob");
        var cat = _db.AddCategory();
        AddRule(alice.Id, cat.Id, _db.AddAccount(alice.Id).Id, DateTime.Today);
        AddRule(bob.Id, cat.Id, _db.AddAccount(bob.Id).Id, DateTime.Today);

        Assert.Equal(1, await RunAsync(alice.Id));

        await using var ctx = _db.CreateContext();
        Assert.Equal(alice.Id, ctx.Transactions.Single().UserId);
    }

    [Fact]
    public async Task Rd_reminder_rule_marks_installments_due_and_posts_no_expense()
    {
        var user = _db.AddUser();
        var cat = _db.AddCategory();
        var acc = _db.AddAccount(user.Id, 5000m);
        var due = DateTime.Today.AddDays(-1);
        var rule = AddRule(user.Id, cat.Id, acc.Id, due, amount: 1000m, name: "RD reminder");

        using (var ctx = _db.CreateContext())
        {
            var rd = new RecurringDeposit
            {
                UserId = user.Id, InstitutionName = "Bank", Name = "Savings RD", MonthlyInstallmentAmount = 1000m,
                OpeningDate = due, FirstInstallmentDate = due, InstallmentDay = due.Day, MaturityDate = due.AddMonths(12),
                TotalExpectedInstallments = 12, CashAccountId = acc.Id, RecurringTransactionId = rule.Id
            };
            rd.Installments.Add(new RDInstallment { InstallmentNumber = 1, DueDate = due, Amount = 1000m, Status = InstallmentStatuses.Scheduled });
            rd.Installments.Add(new RDInstallment { InstallmentNumber = 2, DueDate = due.AddMonths(1), Amount = 1000m, Status = InstallmentStatuses.Scheduled });
            ctx.RecurringDeposits.Add(rd);
            ctx.SaveChanges();
        }

        Assert.Equal(1, await RunAsync());

        await using (var ctx = _db.CreateContext())
        {
            Assert.Empty(ctx.Transactions); // the user pays RD installments from the Investments page
            var statuses = ctx.RDInstallments.OrderBy(i => i.InstallmentNumber).Select(i => i.Status).ToList();
            Assert.Equal(new[] { InstallmentStatuses.Due, InstallmentStatuses.Scheduled }, statuses);
            var alert = Assert.Single(ctx.Alerts);
            Assert.Equal("RD_Due", alert.Type);
            Assert.Equal(due.AddMonths(1), ctx.RecurringTransactions.Single().NextDueDate);
        }
    }

    [Fact]
    public async Task Sip_reminder_rule_does_not_repeat_an_unread_alert()
    {
        var user = _db.AddUser();
        var cat = _db.AddCategory();
        var acc = _db.AddAccount(user.Id, 5000m);
        var rule = AddRule(user.Id, cat.Id, acc.Id, DateTime.Today.AddMonths(-1), amount: 500m, name: "Index Fund SIP");

        using (var ctx = _db.CreateContext())
        {
            var sip = new MutualFundSip
            {
                UserId = user.Id, FundName = "Fund", SchemeName = "Index", MonthlyInstallmentAmount = 500m,
                StartDate = DateTime.Today.AddMonths(-1), PaymentDay = 1, CashAccountId = acc.Id, RecurringTransactionId = rule.Id
            };
            sip.Installments.Add(new SipInstallment
            {
                InstallmentNumber = 1, ScheduledDate = DateTime.Today.AddMonths(-1), InvestmentAmount = 500m,
                CashAccountId = acc.Id, PaymentStatus = InstallmentStatuses.Scheduled
            });
            ctx.MutualFundSips.Add(sip);
            ctx.SaveChanges();
        }

        // First run handles last month's occurrence, second run this month's; the alert is still unread.
        Assert.Equal(1, await RunAsync());
        Assert.Equal(1, await RunAsync());

        await using var check = _db.CreateContext();
        Assert.Empty(check.Transactions);
        Assert.Equal(InstallmentStatuses.Due, check.SipInstallments.Single().PaymentStatus);
        var alert = Assert.Single(check.Alerts);
        Assert.Equal("SIP_Due", alert.Type);
        Assert.Equal(DateTime.Today.AddMonths(1), check.RecurringTransactions.Single().NextDueDate);
    }
}
