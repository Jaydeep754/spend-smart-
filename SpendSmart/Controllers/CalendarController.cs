using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpendSmart.Data;
using SpendSmart.Models;
using SpendSmart.Infrastructure;

namespace SpendSmart.Controllers;

[Authorize]
public sealed class CalendarController : Controller
{
    private readonly SpendSmartDbContext _db;
    public CalendarController(SpendSmartDbContext db) => _db = db;

    public async Task<IActionResult> Index(int? year)
    {
        var selectedYear = year ?? DateTime.Today.Year;
        if (!IsValidYear(selectedYear)) return RedirectToAction(nameof(Index), new { year = DateTime.Today.Year });
        ViewBag.Year = selectedYear;
        return View(await UserTransactions().Where(x => x.TransactionDate.Year == selectedYear)
            .OrderBy(x => x.TransactionDate).ThenBy(x => x.Id).ToListAsync());
    }

    public async Task<IActionResult> Month(int year, int month)
    {
        // The view builds new DateTime(year, month, 1), which throws outside 1..9999.
        if (!IsValidYear(year)) return RedirectToAction(nameof(Index), new { year = DateTime.Today.Year });
        if (month is < 1 or > 12) return RedirectToAction(nameof(Index), new { year });
        ViewBag.Year = year;
        ViewBag.Month = month;
        return View(await UserTransactions()
            .Where(x => x.TransactionDate.Year == year && x.TransactionDate.Month == month)
            .OrderBy(x => x.TransactionDate).ThenBy(x => x.Id).ToListAsync());
    }

    private static bool IsValidYear(int year) => year is >= 2000 and <= 2100;

    private IQueryable<Transaction> UserTransactions()
    {
        var userId = User.GetRequiredUserId();
        return _db.Transactions.Include(x => x.Category).Where(x => x.UserId == userId);
    }
}
