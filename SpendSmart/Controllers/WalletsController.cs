using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpendSmart.Data;
using SpendSmart.Models;
using SpendSmart.Services;
using SpendSmart.Infrastructure;

namespace SpendSmart.Controllers;

public class WalletsController : Controller
{
    private readonly SpendSmartDbContext _db;
    private readonly ILogger<WalletsController> _logger;
    private readonly IBalanceService _balance;
    private readonly IBalanceCorrectionService _corrections;

    public WalletsController(SpendSmartDbContext db, ILogger<WalletsController> logger, IBalanceService balance,
        IBalanceCorrectionService corrections)
    {
        _db = db;
        _logger = logger;
        _balance = balance;
        _corrections = corrections;
    }

    // GET: /Wallets
    public async Task<IActionResult> Index()
    {
        var currentUserId = User.GetUserId();
        var isAuth = currentUserId.HasValue;

        if (!isAuth)
        {
            // Visitor Mode: no made-up balances; show an empty page with a sign-in prompt.
            return View(new WalletsPageViewModel { IsAuthenticated = false });
        }

        var userId = currentUserId!.Value;
        var userAccounts = await _db.CashAccounts
            .Where(a => a.UserId == userId && a.IsActive)
            .OrderBy(a => a.CreatedAt)
            .ToListAsync();

        var accountViewModels = new List<CashAccountViewModel>();
        decimal overallTotalBalance = 0m;
        decimal overallInflow = 0m;
        decimal overallOutflow = 0m;

        var flows = await _balance.GetFlowsAsync(userId);
        foreach (var account in userAccounts)
        {
            var flow = flows.GetValueOrDefault(account.Id, AccountFlow.Empty);
            // Totals show real income/expense only; internal transfers cancel out across accounts.
            var inflow = flow.Inflow;
            var outflow = flow.Outflow;
            var currentBalance = account.OpeningBalance + flow.Net;

            overallTotalBalance += currentBalance;
            overallInflow += inflow;
            overallOutflow += outflow;

            accountViewModels.Add(new CashAccountViewModel
            {
                Id = account.Id,
                Name = account.Name,
                AccountType = account.AccountType,
                OpeningBalance = account.OpeningBalance,
                CurrentBalance = currentBalance,
                Currency = account.Currency,
                IsActive = account.IsActive,
                TransactionCount = flow.Count,
                AdjustmentTotal = flow.Adjustment
            });
        }

        var model = new WalletsPageViewModel
        {
            IsAuthenticated = true,
            TotalBalance = overallTotalBalance,
            TotalInflow = overallInflow,
            TotalOutflow = overallOutflow,
            Accounts = accountViewModels
        };

        return View(model);
    }

