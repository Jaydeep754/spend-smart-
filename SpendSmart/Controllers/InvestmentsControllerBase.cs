using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpendSmart.Data;
using SpendSmart.Infrastructure;
using SpendSmart.Models;
using SpendSmart.Services;

namespace SpendSmart.Controllers;

/// <summary>
/// Shared plumbing for the Investments page and the FD / RD / stock / SIP controllers that handle its forms.
/// </summary>
public abstract class InvestmentsControllerBase : Controller
{
    protected readonly SpendSmartDbContext _db;
    protected readonly ILogger _logger;
    protected readonly IBalanceService _balance;

    protected InvestmentsControllerBase(SpendSmartDbContext db, ILogger logger, IBalanceService balance)
    {
        _db = db;
        _logger = logger;
        _balance = balance;
    }

    /// <summary>All investment forms live on /Investments, so every action returns there.</summary>
    protected IActionResult RedirectToInvestments() =>
        RedirectToAction(nameof(InvestmentsController.Index), "Investments");

    /// <summary>
    /// Returns the account balance and locks the account until this request finishes (see Dispose),
    /// so the balance check and the debit that follows cannot interleave with another request.
    /// </summary>
    protected async Task<decimal> GetAvailableBalanceAsync(int userId, int accountId, decimal openingBalance)
    {
        if (_lockedAccountIds.Add(accountId))
            _heldLocks.Add(await _balance.LockAccountsAsync(accountId));
        return await _balance.GetBalanceAsync(userId, accountId);
    }

    private readonly HashSet<int> _lockedAccountIds = new();
    private readonly List<IDisposable> _heldLocks = new();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (var held in _heldLocks) held.Dispose();
            _heldLocks.Clear();
        }
        base.Dispose(disposing);
    }

    protected async Task<Category> GetOrCreateInvestmentCategoryAsync()
    {
        var cat = await _db.Categories.FirstOrDefaultAsync(c => c.Name == "Investments");
        if (cat is null)
        {
            cat = new Category { Name = "Investments", Type = "Expense", Color = "#8B5CF6", IsActive = true };
            _db.Categories.Add(cat);
            await _db.SaveChangesAsync();
        }
        return cat;
    }
}
