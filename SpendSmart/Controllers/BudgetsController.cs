using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpendSmart.Data;
using SpendSmart.Models;
using SpendSmart.Services;
using SpendSmart.Infrastructure;

namespace SpendSmart.Controllers;

public class BudgetsController : Controller
{
    private readonly SpendSmartDbContext _db;
    private readonly IEmailSender _emailSender;
    private readonly ILogger<BudgetsController> _logger;

    public BudgetsController(SpendSmartDbContext db, IEmailSender emailSender, ILogger<BudgetsController> logger)
    {
        _db = db;
        _emailSender = emailSender;
        _logger = logger;
    }

    // Visitors and logged-in users can both view budgets
    public async Task<IActionResult> Index()
    {
        var now = DateTime.Today;
        var startOfMonth = new DateTime(now.Year, now.Month, 1);
        var endOfMonth = startOfMonth.AddMonths(1);

        var activeExpenseCategories = await _db.Categories
            .Where(x => x.IsActive && x.Type == "Expense")
            .OrderBy(x => x.Name)
            .ToListAsync();

        if (User.Identity?.IsAuthenticated != true)
        {
            return View(new BudgetPageViewModel
            {
                MonthName = now.ToString("MMMM"),
                Month = now.Month,
                Year = now.Year,
                Budgets = [],
                AvailableCategories = activeExpenseCategories
            });
        }

        var userId = (User.GetUserId() ?? 0);

        // 1. Fetch user's budgets for the current month from SQL Server
        var userBudgets = await _db.Budgets
            .Include(x => x.Category)
            .Where(x => x.UserId == userId && x.Year == now.Year && x.Month == now.Month)
            .OrderBy(x => x.Category.Name)
            .ToListAsync();

        // 2. Calculate current month total spent per category from SQL Server Transactions
        var spentByCategory = await _db.Transactions
            .Where(t => t.UserId == userId && t.Type == "Expense" && t.TransactionDate >= startOfMonth && t.TransactionDate < endOfMonth)
            .GroupBy(t => t.CategoryId)
            .Select(g => new { CategoryId = g.Key, TotalSpent = g.Sum(x => x.Amount) })
            .ToDictionaryAsync(g => g.CategoryId, g => g.TotalSpent);

        // 3. Map to ViewModels with live calculated percentage and threshold checks
        var budgetViewModels = userBudgets.Select(b =>
        {
            var spent = spentByCategory.TryGetValue(b.CategoryId, out var total) ? total : 0;
            return new BudgetViewModel
            {
                Id = b.Id,
                CategoryId = b.CategoryId,
                CategoryName = b.Category.Name,
                CategoryColor = b.Category.Color,
                Limit = b.MonthlyLimit,
                Spent = spent
            };
        }).ToList();

        return View(new BudgetPageViewModel
        {
            MonthName = now.ToString("MMMM"),
            Month = now.Month,
            Year = now.Year,
            Budgets = budgetViewModels,
            AvailableCategories = activeExpenseCategories
        });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(int categoryId, decimal limit)
    {
        // Visitors cannot add budgets; only logged-in users can
        if (User.Identity?.IsAuthenticated != true)
        {
            TempData["Error"] = "Visitors can only view budgets. Please log in to add a budget.";
            return RedirectToAction(nameof(Index));
        }

        if (limit <= 0)
        {
            TempData["Error"] = "Monthly limit must be greater than zero.";
            return RedirectToAction(nameof(Index));
        }

        // Validate that category exists, is active, and is of type Expense
        var category = await _db.Categories.FirstOrDefaultAsync(c => c.Id == categoryId && c.IsActive && c.Type == "Expense");
        if (category is null)
        {
            TempData["Error"] = "Please select a valid expense category.";
            return RedirectToAction(nameof(Index));
        }

        var userId = (User.GetUserId() ?? 0);
        var now = DateTime.Today;
        var startOfMonth = new DateTime(now.Year, now.Month, 1);
        var endOfMonth = startOfMonth.AddMonths(1);

        // Calculate all previous/existing expenses recorded for this category in the current month
        var existingSpent = await _db.Transactions
            .Where(t => t.UserId == userId && t.Type == "Expense" && t.CategoryId == categoryId && t.TransactionDate >= startOfMonth && t.TransactionDate < endOfMonth)
            .SumAsync(t => (decimal?)t.Amount) ?? 0;

        // Check if a budget already exists for this category in the current month
        var budget = await _db.Budgets
            .FirstOrDefaultAsync(b => b.UserId == userId && b.CategoryId == categoryId && b.Year == now.Year && b.Month == now.Month);

        // Was this budget already over 90% before this save? Then an alert was raised earlier.
        var wasAlreadyOverThreshold = budget is not null && existingSpent >= 0.90m * budget.MonthlyLimit;

        if (budget is not null)
        {
            budget.MonthlyLimit = limit;
            // Limit raised back above the threshold: allow a fresh email next time spending crosses 90%.
            if (existingSpent < 0.90m * limit) budget.EmailAlertSent = false;
        }
        else
        {
            budget = new Budget
            {
                UserId = userId,
                CategoryId = categoryId,
                MonthlyLimit = limit,
                Month = now.Month,
                Year = now.Year,
                CreatedAt = DateTime.UtcNow,
                EmailAlertSent = false
            };
            _db.Budgets.Add(budget);
        }

        var percent = limit > 0 ? (existingSpent / limit * 100) : 0;

        // If the budget is already at 90% or more, trigger on-screen and email alerts!
        if (existingSpent >= 0.90m * limit)
        {
            TempData["Warning"] = $"Budget Alert: You have already spent {percent:F0}% of your ₹{limit:N0} limit (₹{existingSpent:N0} / ₹{limit:N0}) for '{category.Name}' this month!";

            if (!wasAlreadyOverThreshold)
            {
                _db.Alerts.Add(new Alert
                {
                    UserId = userId,
                    Type = "BudgetAlert",
                    Title = $"Budget Alert: {category.Name} reached {percent:F0}%",
                    Message = $"You have used {percent:F0}% of your monthly limit of ₹{limit:N0} for '{category.Name}'. Current spent: ₹{existingSpent:N0}."
                });
            }

            if (!budget.EmailAlertSent)
            {
                await SendThresholdEmailAsync(userId, category.Name, existingSpent, limit, percent);
                budget.EmailAlertSent = true;
            }
        }
        else
        {
            TempData["Success"] = $"Budget of ₹{limit:N0} saved for '{category.Name}'. Current month spent: ₹{existingSpent:N0} ({percent:F0}%).";
        }

        await _db.SaveChangesAsync();
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        // Visitors cannot delete budgets; only logged-in users can
        if (User.Identity?.IsAuthenticated != true)
        {
            TempData["Error"] = "Visitors cannot delete budgets. Please log in first.";
            return RedirectToAction(nameof(Index));
        }

        var userId = (User.GetUserId() ?? 0);
        var budget = await _db.Budgets.FirstOrDefaultAsync(b => b.Id == id && b.UserId == userId);
        if (budget is not null)
        {
            _db.Budgets.Remove(budget);
            await _db.SaveChangesAsync();
            TempData["Success"] = "Budget deleted successfully.";
        }

        return RedirectToAction(nameof(Index));
    }

    private async Task SendThresholdEmailAsync(int userId, string categoryName, decimal spent, decimal limit, decimal percent)
    {
        try
        {
            var user = await _db.Users.FindAsync(userId);
            if (user != null && !string.IsNullOrWhiteSpace(user.Email))
            {
                await _emailSender.SendMessageAsync(
                    user.Email,
                    $"SpendSmart Budget Alert: {categoryName} reached {percent:F0}% of limit",
                    $"Hello {user.DisplayName},\n\nThis is an alert that you have spent ₹{spent:N2} out of your ₹{limit:N2} monthly budget for '{categoryName}' ({percent:F0}%).\n\nRemaining budget: ₹{(limit - spent):N2}.\n\nPlease review your recent transactions in SpendSmart.\n\nBest regards,\nSpendSmart Team"
                );
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send budget threshold email notification.");
        }
    }

}
