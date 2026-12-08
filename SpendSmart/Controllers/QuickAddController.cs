using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpendSmart.Data;
using SpendSmart.Infrastructure;
using SpendSmart.Services;

namespace SpendSmart.Controllers;

/// <summary>
/// Live preview for the one-line quick-add box on the Transactions page.
/// Saving does NOT happen here: the page posts the parsed fields to Transactions/Create,
/// so balance checks, account locks and budget alerts all apply as for the full form.
/// </summary>
[Authorize]
public sealed class QuickAddController : Controller
{
    private readonly SpendSmartDbContext _db;
    public QuickAddController(SpendSmartDbContext db) => _db = db;

    // GET /QuickAdd/Parse?text=250+food+lunch  (read-only)
    [HttpGet]
    public async Task<IActionResult> Parse(string? text)
    {
        var userId = User.GetRequiredUserId();

        var categories = await _db.Categories.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.Id).ToListAsync();
        var accounts = await _db.CashAccounts.AsNoTracking()
            .Where(a => a.UserId == userId && a.IsActive).OrderBy(a => a.Id).ToListAsync();

        // Default account = the one used most recently for a normal income/expense.
        var lastAccountId = await _db.Transactions.AsNoTracking()
            .Where(t => t.UserId == userId && t.CashAccountId != null &&
                        (t.Type == Models.TransactionTypes.Income || t.Type == Models.TransactionTypes.Expense))
            .OrderByDescending(t => t.Id)
            .Select(t => t.CashAccountId)
            .FirstOrDefaultAsync();

        var r = QuickEntryParser.Parse(text, categories, accounts, lastAccountId, DateTime.Today);
        return Json(new
        {
            valid = r.IsValid,
            errors = r.Errors,
            amount = r.Amount,
            type = r.Type,
            categoryName = r.CategoryName,
            categoryGuessed = r.CategoryGuessed,
            accountId = r.AccountId,
            accountName = r.AccountName,
            date = r.Date.ToString("yyyy-MM-dd"),
            dateLabel = r.Date == DateTime.Today ? "today"
                : r.Date == DateTime.Today.AddDays(-1) ? "yesterday"
                : r.Date.ToString("dd MMM yyyy"),
            title = r.Title
        });
    }
}
