using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpendSmart.Data;
using SpendSmart.Models;

namespace SpendSmart.Controllers;

[Microsoft.AspNetCore.Authorization.Authorize]
public class ReportsController : Controller
{
    private readonly SpendSmartDbContext _db;
    public ReportsController(SpendSmartDbContext db) => _db = db;

    public async Task<IActionResult> Monthly(int year, int month)
    {
        if (year < 2000 || month is < 1 or > 12) return BadRequest("Choose a valid year and month.");
        var userId = int.Parse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)!.Value);
        var from = new DateTime(year, month, 1);
        var to = from.AddMonths(1);
        var transactions = await _db.Transactions.Include(x => x.Category)
            .Where(x => x.UserId == userId && x.TransactionDate >= from && x.TransactionDate < to)
            .OrderByDescending(x => x.TransactionDate).ToListAsync();
        ViewData["Title"] = "Monthly report";
        return View(new DashboardViewModel
        {
            Income = transactions.Where(x => x.Type == "Income").Sum(x => x.Amount),
            Expense = transactions.Where(x => x.Type == "Expense").Sum(x => x.Amount),
            RecentTransactions = transactions,
            ExpenseByCategory = transactions.Where(x => x.Type == "Expense")
                .GroupBy(x => new { x.Category.Name, x.Category.Color })
                .Select(x => new CategoryTotal(x.Key.Name, x.Sum(t => t.Amount), x.Key.Color))
                .OrderByDescending(x => x.Amount)
                .ToList()
        });
    }
}
