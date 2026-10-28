using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpendSmart.Data;
using SpendSmart.Models;
using SpendSmart.Services;

namespace SpendSmart.Controllers;

[Microsoft.AspNetCore.Authorization.Authorize]
public class TransactionsController : Controller
{
    private readonly SpendSmartDbContext _db;
    private readonly IEmailSender _emailSender;
    private readonly ILogger<TransactionsController> _logger;

    public TransactionsController(SpendSmartDbContext db, IEmailSender emailSender, ILogger<TransactionsController> logger)
    {
        _db = db;
        _emailSender = emailSender;
        _logger = logger;
    }

    public async Task<IActionResult> Index()
    {
        var userId = int.Parse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)!.Value);
        ViewBag.Categories = await _db.Categories.Where(x => x.IsActive).OrderBy(x => x.Type).ThenBy(x => x.Name).ToListAsync();
        return View(await _db.Transactions.Include(x => x.Category).Where(x => x.UserId == userId).OrderByDescending(x => x.TransactionDate).ThenByDescending(x => x.Id).ToListAsync());
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(TransactionViewModel model)
    {
        var category = await _db.Categories.SingleOrDefaultAsync(x => x.Name == model.CategoryName && x.Type == model.Type && x.IsActive);
        if (category is null) ModelState.AddModelError(nameof(model.CategoryName), "Choose a valid category for this transaction type.");
        if (!ModelState.IsValid)
        {
            ViewBag.Categories = await _db.Categories.Where(x => x.IsActive).OrderBy(x => x.Type).ThenBy(x => x.Name).ToListAsync();
            var userId = int.Parse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)!.Value);
            return View(nameof(Index), await _db.Transactions.Include(x => x.Category).Where(x => x.UserId == userId).OrderByDescending(x => x.TransactionDate).ToListAsync());
        }

        var currentUserId = CurrentUserId();
        var transaction = new Transaction
        {
            Amount = model.Amount,
            Type = model.Type,
            CategoryId = category!.Id,
            Description = string.IsNullOrWhiteSpace(model.Description) ? category.Name : model.Description.Trim(),
            Remarks = model.Remarks.Trim(),
            TransactionDate = model.TransactionDate,
            UserId = currentUserId
        };

        _db.Transactions.Add(transaction);
        await _db.SaveChangesAsync();

        // If this is an expense transaction, check if it pushes budget over 90%
        if (model.Type == "Expense")
        {
            await CheckBudgetThresholdAsync(currentUserId, category.Id, model.TransactionDate, transaction.Id);
        }

        return RedirectToAction(nameof(Index));
    }

    public async Task<IActionResult> Details(int id)
    {
        var userId = CurrentUserId();
        var transaction = await _db.Transactions.Include(x => x.Category).SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId);
        return transaction is null ? NotFound() : View(transaction);
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var transaction = await _db.Transactions.Include(x => x.Category).SingleOrDefaultAsync(x => x.Id == id && x.UserId == CurrentUserId());
        if (transaction is null) return NotFound();
        await LoadCategoriesAsync(transaction.CategoryId);
        return View(new TransactionViewModel { Id = transaction.Id, Amount = transaction.Amount, Type = transaction.Type, CategoryId = transaction.CategoryId, CategoryName = transaction.Category.Name, Description = transaction.Description, Remarks = transaction.Remarks, TransactionDate = transaction.TransactionDate });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(TransactionViewModel model)
    {
        var transaction = await _db.Transactions.SingleOrDefaultAsync(x => x.Id == model.Id && x.UserId == CurrentUserId());
        var category = await _db.Categories.SingleOrDefaultAsync(x => x.Id == model.CategoryId && x.Type == model.Type && x.IsActive);
        if (category is null) ModelState.AddModelError(nameof(model.CategoryName), "Choose a valid category.");
        if (transaction is null) return NotFound();
        if (!ModelState.IsValid) { await LoadCategoriesAsync(); return View(model); }

        transaction.Amount = model.Amount;
        transaction.Type = model.Type;
        transaction.CategoryId = category!.Id;
        transaction.Description = model.Description.Trim();
        transaction.Remarks = model.Remarks.Trim();
        transaction.TransactionDate = model.TransactionDate;

        await _db.SaveChangesAsync();

        if (model.Type == "Expense")
        {
            await CheckBudgetThresholdAsync(CurrentUserId(), category.Id, model.TransactionDate, transaction.Id);
        }

        return RedirectToAction(nameof(Details), new { id = model.Id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var userId = CurrentUserId();
        var transaction = await _db.Transactions.SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId);
        if (transaction is null) return NotFound();

        var alerts = await _db.Alerts.Where(x => x.RelatedTransactionId == id && x.UserId == userId).ToListAsync();
        if (alerts.Count > 0)
        {
            _db.Alerts.RemoveRange(alerts);
        }

        _db.Transactions.Remove(transaction);
        await _db.SaveChangesAsync();
        TempData["Success"] = "Transaction removed successfully.";
        return RedirectToAction(nameof(Index));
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
            var totalSpent = await _db.Transactions
                .Where(t => t.UserId == userId && t.Type == "Expense" && t.CategoryId == categoryId && t.TransactionDate >= start && t.TransactionDate < end)
                .SumAsync(t => (decimal?)t.Amount) ?? 0;

            var percent = Math.Round(totalSpent / budget.MonthlyLimit * 100, 1);

            if (totalSpent >= 0.90m * budget.MonthlyLimit)
            {
                var warningMessage = $"Budget Alert: You have used {percent:F0}% of your monthly limit for '{budget.Category.Name}' (₹{totalSpent:N0} / ₹{budget.MonthlyLimit:N0})!";
                TempData["Warning"] = warningMessage;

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

    private int CurrentUserId() => int.Parse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)!.Value);

    private async Task LoadCategoriesAsync(int? selectedCategoryId = null)
    {
        ViewBag.Categories = await _db.Categories
            .Where(x => x.IsActive || (selectedCategoryId.HasValue && x.Id == selectedCategoryId.Value))
            .OrderBy(x => x.Type).ThenBy(x => x.Name).ToListAsync();
    }
}
