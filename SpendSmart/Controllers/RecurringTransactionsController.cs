using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpendSmart.Data;
using SpendSmart.Models;
using SpendSmart.Services;

namespace SpendSmart.Controllers;

[Authorize]
public sealed class RecurringTransactionsController : Controller
{
    private static readonly string[] SupportedFrequencies = ["Daily", "Weekly", "Monthly", "Yearly"];
    private readonly SpendSmartDbContext _db;
    private readonly IRecurringService _recurringService;
    private readonly ILogger<RecurringTransactionsController> _logger;

    public RecurringTransactionsController(
        SpendSmartDbContext db,
        IRecurringService recurringService,
        ILogger<RecurringTransactionsController> logger)
    {
        _db = db;
        _recurringService = recurringService;
        _logger = logger;
    }

    // GET: /RecurringTransactions or /Recurring
    public async Task<IActionResult> Index()
    {
        var (userId, hasPermission) = await VerifyUserPermissionsAsync();
        if (!hasPermission) return Forbid();

        await LoadCategoriesAsync();
        ViewBag.RecentAlerts = await _db.Alerts
            .Where(x => x.UserId == userId && x.Type == "Recurring")
            .OrderByDescending(x => x.CreatedAt)
            .Take(5)
            .ToListAsync();

        var rules = await GetUserRulesAsync(userId);
        return View(rules);
    }

    // POST: /RecurringTransactions/Create
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(RecurringTransactionViewModel model)
    {
        var (userId, hasPermission) = await VerifyUserPermissionsAsync();
        if (!hasPermission) return Forbid();

        // 1. Validate data
        if (string.IsNullOrWhiteSpace(model.Name))
            ModelState.AddModelError(nameof(model.Name), "Enter a descriptive name for the recurring expense (e.g. House Rent).");
        else if (model.Name.Trim().Length > 200)
            ModelState.AddModelError(nameof(model.Name), "The recurring expense name cannot exceed 200 characters.");

        if (model.Amount <= 0)
            ModelState.AddModelError(nameof(model.Amount), "The recurring amount must be greater than ₹0.00.");

        if (!SupportedFrequencies.Contains(model.Frequency, StringComparer.OrdinalIgnoreCase))
            ModelState.AddModelError(nameof(model.Frequency), "Choose a supported frequency: Daily, Weekly, Monthly, or Yearly.");

        var category = await _db.Categories.SingleOrDefaultAsync(x =>
            x.Id == model.CategoryId && x.Type == "Expense" && x.IsActive);
        if (category is null)
            ModelState.AddModelError(nameof(model.CategoryId), "Choose a valid active expense category.");

        if (model.NextDueDate.Date < DateTime.Today.AddYears(-1))
            ModelState.AddModelError(nameof(model.NextDueDate), "The next due date cannot be more than a year in the past.");

        if (!ModelState.IsValid)
        {
            await LoadCategoriesAsync();
            ViewBag.RecentAlerts = await _db.Alerts
                .Where(x => x.UserId == userId && x.Type == "Recurring")
                .OrderByDescending(x => x.CreatedAt)
                .Take(5)
                .ToListAsync();
            return View(nameof(Index), await GetUserRulesAsync(userId));
        }

        // 2. Save rule to SQL Server
        var frequency = SupportedFrequencies.Single(x => x.Equals(model.Frequency, StringComparison.OrdinalIgnoreCase));
        var newRule = new RecurringTransaction
        {
            Name = model.Name.Trim(),
            Amount = model.Amount,
            Frequency = frequency,
            NextDueDate = model.NextDueDate.Date,
            CategoryId = category!.Id,
            UserId = userId,
            IsActive = true
        };

        _db.RecurringTransactions.Add(newRule);
        await _db.SaveChangesAsync();

        _logger.LogInformation("User {UserId} created recurring rule '{Name}' for ₹{Amount} ({Frequency}), next due {NextDueDate:yyyy-MM-dd}.",
            userId, newRule.Name, newRule.Amount, newRule.Frequency, newRule.NextDueDate);

        // 3. If due today or in past, automatically trigger processing so transaction and alert are created immediately!
        if (newRule.NextDueDate <= DateTime.Today)
        {
            var processed = await _recurringService.ProcessDueRulesForUserAsync(userId);
            if (processed > 0)
            {
                TempData["Success"] = $"Recurring payment '{newRule.Name}' created and immediately posted! Transaction and alert have been generated.";
                return RedirectToAction(nameof(Index));
            }
        }

        TempData["Success"] = $"Recurring payment '{newRule.Name}' for ₹{newRule.Amount:N2} ({newRule.Frequency}) created successfully. Next due: {newRule.NextDueDate:dd MMM yyyy}.";
        return RedirectToAction(nameof(Index));
    }

