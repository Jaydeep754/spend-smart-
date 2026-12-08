using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpendSmart.Data;
using SpendSmart.Models;
using SpendSmart.Services;
using SpendSmart.Infrastructure;

namespace SpendSmart.Controllers;

/// <summary>
/// Savings goals, stored per user in the database. Visitors see read-only sample goals.
/// (Previously all users shared one in-memory list that was lost on every restart.)
/// </summary>
public class GoalsController : Controller
{
    private const decimal MaxAmount = 999_999_999m;
    private readonly SpendSmartDbContext _db;
    private readonly DemoDataStore _demo;

    public GoalsController(SpendSmartDbContext db, DemoDataStore demo)
    {
        _db = db;
        _demo = demo;
    }

    public async Task<IActionResult> Index()
    {
        var userId = User.GetUserId();
        if (userId is null)
            return View(new List<GoalItem>()); // visitor mode: no made-up goals, just the sign-in prompt

        var goals = await _db.SavingsGoals
            .Where(g => g.UserId == userId)
            .OrderBy(g => g.TargetDate).ThenBy(g => g.Id)
            .Select(g => new GoalItem { Id = g.Id, Name = g.Name, Target = g.Target, Saved = g.Saved, TargetDate = g.TargetDate })
            .ToListAsync();
        return View(goals);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(string? name, decimal target, DateTime targetDate)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            TempData["Error"] = "Visitors can view goals but cannot create them. Please log in first.";
            return RedirectToAction(nameof(Index));
        }

        var trimmed = name?.Trim() ?? "";
        if (trimmed.Length is < 1 or > 200)
            TempData["Error"] = "Give the goal a name (up to 200 characters).";
        else if (target is <= 0 or > MaxAmount)
            TempData["Error"] = "Target amount must be greater than zero.";
        else if (targetDate == default)
            TempData["Error"] = "Choose a target date.";
        else
        {
            _db.SavingsGoals.Add(new SavingsGoal { UserId = userId.Value, Name = trimmed, Target = target, TargetDate = targetDate.Date });
            await _db.SaveChangesAsync();
            TempData["Success"] = "Goal created successfully.";
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> AddMoney(int id, decimal amount)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            TempData["Error"] = "Visitors cannot add money to goals. Please log in first.";
            return RedirectToAction(nameof(Index));
        }

        var goal = await _db.SavingsGoals.FirstOrDefaultAsync(g => g.Id == id && g.UserId == userId);
        if (goal is null) return NotFound();
        if (amount is <= 0 or > MaxAmount)
        {
            TempData["Error"] = "Enter an amount greater than zero.";
            return RedirectToAction(nameof(Index));
        }

        goal.Saved = Math.Min(goal.Target, goal.Saved + amount);
        await _db.SaveChangesAsync();
        TempData["Success"] = $"Added Rs. {amount:N0} to goal '{goal.Name}'.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            TempData["Error"] = "Visitors cannot delete goals. Please log in first.";
            return RedirectToAction(nameof(Index));
        }

        var goal = await _db.SavingsGoals.FirstOrDefaultAsync(g => g.Id == id && g.UserId == userId);
        if (goal is not null)
        {
            _db.SavingsGoals.Remove(goal);
            await _db.SaveChangesAsync();
            TempData["Success"] = "Goal deleted successfully.";
        }
        return RedirectToAction(nameof(Index));
    }
}
