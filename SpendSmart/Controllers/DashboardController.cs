using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpendSmart.Data;
using SpendSmart.Models;

namespace SpendSmart.Controllers;

[Authorize]
public class DashboardController : Controller
{
    private readonly SpendSmartDbContext _db;

    public DashboardController(SpendSmartDbContext db) => _db = db;

    public async Task<IActionResult> Index()
    {
        ViewData["Title"] = "Dashboard";
        var userId = int.Parse(User.FindFirst(ClaimTypes.NameIdentifier)!.Value);
        var transactions = _db.Transactions.Include(x => x.Category).Where(x => x.UserId == userId);
        var start = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        var monthTransactions = transactions.Where(x => x.TransactionDate >= start && x.TransactionDate < start.AddMonths(1));
        
        var expenseRows = await monthTransactions.Where(x => x.Type == "Expense")
            .Select(x => new { Category = x.Category.Name, Color = x.Category.Color, x.Amount })
            .ToListAsync();
        var expenseGroups = expenseRows
            .GroupBy(x => new { x.Category, x.Color })
            .Select(x => new CategoryTotal(x.Key.Category, x.Sum(t => t.Amount), x.Key.Color))
            .OrderByDescending(x => x.Amount)
            .ToList();

        var incomeRows = await monthTransactions.Where(x => x.Type == "Income")
            .Select(x => new { Category = x.Category.Name, Color = x.Category.Color, x.Amount }).ToListAsync();

        var unreadAlerts = await _db.Alerts
            .Where(x => x.UserId == userId && !x.IsRead)
            .OrderByDescending(x => x.CreatedAt)
            .Take(5)
            .ToListAsync();

        var upcomingRecurring = await _db.RecurringTransactions
            .Include(x => x.Category)
            .Where(x => x.UserId == userId && x.IsActive && x.NextDueDate <= DateTime.Today.AddDays(7))
            .OrderBy(x => x.NextDueDate)
            .Take(5)
            .ToListAsync();

        var model = new DashboardViewModel
        {
            Income = await monthTransactions.Where(x => x.Type == "Income").SumAsync(x => (decimal?)x.Amount) ?? 0,
            Expense = await monthTransactions.Where(x => x.Type == "Expense").SumAsync(x => (decimal?)x.Amount) ?? 0,
            RecentTransactions = await transactions.OrderByDescending(x => x.TransactionDate).ThenByDescending(x => x.Id).Take(5).ToListAsync(),
            ExpenseByCategory = expenseGroups,
            IncomeInsights = incomeRows.GroupBy(x => new { x.Category, x.Color }).Select(x => new InsightTotal(x.Key.Category, x.Sum(t => t.Amount), ModelPercentage(x.Sum(t => t.Amount), incomeRows.Sum(t => t.Amount)), x.Key.Color)).OrderByDescending(x => x.Amount).ToList(),
            ExpenseInsights = expenseRows.GroupBy(x => new { x.Category, x.Color }).Select(x => new InsightTotal(x.Key.Category, x.Sum(t => t.Amount), ModelPercentage(x.Sum(t => t.Amount), expenseRows.Sum(t => t.Amount)), x.Key.Color)).OrderByDescending(x => x.Amount).ToList(),
            Alerts = unreadAlerts,
            UpcomingRecurring = upcomingRecurring
        };

        return View(model);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DismissAlert(int id)
    {
        var userId = int.Parse(User.FindFirst(ClaimTypes.NameIdentifier)!.Value);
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
        var userId = int.Parse(User.FindFirst(ClaimTypes.NameIdentifier)!.Value);
        var alerts = await _db.Alerts.Where(x => x.UserId == userId && !x.IsRead).ToListAsync();
        foreach (var alert in alerts)
        {
            alert.IsRead = true;
        }
        await _db.SaveChangesAsync();

        return RedirectToAction(nameof(Index));
    }

    private static decimal ModelPercentage(decimal amount, decimal total) => total == 0 ? 0 : Math.Round(amount / total * 100, 1);
}