    // POST: /RecurringTransactions/Toggle/5
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Toggle(int id)
    {
        var (userId, hasPermission) = await VerifyUserPermissionsAsync();
        if (!hasPermission) return Forbid();

        var item = await _db.RecurringTransactions
            .SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId);
        if (item is null) return NotFound();

        item.IsActive = !item.IsActive;
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Recurring payment '{item.Name}' is now {(item.IsActive ? "Active" : "Paused")}.";
        return RedirectToAction(nameof(Index));
    }

    // POST: /RecurringTransactions/Delete/5
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var (userId, hasPermission) = await VerifyUserPermissionsAsync();
        if (!hasPermission) return Forbid();

        var item = await _db.RecurringTransactions
            .SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId);
        if (item is null) return NotFound();

        // 1. Find all auto-posted transactions created by this recurring payment rule
        var relatedTransactions = await _db.Transactions
            .Where(x => x.UserId == userId && 
                       (x.RecurringTransactionId == item.Id || 
                       (x.RecurringTransactionId == null && x.Description == item.Name && x.Remarks.Contains("recurring"))))
            .ToListAsync();

        var txIds = relatedTransactions.Select(t => t.Id).ToList();

        // 2. Remove all alerts tied to these transactions or this recurring payment
        var relatedAlerts = await _db.Alerts
            .Where(x => x.UserId == userId && 
                       ((x.RelatedTransactionId.HasValue && txIds.Contains(x.RelatedTransactionId.Value)) ||
                        (x.Type == "Recurring" && x.Title.Contains(item.Name))))
            .ToListAsync();

        if (relatedAlerts.Count > 0)
        {
            _db.Alerts.RemoveRange(relatedAlerts);
        }

        // 3. Remove all auto-generated transactions so they disappear from history and dashboard
        if (relatedTransactions.Count > 0)
        {
            _db.Transactions.RemoveRange(relatedTransactions);
        }

        // 4. Delete the recurring payment schedule
        _db.RecurringTransactions.Remove(item);
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Recurring payment '{item.Name}' was cancelled/deleted and its auto-recorded transaction(s) have been removed from your history.";
        return RedirectToAction(nameof(Index));
    }

    // POST: /RecurringTransactions/ProcessNow
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ProcessNow()
    {
        var (userId, hasPermission) = await VerifyUserPermissionsAsync();
        if (!hasPermission) return Forbid();

        var processed = await _recurringService.ProcessDueRulesForUserAsync(userId);
        if (processed > 0)
        {
            TempData["Success"] = $"Checked scheduled payments: {processed} recurring expense(s) were due, posted to your history, and alerts created!";
        }
        else
        {
            TempData["Info"] = "Checked scheduled payments: No recurring payments are currently due today.";
        }

        return RedirectToAction(nameof(Index));
    }

    // POST: /RecurringTransactions/DismissAlert/5
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DismissAlert(int id)
    {
        var (userId, hasPermission) = await VerifyUserPermissionsAsync();
        if (!hasPermission) return Forbid();

        var alert = await _db.Alerts.SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId);
        if (alert is not null)
        {
            alert.IsRead = true;
            await _db.SaveChangesAsync();
        }

        return RedirectToAction(nameof(Index));
    }

    private async Task<(int UserId, bool HasPermission)> VerifyUserPermissionsAsync()
    {
        var claimValue = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(claimValue) || !int.TryParse(claimValue, out var userId))
            return (0, false);

        var user = await _db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == userId);
        if (user is null || user.IsSuspended)
            return (userId, false);

        return (userId, true);
    }

    private async Task<List<RecurringTransaction>> GetUserRulesAsync(int userId) =>
        await _db.RecurringTransactions
            .Include(x => x.Category)
            .Where(x => x.UserId == userId)
            .OrderBy(x => x.NextDueDate)
            .ThenBy(x => x.Name)
            .ToListAsync();

    private async Task LoadCategoriesAsync() =>
        ViewBag.Categories = await _db.Categories
            .Where(x => x.Type == "Expense" && x.IsActive)
            .OrderBy(x => x.Name)
            .ToListAsync();
}
