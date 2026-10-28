using Microsoft.AspNetCore.Mvc;
using SpendSmart.Models;
using SpendSmart.Services;

namespace SpendSmart.Controllers;

public class GoalsController : Controller
{
    private readonly DemoDataStore _store;
    public GoalsController(DemoDataStore store) => _store = store;

    // Visitors and logged-in users can both view goals
    public IActionResult Index() => View(_store.Goals);

    [HttpPost, ValidateAntiForgeryToken]
    public IActionResult Create(string name, decimal target, DateTime targetDate)
    {
        if (User.Identity?.IsAuthenticated != true)
        {
            TempData["Error"] = "Visitors can view goals but cannot create them. Please log in first.";
            return RedirectToAction(nameof(Index));
        }

        if (!string.IsNullOrWhiteSpace(name) && target > 0)
        {
            _store.Goals.Add(new GoalItem { Id = _store.NewId(), Name = name.Trim(), Target = target, TargetDate = targetDate });
            TempData["Success"] = "Goal created successfully.";
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public IActionResult AddMoney(int id, decimal amount)
    {
        if (User.Identity?.IsAuthenticated != true)
        {
            TempData["Error"] = "Visitors cannot add money to goals. Please log in first.";
            return RedirectToAction(nameof(Index));
        }

        var goal = _store.Goals.FirstOrDefault(x => x.Id == id);
        if (goal is not null && amount > 0)
        {
            goal.Saved = Math.Min(goal.Target, goal.Saved + amount);
            TempData["Success"] = $"Added Rs. {amount:N0} to goal '{goal.Name}'.";
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public IActionResult Delete(int id)
    {
        if (User.Identity?.IsAuthenticated != true)
        {
            TempData["Error"] = "Visitors cannot delete goals. Please log in first.";
            return RedirectToAction(nameof(Index));
        }

        _store.Goals.RemoveAll(x => x.Id == id);
        TempData["Success"] = "Goal deleted successfully.";
        return RedirectToAction(nameof(Index));
    }
}