    // POST: /Wallets/Create
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CreateCashAccountViewModel newAccount)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue)
        {
            TempData["Error"] = "Visitors cannot create accounts. Please log in first.";
            return RedirectToAction(nameof(Index));
        }

        if (string.IsNullOrWhiteSpace(newAccount.Name))
            ModelState.AddModelError(nameof(newAccount.Name), "Please enter a valid account name.");
        else if (newAccount.Name.Trim().Length < 2 || newAccount.Name.Trim().Length > 100)
            ModelState.AddModelError(nameof(newAccount.Name), "Account name must be between 2 and 100 characters.");

        if (newAccount.OpeningBalance < 0)
            ModelState.AddModelError(nameof(newAccount.OpeningBalance), "Opening balance cannot be negative.");

        var userId = currentUserId.Value;

        // Check for duplicate account name for this user (Name is null when the field is left blank)
        var normalizedName = (newAccount.Name ?? "").Trim().ToLower();
        var duplicate = normalizedName.Length > 0 && await _db.CashAccounts
            .AnyAsync(a => a.UserId == userId && a.Name.ToLower() == normalizedName && a.IsActive);
        if (duplicate)
            ModelState.AddModelError(nameof(newAccount.Name), "You already have an active account with this name.");

        if (!ModelState.IsValid)
        {
            TempData["Error"] = ModelState.Values.SelectMany(v => v.Errors).FirstOrDefault()?.ErrorMessage ?? "Please verify your input.";
            return RedirectToAction(nameof(Index));
        }

        var account = new CashAccount
        {
            UserId = userId,
            Name = newAccount.Name.Trim(),
            AccountType = newAccount.AccountType,
            OpeningBalance = newAccount.OpeningBalance,
            Currency = "INR",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };

        _db.CashAccounts.Add(account);
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Account '{account.Name}' created successfully with an opening balance of ₹{account.OpeningBalance:N2}.";
        return RedirectToAction(nameof(Index));
    }

    // POST: /Wallets/Transfer
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Transfer(TransferFundsViewModel transferModel)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue)
        {
            TempData["Error"] = "Visitors cannot perform transfers. Please log in first.";
            return RedirectToAction(nameof(Index));
        }

        var userId = currentUserId.Value;

        if (transferModel.SourceAccountId == transferModel.DestinationAccountId)
        {
            TempData["Error"] = "Source and destination accounts must be different.";
            return RedirectToAction(nameof(Index));
        }

        if (transferModel.Amount <= 0)
        {
            TempData["Error"] = "Transfer amount must be greater than ₹0.00.";
            return RedirectToAction(nameof(Index));
        }

        var source = await _db.CashAccounts
            .SingleOrDefaultAsync(a => a.Id == transferModel.SourceAccountId && a.UserId == userId && a.IsActive);
        var dest = await _db.CashAccounts
            .SingleOrDefaultAsync(a => a.Id == transferModel.DestinationAccountId && a.UserId == userId && a.IsActive);

        if (source is null || dest is null)
        {
            TempData["Error"] = "Invalid source or destination account.";
            return RedirectToAction(nameof(Index));
        }

        // Lock both accounts so a double-submit cannot pass the balance check twice.
        using var accountLock = await _balance.LockAccountsAsync(source.Id, dest.Id);
        var availableBalance = await _balance.GetBalanceAsync(userId, source.Id);

        if (availableBalance < transferModel.Amount)
        {
            TempData["Error"] = $"Insufficient funds in '{source.Name}'. Available: ₹{availableBalance:N2}, Required: ₹{transferModel.Amount:N2}.";
            return RedirectToAction(nameof(Index));
        }

        // Ensure "Transfer" category exists
        var transferCategory = await _db.Categories.FirstOrDefaultAsync(c => c.Name == "Transfer" && c.Type == "Transfer");
        if (transferCategory is null)
        {
            transferCategory = new Category { Name = "Transfer", Type = "Transfer", Color = "#64748B", IsActive = true };
            _db.Categories.Add(transferCategory);
            await _db.SaveChangesAsync();
        }

        // Execute atomic double-entry transfer
        await using var dbTx = await _db.Database.BeginTransactionAsync();
        try
        {
            var note = string.IsNullOrWhiteSpace(transferModel.Remarks) ? "" : $" ({transferModel.Remarks.Trim()})";
            var groupId = Guid.NewGuid();

            // Outflow from source
            var debit = new Transaction
            {
                UserId = userId,
                CashAccountId = source.Id,
                CategoryId = transferCategory.Id,
                Type = TransactionTypes.TransferOut,
                TransferGroupId = groupId,
                Amount = transferModel.Amount,
                Description = $"Transfer to {dest.Name}",
                Remarks = $"Self account transfer to {dest.Name}{note}",
                TransactionDate = DateTime.Today
            };

            // Inflow to destination
            var credit = new Transaction
            {
                UserId = userId,
                CashAccountId = dest.Id,
                CategoryId = transferCategory.Id,
                Type = TransactionTypes.TransferIn,
                TransferGroupId = groupId,
                Amount = transferModel.Amount,
                Description = $"Transfer from {source.Name}",
                Remarks = $"Self account transfer from {source.Name}{note}",
                TransactionDate = DateTime.Today
            };

            _db.Transactions.AddRange(debit, credit);
            await _db.SaveChangesAsync();
            await dbTx.CommitAsync();

            TempData["Success"] = $"Successfully transferred ₹{transferModel.Amount:N2} from '{source.Name}' to '{dest.Name}'.";
        }
        catch (Exception ex)
        {
            await dbTx.RollbackAsync();
            _logger.LogError(ex, "Transfer failed between account {SourceId} and {DestId}", source.Id, dest.Id);
            TempData["Error"] = "Transfer failed due to a server error. No funds were debited.";
        }

        return RedirectToAction(nameof(Index));
    }

    // POST: /Wallets/CorrectBalance
    // The user enters what they actually have; the difference is recorded as a balance adjustment
    // dated today. The opening balance and earlier transactions are never rewritten.
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CorrectBalance(CorrectBalanceViewModel model)
    {
        if (User.GetUserId() is not int userId)
        {
            TempData["Error"] = "Visitors cannot update balances. Please log in first.";
            return RedirectToAction(nameof(Index));
        }

        if (!ModelState.IsValid)
        {
            TempData["Error"] = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).FirstOrDefault()
                                ?? "Please enter a valid balance.";
            return RedirectToAction(nameof(Index));
        }

        var result = await _corrections.CorrectAsync(userId, model.CashAccountId, model.ActualBalance, model.Note, DateTime.Today);
        TempData[result.Succeeded ? "Success" : "Error"] = result.Message;
        return RedirectToAction(nameof(Index));
    }
}
