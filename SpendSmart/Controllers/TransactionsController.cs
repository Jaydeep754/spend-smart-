using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpendSmart.Data;
using SpendSmart.Models;
using SpendSmart.Services;
using SpendSmart.Infrastructure;

namespace SpendSmart.Controllers;

[Microsoft.AspNetCore.Authorization.Authorize]
public class TransactionsController : Controller
{
    private readonly SpendSmartDbContext _db;
    private readonly IEmailSender _emailSender;
    private readonly ILogger<TransactionsController> _logger;
    private readonly IBalanceService _balance;

    public TransactionsController(SpendSmartDbContext db, IEmailSender emailSender, ILogger<TransactionsController> logger, IBalanceService balance)
    {
        _db = db;
        _emailSender = emailSender;
        _logger = logger;
        _balance = balance;
    }

    public async Task<IActionResult> Index(string? type = null, string? period = null)
    {
        var userId = User.GetRequiredUserId();
        await LoadFormDropdownsAsync(userId);

        var query = _db.Transactions
            .Include(x => x.Category)
            .Include(x => x.CashAccount)
            .Where(x => x.UserId == userId);

        if (!string.IsNullOrWhiteSpace(type))
        {
            query = query.Where(x => x.Type == type);
        }

        if (!string.IsNullOrWhiteSpace(period))
        {
            var now = DateTime.Today;
            DateTime? pStart = null;
            DateTime? pEnd = null;

            switch (period.ToLowerInvariant())
            {
                case "last-month":
                    pStart = (new DateTime(now.Year, now.Month, 1)).AddMonths(-1);
                    pEnd = new DateTime(now.Year, now.Month, 1);
                    break;
                case "last-3-months":
                    pStart = (new DateTime(now.Year, now.Month, 1)).AddMonths(-2);
                    pEnd = (new DateTime(now.Year, now.Month, 1)).AddMonths(1);
                    break;
                case "this-year":
                    pStart = new DateTime(now.Year, 1, 1);
                    pEnd = new DateTime(now.Year + 1, 1, 1);
                    break;
                case "this-month":
                default:
                    pStart = new DateTime(now.Year, now.Month, 1);
                    pEnd = pStart.Value.AddMonths(1);
                    break;
            }

            if (pStart.HasValue && pEnd.HasValue)
            {
                query = query.Where(x => x.TransactionDate >= pStart.Value && x.TransactionDate < pEnd.Value);
            }
        }

        ViewBag.FilterType = type;
        ViewBag.FilterPeriod = period;

        var transactions = await query
            .OrderByDescending(x => x.TransactionDate)
            .ThenByDescending(x => x.Id)
            .ToListAsync();

        return View(transactions);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(
        TransactionViewModel model,
        string? SelectedAccountChoice,
        string? CustomAccountName,
        string? CustomAccountType,
        decimal? CustomOpeningBalance)
    {
        var currentUserId = User.GetRequiredUserId();
        // FirstOrDefault: category names are not unique in the DB, SingleOrDefault would throw on duplicates.
        var category = await _db.Categories
            .Where(x => x.Name == model.CategoryName && x.Type == model.Type && x.IsActive)
            .OrderBy(x => x.Id)
            .FirstOrDefaultAsync();
        if (category is null) ModelState.AddModelError(nameof(model.CategoryName), "Choose a valid category for this transaction type.");

        // Resolve Cash / Bank Account (existing, top bank preset, or custom bank name)
        var account = await ResolveAccountAsync(currentUserId, model.CashAccountId, SelectedAccountChoice, CustomAccountName, CustomAccountType, CustomOpeningBalance);
        if (account is null)
        {
            ModelState.AddModelError(nameof(model.CashAccountId), "Please select or enter a valid bank or wallet.");
        }

        // Only plain income/expense can be entered here (transfers and investments have their own pages).
        if (model.Type is not (TransactionTypes.Income or TransactionTypes.Expense))
            ModelState.AddModelError(nameof(model.Type), "Choose Income or Expense.");

        // Lock the account until the insert is saved so two quick submits can't both pass the check.
        using var accountLock = account is null || IsStaged(account) ? null : await _balance.LockAccountsAsync(account.Id);

        // Authoritative Cash Balance Check for Expenses
        if (model.Type == TransactionTypes.Expense && account is not null)
        {
            var availableBalance = IsStaged(account) ? account.OpeningBalance : await _balance.GetBalanceAsync(currentUserId, account.Id);

            if (availableBalance < model.Amount)
            {
                var errorMsg = $"Insufficient funds in '{account.Name}'. Available balance: ₹{availableBalance:N2}, but requested expense: ₹{model.Amount:N2}.";
                ModelState.AddModelError(nameof(model.Amount), errorMsg);
                ModelState.AddModelError(string.Empty, errorMsg);
                TempData["Error"] = errorMsg;
            }
        }

        if (!ModelState.IsValid)
        {
            DiscardStagedAccount(account);
            await LoadFormDropdownsAsync(currentUserId, model.CategoryId, account?.Id);
            var txs = await _db.Transactions
                .Include(x => x.Category)
                .Include(x => x.CashAccount)
                .Where(x => x.UserId == currentUserId)
                .OrderByDescending(x => x.TransactionDate)
                .ToListAsync();
            return View(nameof(Index), txs);
        }

        var transaction = new Transaction
        {
            Amount = model.Amount,
            Type = model.Type,
            CategoryId = category!.Id,
            CashAccount = account!,
            Description = string.IsNullOrWhiteSpace(model.Description) ? category.Name : model.Description.Trim(),
            Remarks = (model.Remarks ?? "").Trim(),
            TransactionDate = model.TransactionDate,
            UserId = currentUserId
        };

        _db.Transactions.Add(transaction);
        await _db.SaveChangesAsync();

        TempData["Success"] = $"{model.Type} of ₹{model.Amount:N2} recorded successfully in '{account.Name}'.";

        // If this is an expense transaction, check if it pushes budget over 90%
        if (model.Type == "Expense")
        {
            await CheckBudgetThresholdAsync(currentUserId, category.Id, model.TransactionDate, transaction.Id);
        }

        return RedirectToAction(nameof(Index));
    }

    public async Task<IActionResult> Details(int id)
    {
        var userId = User.GetRequiredUserId();
        var transaction = await _db.Transactions
            .Include(x => x.Category)
            .Include(x => x.CashAccount)
            .SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId);
        return transaction is null ? NotFound() : View(transaction);
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var currentUserId = User.GetRequiredUserId();
        var transaction = await _db.Transactions
            .Include(x => x.Category)
            .Include(x => x.CashAccount)
            .SingleOrDefaultAsync(x => x.Id == id && x.UserId == currentUserId);
        if (transaction is null) return NotFound();
        if (await GetEditBlockReasonAsync(transaction) is string reason)
        {
            TempData["Error"] = reason;
            return RedirectToAction(nameof(Details), new { id });
        }

        await LoadFormDropdownsAsync(currentUserId, transaction.CategoryId, transaction.CashAccountId);
        return View(new TransactionViewModel
        {
            Id = transaction.Id,
            Amount = transaction.Amount,
            Type = transaction.Type,
            CategoryId = transaction.CategoryId,
            CategoryName = transaction.Category.Name,
            CashAccountId = transaction.CashAccountId,
            CashAccountName = transaction.CashAccount?.Name,
            Description = transaction.Description,
            Remarks = transaction.Remarks,
            TransactionDate = transaction.TransactionDate
        });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(
        TransactionViewModel model,
        string? SelectedAccountChoice,
        string? CustomAccountName,
        string? CustomAccountType,
        decimal? CustomOpeningBalance)
    {
        var currentUserId = User.GetRequiredUserId();
        var transaction = await _db.Transactions.SingleOrDefaultAsync(x => x.Id == model.Id && x.UserId == currentUserId);
        var category = await _db.Categories.SingleOrDefaultAsync(x => x.Id == model.CategoryId && x.Type == model.Type && x.IsActive);
        if (category is null) ModelState.AddModelError(nameof(model.CategoryName), "Choose a valid category.");
        if (transaction is null) return NotFound();
        if (await GetEditBlockReasonAsync(transaction) is string reason)
        {
            TempData["Error"] = reason;
            return RedirectToAction(nameof(Details), new { id = transaction.Id });
        }
        if (model.Type is not (TransactionTypes.Income or TransactionTypes.Expense))
            ModelState.AddModelError(nameof(model.Type), "Choose Income or Expense.");

        var account = await ResolveAccountAsync(currentUserId, model.CashAccountId, SelectedAccountChoice, CustomAccountName, CustomAccountType, CustomOpeningBalance);
        if (account is null) ModelState.AddModelError(nameof(model.CashAccountId), "Please select a valid cash/bank account.");

        // Lock the old and the new account while we check and save.
        var oldAccountId = transaction.CashAccountId;
        var lockIds = new[] { account is null || IsStaged(account) ? null : (int?)account.Id, oldAccountId }.OfType<int>().ToArray();
        using var accountLock = lockIds.Length == 0 ? null : await _balance.LockAccountsAsync(lockIds);

        // Balance check for ANY change (lowering/removing an income can overdraw too, not only expenses).
        if (account is not null)
        {
            var current = IsStaged(account) ? account.OpeningBalance : await _balance.GetBalanceAsync(currentUserId, account.Id);
            var after = (IsStaged(account) ? account.OpeningBalance : await _balance.GetBalanceAsync(currentUserId, account.Id, transaction.Id))
                        + TransactionTypes.SignedAmount(model.Type, model.Amount);
            if (WouldOverdraw(current, after))
                AddBalanceError($"Insufficient funds in '{account.Name}'. This change would leave a balance of ₹{after:N2}.");
        }
        if (oldAccountId.HasValue && oldAccountId != account?.Id)
        {
            var current = await _balance.GetBalanceAsync(currentUserId, oldAccountId.Value);
            var after = await _balance.GetBalanceAsync(currentUserId, oldAccountId.Value, transaction.Id);
            if (WouldOverdraw(current, after))
                AddBalanceError($"Moving this income out of its current account would leave that account at ₹{after:N2}.");
        }

        if (!ModelState.IsValid)
        {
            DiscardStagedAccount(account);
            await LoadFormDropdownsAsync(currentUserId, model.CategoryId, model.CashAccountId);
            return View(model);
        }

        transaction.Amount = model.Amount;
        transaction.Type = model.Type;
        transaction.CategoryId = category!.Id;
        transaction.CashAccount = account!;
        transaction.Description = string.IsNullOrWhiteSpace(model.Description) ? category.Name : model.Description.Trim();
        transaction.Remarks = (model.Remarks ?? "").Trim();
        transaction.TransactionDate = model.TransactionDate;

        await _db.SaveChangesAsync();

        if (model.Type == "Expense")
        {
            await CheckBudgetThresholdAsync(currentUserId, category.Id, model.TransactionDate, transaction.Id);
        }

        return RedirectToAction(nameof(Details), new { id = model.Id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var userId = User.GetRequiredUserId();
        var transaction = await _db.Transactions.SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId);
        if (transaction is null) return NotFound();

        // Transactions created by the investment module are referenced by investment records
        // (FK constraints). Deleting them here would crash and corrupt the portfolio.
        if (await IsLinkedToInvestmentAsync(id))
        {
            TempData["Error"] = "This transaction belongs to an investment (FD, RD, stock or SIP). Edit or delete it from the Investments page instead.";
            return RedirectToAction(nameof(Index));
        }

        // A transfer is two legs; deleting only one would create or destroy money. Remove both.
        var legs = transaction.TransferGroupId is Guid groupId
            ? await _db.Transactions.Where(x => x.UserId == userId && x.TransferGroupId == groupId).ToListAsync()
            : [transaction];

        var accountIds = legs.Select(l => l.CashAccountId).OfType<int>().Distinct().ToArray();
        using var accountLock = accountIds.Length == 0 ? null : await _balance.LockAccountsAsync(accountIds);

        // Deleting an income (or the incoming leg of a transfer) lowers the balance: don't allow overdraft.
        foreach (var accountId in accountIds)
        {
            var current = await _balance.GetBalanceAsync(userId, accountId);
            var after = current - legs.Where(l => l.CashAccountId == accountId)
                                     .Sum(l => TransactionTypes.SignedAmount(l.Type, l.Amount));
            if (WouldOverdraw(current, after))
            {
                var name = await _db.CashAccounts.Where(a => a.Id == accountId).Select(a => a.Name).FirstOrDefaultAsync();
                TempData["Error"] = $"Can't delete this transaction: '{name}' would be left with a negative balance (₹{after:N2}). Delete the expenses paid from it first.";
                return RedirectToAction(nameof(Details), new { id });
            }
        }

        var legIds = legs.Select(l => l.Id).ToList();
        var alerts = await _db.Alerts
            .Where(x => x.UserId == userId && x.RelatedTransactionId.HasValue && legIds.Contains(x.RelatedTransactionId.Value))
            .ToListAsync();
        _db.Alerts.RemoveRange(alerts);
        _db.Transactions.RemoveRange(legs);
        await _db.SaveChangesAsync();
        TempData["Success"] = legs.Count > 1 ? "Transfer removed from both accounts." : "Transaction removed successfully.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<CashAccount?> ResolveAccountAsync(
        int userId,
        int? cashAccountId,
        string? selectedAccountChoice,
        string? customAccountName,
        string? customAccountType,
        decimal? customOpeningBalance = null)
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
                        var startingBal = 0m;
                        account = new CashAccount
                        {
                            UserId = userId,
                            Name = bankName,
                            AccountType = bankType,
                            OpeningBalance = startingBal,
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
                var startingBal = customOpeningBalance.HasValue && customOpeningBalance.Value >= 0 ? customOpeningBalance.Value : 0m;

                account = await _db.CashAccounts.FirstOrDefaultAsync(a => a.UserId == userId && a.Name.ToLower() == customName.ToLower() && a.IsActive);
                if (account is null)
                {
                    account = new CashAccount
                    {
                        UserId = userId,
                        Name = customName,
                        AccountType = customType,
                        OpeningBalance = startingBal,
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

    private async Task CheckBudgetThresholdAsync(int userId, int categoryId, DateTime transactionDate, int transactionId)
    {
        var start = new DateTime(transactionDate.Year, transactionDate.Month, 1);
        var end = start.AddMonths(1);

        var budget = await _db.Budgets
            .Include(b => b.Category)
            .FirstOrDefaultAsync(b => b.UserId == userId && b.CategoryId == categoryId && b.Year == transactionDate.Year && b.Month == transactionDate.Month);

        if (budget is not null && budget.MonthlyLimit > 0)
        {
            var monthExpenses = _db.Transactions
                .Where(t => t.UserId == userId && t.Type == TransactionTypes.Expense && t.CategoryId == categoryId && t.TransactionDate >= start && t.TransactionDate < end);
            var totalSpent = await monthExpenses.SumAsync(t => (decimal?)t.Amount) ?? 0;
            var spentWithoutThis = await monthExpenses.Where(t => t.Id != transactionId).SumAsync(t => (decimal?)t.Amount) ?? 0;

            var percent = Math.Round(totalSpent / budget.MonthlyLimit * 100, 1);
            var threshold = 0.90m * budget.MonthlyLimit;

            if (totalSpent >= threshold)
            {
                var warningMessage = $"Budget Alert: You have used {percent:F0}% of your monthly limit for '{budget.Category.Name}' (₹{totalSpent:N0} / ₹{budget.MonthlyLimit:N0})!";
                TempData["Warning"] = warningMessage;

                // Store an alert only when THIS transaction pushed spending over 90%, not on every
                // expense afterwards (that flooded the dashboard with duplicate alerts).
                if (spentWithoutThis < threshold)
                _db.Alerts.Add(new Alert
                {
                    UserId = userId,
                    Type = "BudgetAlert",
                    Title = $"Budget Alert: {budget.Category.Name} reached {percent:F0}%",
                    Message = $"You have spent ₹{totalSpent:N0} out of your ₹{budget.MonthlyLimit:N0} limit ({percent:F0}%).",
                    RelatedTransactionId = transactionId
                });

                if (!budget.EmailAlertSent)
                {
                    var user = await _db.Users.FindAsync(userId);
                    if (user != null && !string.IsNullOrWhiteSpace(user.Email))
                    {
                        try
                        {
                            await _emailSender.SendMessageAsync(
                                user.Email,
                                $"SpendSmart Alert: {budget.Category.Name} reached {percent:F0}% of budget",
                                $"Hello {user.DisplayName},\n\nThis is an alert that you have spent ₹{totalSpent:N2} out of your ₹{budget.MonthlyLimit:N2} monthly budget for '{budget.Category.Name}' ({percent:F0}%).\n\nRemaining budget: ₹{(budget.MonthlyLimit - totalSpent):N2}.\n\nPlease review your recent transactions in SpendSmart.\n\nBest regards,\nSpendSmart Team"
                            );
                            budget.EmailAlertSent = true;
                        }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex, "Could not send budget email alert.");
                        }
                    }
                }

                await _db.SaveChangesAsync();
            }
        }
    }

    /// <summary>True for a wallet the resolver created in this request but has not saved yet.</summary>
    private bool IsStaged(CashAccount account) => _db.Entry(account).State == EntityState.Added;

    /// <summary>Drop a not-yet-saved wallet so a failed form doesn't leave a stray account behind.</summary>
    private void DiscardStagedAccount(CashAccount? account)
    {
        if (account is not null && IsStaged(account)) _db.Entry(account).State = EntityState.Detached;
    }

    /// <summary>A change that leaves the account negative is only refused if it makes things worse
    /// (accounts that are already negative, e.g. from auto-debits, can still be edited/cleaned up).</summary>
    private static bool WouldOverdraw(decimal currentBalance, decimal balanceAfter) =>
        balanceAfter < 0 && balanceAfter < currentBalance;

    private void AddBalanceError(string message)
    {
        ModelState.AddModelError(string.Empty, message);
        TempData["Error"] = message;
    }

    private async Task<string?> GetEditBlockReasonAsync(Transaction transaction)
    {
        if (TransactionTypes.IsTransfer(transaction.Type))
            return "Transfers can't be edited. Delete the transfer (both sides are removed) and make it again from Wallets.";
        if (TransactionTypes.IsAdjustment(transaction.Type))
            return "Balance corrections can't be edited. Delete this one and use 'Correct balance' on the Wallets page again.";
        if (transaction.Type == TransactionTypes.Investment || await IsLinkedToInvestmentAsync(transaction.Id))
            return "This transaction belongs to an investment (FD, RD, stock or SIP). Change it from the Investments page so the portfolio stays in sync.";
        return null;
    }

    private async Task<bool> IsLinkedToInvestmentAsync(int transactionId) =>
        await _db.StockPurchases.AnyAsync(x => x.TransactionId == transactionId) ||
        await _db.StockSales.AnyAsync(x => x.TransactionId == transactionId) ||
        await _db.StockInvestments.AnyAsync(x => x.FundingTransactionId == transactionId) ||
        await _db.SipInstallments.AnyAsync(x => x.PaymentTransactionId == transactionId) ||
        await _db.SipRedemptions.AnyAsync(x => x.TransactionId == transactionId) ||
        await _db.RDInstallments.AnyAsync(x => x.PaymentTransactionId == transactionId) ||
        await _db.RecurringDeposits.AnyAsync(x => x.SettlementTransactionId == transactionId) ||
        await _db.FixedDeposits.AnyAsync(x => x.FundingTransactionId == transactionId || x.MaturityTransactionId == transactionId);


    private async Task LoadFormDropdownsAsync(int userId, int? selectedCategoryId = null, int? selectedAccountId = null)
    {
        ViewBag.Categories = await _db.Categories
            .Where(x => x.IsActive || (selectedCategoryId.HasValue && x.Id == selectedCategoryId.Value))
            .OrderBy(x => x.Type).ThenBy(x => x.Name).ToListAsync();

        var accounts = await _db.CashAccounts
            .Where(x => x.UserId == userId && (x.IsActive || (selectedAccountId.HasValue && x.Id == selectedAccountId.Value)))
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
}
