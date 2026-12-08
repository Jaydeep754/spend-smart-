using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpendSmart.Data;
using SpendSmart.Models;
using SpendSmart.Services;
using SpendSmart.Infrastructure;

namespace SpendSmart.Controllers;

[Authorize]
public class DashboardController : Controller
{
    private readonly SpendSmartDbContext _db;
    private readonly IBalanceService _balance;

    public DashboardController(SpendSmartDbContext db, IBalanceService balance)
    {
        _db = db;
        _balance = balance;
    }

    public async Task<IActionResult> Index(string? period = "this-month")
    {
        ViewData["Title"] = "Dashboard";
        var userId = User.GetRequiredUserId();
        var now = DateTime.Today;

        // 1. Period Selection boundaries (Section 6)
        DateTime periodStart;
        DateTime periodEnd;
        string periodLabel;

        switch (period?.ToLowerInvariant())
        {
            case "last-month":
                period = "last-month";
                periodStart = (new DateTime(now.Year, now.Month, 1)).AddMonths(-1);
                periodEnd = new DateTime(now.Year, now.Month, 1);
                periodLabel = "Last month";
                break;
            case "last-3-months":
                period = "last-3-months";
                periodStart = (new DateTime(now.Year, now.Month, 1)).AddMonths(-2);
                periodEnd = (new DateTime(now.Year, now.Month, 1)).AddMonths(1);
                periodLabel = "Last 3 months";
                break;
            case "this-year":
                period = "this-year";
                periodStart = new DateTime(now.Year, 1, 1);
                periodEnd = new DateTime(now.Year + 1, 1, 1);
                periodLabel = "This year";
                break;
            case "this-month":
            default:
                period = "this-month";
                periodStart = new DateTime(now.Year, now.Month, 1);
                periodEnd = periodStart.AddMonths(1);
                periodLabel = "This month";
                break;
        }

        var userTransactions = _db.Transactions
            .Include(x => x.Category)
            .Include(x => x.CashAccount)
            .Where(x => x.UserId == userId);

        var periodTransactions = userTransactions
            .Where(x => x.TransactionDate >= periodStart && x.TransactionDate < periodEnd);

        // 2. Income & Expenses for selected period (Cards 2 & 3)
        var periodIncome = await periodTransactions
            .Where(x => x.Type == "Income")
            .SumAsync(x => (decimal?)x.Amount) ?? 0m;

        var periodExpense = await periodTransactions
            .Where(x => x.Type == "Expense")
            .SumAsync(x => (decimal?)x.Amount) ?? 0m;

        var periodInvestments = await periodTransactions
            .Where(x => x.Type == "Investment")
            .SumAsync(x => (decimal?)x.Amount) ?? 0m;

        // 3. Authoritative Cash & Bank Accounts (Card 1 & Account Details Modal)
        // Total Balance = sum of available balances across user's active cash & bank accounts (always current)
        var userAccounts = await _db.CashAccounts
            .Where(a => a.UserId == userId && a.IsActive)
            .OrderBy(a => a.Name)
            .ToListAsync();

        var accountViewModels = new List<CashAccountViewModel>();
        decimal totalLiquidCash = 0m;
        decimal cashWalletBalance = 0m;
        decimal bankAccountsBalance = 0m;

        var flows = await _balance.GetFlowsAsync(userId);
        foreach (var acc in userAccounts)
        {
            var flow = flows.GetValueOrDefault(acc.Id, AccountFlow.Empty);
            var currentBalance = acc.OpeningBalance + flow.Net;

            totalLiquidCash += currentBalance;
            if (acc.AccountType == "Cash Wallet")
            {
                cashWalletBalance += currentBalance;
            }
            else
            {
                bankAccountsBalance += currentBalance;
            }

            accountViewModels.Add(new CashAccountViewModel
            {
                Id = acc.Id,
                Name = acc.Name,
                AccountType = acc.AccountType,
                OpeningBalance = acc.OpeningBalance,
                CurrentBalance = currentBalance,
                Currency = acc.Currency,
                IsActive = acc.IsActive,
                TransactionCount = flow.Count
            });
        }

        // 4. Authoritative Investment Portfolio (Card 4 - always latest valuation)
        var fds = await _db.FixedDeposits
            .Where(f => f.UserId == userId && f.Status == DepositStatuses.Active)
            .ToListAsync();
        var rds = await _db.RecurringDeposits
            .Where(r => r.UserId == userId && r.Status == DepositStatuses.Active)
            .ToListAsync();
        var stocks = await _db.StockInvestments
            .Where(s => s.UserId == userId)
            .ToListAsync();

        var fdPrincipal = fds.Sum(f => f.PrincipalAmount);
        var rdPrincipal = rds.Sum(r => r.TotalPrincipalPaid);
        var stocksPrincipal = stocks.Sum(s => s.InvestmentAmount);
        var totalInvested = fdPrincipal + rdPrincipal + stocksPrincipal;

        var stocksValuation = stocks.Sum(s => s.CurrentEstimatedValue ?? s.InvestmentAmount);
        var currentPortfolioValue = fdPrincipal + rdPrincipal + stocksValuation;

        // 5. Monthly Totals for Income-vs-Expense comparison chart (Past 6 months)
        var monthlyTotals = new List<MonthlyTotal>();
        for (int i = 5; i >= 0; i--)
        {
            var mDate = now.AddMonths(-i);
            var mStart = new DateTime(mDate.Year, mDate.Month, 1);
            var mEnd = mStart.AddMonths(1);

            var mIncome = await _db.Transactions
                .Where(x => x.UserId == userId && x.Type == "Income" && x.TransactionDate >= mStart && x.TransactionDate < mEnd)
                .SumAsync(x => (decimal?)x.Amount) ?? 0m;

            var mExpense = await _db.Transactions
                .Where(x => x.UserId == userId && x.Type == "Expense" && x.TransactionDate >= mStart && x.TransactionDate < mEnd)
                .SumAsync(x => (decimal?)x.Amount) ?? 0m;

            monthlyTotals.Add(new MonthlyTotal(mStart.ToString("MMM yyyy"), mIncome, mExpense));
        }

        // 6. Expense category breakdown for selected period
        var expenseRows = await periodTransactions
            .Where(x => x.Type == "Expense")
            .Select(x => new { Category = x.Category.Name, Color = x.Category.Color, x.Amount })
            .ToListAsync();

        var expenseGroups = expenseRows
            .GroupBy(x => new { x.Category, x.Color })
            .Select(x => new CategoryTotal(x.Key.Category, x.Sum(t => t.Amount), x.Key.Color))
            .OrderByDescending(x => x.Amount)
            .ToList();

        // 7. Compact Recent Transactions (Top 5)
        var recentTransactions = await userTransactions
            .OrderByDescending(x => x.TransactionDate)
            .ThenByDescending(x => x.Id)
            .Take(5)
            .ToListAsync();

        // 8. Alerts & Optional Upcoming Obligations
        var unreadAlerts = await _db.Alerts
            .Where(x => x.UserId == userId && !x.IsRead)
            .OrderByDescending(x => x.CreatedAt)
            .Take(5)
            .ToListAsync();

        var upcomingRecurring = await _db.RecurringTransactions
            .Include(x => x.Category)
            .Where(x => x.UserId == userId && x.IsActive && x.NextDueDate <= now.AddDays(7))
            .OrderBy(x => x.NextDueDate)
            .Take(3)
            .ToListAsync();

        var upcomingFDs = await _db.FixedDeposits
            .Where(f => f.UserId == userId && f.Status == DepositStatuses.Active && f.MaturityDate <= now.AddDays(60))
            .OrderBy(f => f.MaturityDate)
            .Take(2)
            .ToListAsync();

        var upcomingRDs = await _db.RDInstallments
            .Include(i => i.RecurringDeposit)
            .Where(i => i.RecurringDeposit.UserId == userId && (i.Status == InstallmentStatuses.Due || i.Status == InstallmentStatuses.Scheduled) && i.DueDate <= now.AddDays(30))
            .OrderBy(i => i.DueDate)
            .Take(2)
            .ToListAsync();

        var model = new DashboardViewModel
        {
            Income = periodIncome,
            Expense = periodExpense,
            AvailableCash = totalLiquidCash,
            InvestmentContributionsThisMonth = periodInvestments,
            TotalInvestedPrincipal = totalInvested,
            CurrentPortfolioValue = currentPortfolioValue,
            SelectedPeriod = period,
            SelectedPeriodLabel = periodLabel,
            CashWalletBalance = cashWalletBalance,
            BankAccountsBalance = bankAccountsBalance,
            Accounts = accountViewModels,
            TotalAccountsCount = userAccounts.Count,
            RecentTransactions = recentTransactions,
            ExpenseByCategory = expenseGroups,
            MonthlyTotals = monthlyTotals,
            Alerts = unreadAlerts,
            UpcomingRecurring = upcomingRecurring,
            UpcomingFDMaturities = upcomingFDs,
            UpcomingRDInstallments = upcomingRDs
        };

        return View(model);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DismissAlert(int id)
    {
        var userId = User.GetRequiredUserId();
        var alert = await _db.Alerts.SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId);
        if (alert is not null)
        {
            alert.IsRead = true;
            await _db.SaveChangesAsync();
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DismissAllAlerts()
    {
        var userId = User.GetRequiredUserId();
        var alerts = await _db.Alerts.Where(x => x.UserId == userId && !x.IsRead).ToListAsync();
        foreach (var alert in alerts)
        {
            alert.IsRead = true;
        }
        await _db.SaveChangesAsync();

        return RedirectToAction(nameof(Index));
    }
}
