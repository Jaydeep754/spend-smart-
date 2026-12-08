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
        await LoadAccountsAsync(userId);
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

        var account = await ResolveAccountAsync(userId, model.CashAccountId, model.SelectedAccountChoice, model.CustomAccountName, model.CustomAccountType);
        if (account is null)
        {
            ModelState.AddModelError(nameof(model.CashAccountId), "Please select or enter a valid bank account or cash wallet.");
        }

        if (!ModelState.IsValid)
        {
            // Drop a wallet the resolver staged for this form, so it isn't saved by a later SaveChanges.
            if (account is not null && _db.Entry(account).State == EntityState.Added)
                _db.Entry(account).State = EntityState.Detached;
            await LoadCategoriesAsync();
            await LoadAccountsAsync(userId);
            ViewBag.RecentAlerts = await _db.Alerts
                .Where(x => x.UserId == userId && x.Type == "Recurring")
                .OrderByDescending(x => x.CreatedAt)
                .Take(5)
                .ToListAsync();
            return View(nameof(Index), await GetUserRulesAsync(userId));
        }

        // 2. Save rule to SQL Server with linked bank/cash account
        var frequency = SupportedFrequencies.Single(x => x.Equals(model.Frequency, StringComparison.OrdinalIgnoreCase));
        var newRule = new RecurringTransaction
        {
            Name = model.Name.Trim(),
            Amount = model.Amount,
            Frequency = frequency,
            NextDueDate = model.NextDueDate.Date,
            CategoryId = category!.Id,
            UserId = userId,
            CashAccount = account!,
            IsActive = true
        };

        _db.RecurringTransactions.Add(newRule);
        await _db.SaveChangesAsync();

        _logger.LogInformation("User {UserId} created recurring rule '{Name}' for ₹{Amount} ({Frequency}) linked to Account '{AccountName}' (#{AccountId}), next due {NextDueDate:yyyy-MM-dd}.",
            userId, newRule.Name, newRule.Amount, newRule.Frequency, account.Name, account.Id, newRule.NextDueDate);

        // 3. If due today or in past, automatically trigger processing so transaction and alert are created immediately!
        if (newRule.NextDueDate <= DateTime.Today)
        {
            var processed = await _recurringService.ProcessDueRulesForUserAsync(userId);
            if (processed > 0)
            {
                TempData["Success"] = $"Recurring payment '{newRule.Name}' created and deducted ₹{newRule.Amount:N2} from {account.Name}! Transaction and alert recorded.";
                return RedirectToAction(nameof(Index));
            }
        }

        TempData["Success"] = $"Recurring payment '{newRule.Name}' for ₹{newRule.Amount:N2} ({newRule.Frequency}) linked to {account.Name} created successfully. Next due: {newRule.NextDueDate:dd MMM yyyy}.";
        return RedirectToAction(nameof(Index));
    }

    // POST: /RecurringTransactions/UpdateAccount
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateAccount(int id, string? selectedAccountChoice, string? customAccountName, string? customAccountType, int? cashAccountId)
    {
        var (userId, hasPermission) = await VerifyUserPermissionsAsync();
        if (!hasPermission) return Forbid();

        var item = await _db.RecurringTransactions.SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId);
        if (item is null) return NotFound();

        var account = await ResolveAccountAsync(userId, cashAccountId, selectedAccountChoice, customAccountName, customAccountType);
        if (account is null)
        {
            TempData["Error"] = "Could not link account: Please select a valid bank or wallet.";
            return RedirectToAction(nameof(Index));
        }

        item.CashAccount = account;
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Updated payment source for '{item.Name}' to '{account.Name}'. All future payments will be deducted from this account.";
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

        // Rules owned by an SIP or RD are referenced by those records (FK constraints) and their
        // payment transactions are referenced by installments; deleting here would crash.
        var linkedToSip = await _db.MutualFundSips.AnyAsync(x => x.RecurringTransactionId == item.Id);
        var linkedToRd = await _db.RecurringDeposits.AnyAsync(x => x.RecurringTransactionId == item.Id);
        if (linkedToSip || linkedToRd)
        {
            TempData["Error"] = $"'{item.Name}' is the schedule of {(linkedToSip ? "an SIP" : "a Recurring Deposit")}. Stop or delete it from the Investments page instead.";
            return RedirectToAction(nameof(Index));
        }

        // Cancelling a schedule must NOT erase payments that really happened: past auto-posted
        // transactions stay in history (and in account balances); we only unlink them from the rule.
        var postedTransactions = await _db.Transactions
            .Where(x => x.UserId == userId && x.RecurringTransactionId == item.Id)
            .ToListAsync();
        foreach (var tx in postedTransactions)
            tx.RecurringTransactionId = null;

        _db.RecurringTransactions.Remove(item);
        await _db.SaveChangesAsync();

        TempData["Success"] = postedTransactions.Count > 0
            ? $"Recurring payment '{item.Name}' was cancelled. No future payments will be posted; its {postedTransactions.Count} past payment(s) stay in your history."
            : $"Recurring payment '{item.Name}' was cancelled.";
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
        if (User.GetUserId() is not int userId)
            return (0, false);

        var user = await _db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == userId);
        if (user is null || user.IsSuspended)
            return (userId, false);

        return (userId, true);
    }

    private async Task<List<RecurringTransaction>> GetUserRulesAsync(int userId) =>
        await _db.RecurringTransactions
            .Include(x => x.Category)
            .Include(x => x.CashAccount)
            .Where(x => x.UserId == userId)
            .OrderBy(x => x.NextDueDate)
            .ThenBy(x => x.Name)
            .ToListAsync();

    private async Task LoadCategoriesAsync() =>
        ViewBag.Categories = await _db.Categories
            .Where(x => x.Type == "Expense" && x.IsActive)
            .OrderBy(x => x.Name)
            .ToListAsync();

    private async Task LoadAccountsAsync(int userId)
    {
        var accounts = await _db.CashAccounts
            .Where(x => x.UserId == userId && x.IsActive)
            .OrderBy(x => x.Name)
            .ToListAsync();

        if (accounts.Count == 0)
        {
            var defaultWallet = new CashAccount
            {
                UserId = userId,
                Name = "Cash Wallet",
                AccountType = "Cash Wallet",
                OpeningBalance = 0m,
                Currency = "INR",
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };
            _db.CashAccounts.Add(defaultWallet);
            await _db.SaveChangesAsync();
            accounts = [defaultWallet];
        }

        ViewBag.CashAccounts = accounts;
    }

    private async Task<CashAccount?> ResolveAccountAsync(
        int userId,
        int? cashAccountId,
        string? selectedAccountChoice,
        string? customAccountName,
        string? customAccountType)
    {
        CashAccount? account = null;

        if (!string.IsNullOrWhiteSpace(selectedAccountChoice))
        {
            if (selectedAccountChoice.StartsWith("ACC:") && int.TryParse(selectedAccountChoice[4..], out var accId))
            {
                account = await _db.CashAccounts.SingleOrDefaultAsync(a => a.Id == accId && a.UserId == userId && a.IsActive);
            }
            else if (selectedAccountChoice.StartsWith("TOP:"))
            {
                var parts = selectedAccountChoice.Split(':');
                if (parts.Length >= 3)
                {
                    var bankName = parts[1].Trim();
                    var bankType = parts[2].Trim();

                    account = await _db.CashAccounts.FirstOrDefaultAsync(a => a.UserId == userId && a.Name.ToLower() == bankName.ToLower() && a.IsActive);
                    if (account is null)
                    {
                        account = new CashAccount
                        {
                            UserId = userId,
                            Name = bankName,
                            AccountType = bankType,
                            OpeningBalance = 0m,
                            Currency = "INR",
                            IsActive = true,
                            CreatedAt = DateTime.UtcNow
                        };
                        _db.CashAccounts.Add(account); // staged: saved with the transaction, discarded if the form is invalid
                    }
                }
            }
            else if (selectedAccountChoice == "OTHER")
            {
                if (string.IsNullOrWhiteSpace(customAccountName) || customAccountName.Trim().Length < 2)
                {
                    ModelState.AddModelError("CustomAccountName", "Please enter a valid bank or wallet name (minimum 2 characters).");
                    return null;
                }

                var customName = customAccountName.Trim();
                var customType = string.IsNullOrWhiteSpace(customAccountType) ? "Savings Bank" : customAccountType.Trim();

                account = await _db.CashAccounts.FirstOrDefaultAsync(a => a.UserId == userId && a.Name.ToLower() == customName.ToLower() && a.IsActive);
                if (account is null)
                {
                    account = new CashAccount
                    {
                        UserId = userId,
                        Name = customName,
                        AccountType = customType,
                        OpeningBalance = 0m,
                        Currency = "INR",
                        IsActive = true,
                        CreatedAt = DateTime.UtcNow
                    };
                    _db.CashAccounts.Add(account); // staged: saved with the transaction, discarded if the form is invalid
                }
            }
        }

        if (account is null && cashAccountId.HasValue)
        {
            account = await _db.CashAccounts.SingleOrDefaultAsync(a => a.Id == cashAccountId.Value && a.UserId == userId && a.IsActive);
        }

        if (account is null)
        {
            account = await _db.CashAccounts.Where(a => a.UserId == userId && a.IsActive).OrderBy(a => a.Id).FirstOrDefaultAsync();
        }

        if (account is null)
        {
            account = new CashAccount
            {
                UserId = userId,
                Name = "Cash Wallet",
                AccountType = "Cash Wallet",
                OpeningBalance = 0m,
                Currency = "INR",
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };
            _db.CashAccounts.Add(account); // staged: saved with the transaction, discarded if the form is invalid
        }

        return account;
    }
}
