using SpendSmart.Models;

namespace SpendSmart.Services;

public sealed class DemoDataStore
{
    private int _nextId = 10;
    public List<CategoryItem> Categories { get; } =
    [
        new() { Id = 1, Name = "Food & Dining", Type = "Expense", Color = "#0F766E" },
        new() { Id = 2, Name = "Transport", Type = "Expense", Color = "#F59E0B" },
        new() { Id = 3, Name = "Pocket Money", Type = "Income", Color = "#16A34A" }
    ];
    public List<BudgetItem> Budgets { get; } =
    [
        new() { Id = 4, Category = "Food & Dining", Limit = 5000, Spent = 3420 },
        new() { Id = 5, Category = "Transport", Limit = 3000, Spent = 2180 }
    ];
    public List<GoalItem> Goals { get; } =
    [
        new() { Id = 6, Name = "New laptop", Target = 75000, Saved = 42000, TargetDate = DateTime.Today.AddMonths(5) }
    ];
    public List<RecurringItem> Recurring { get; } =
    [
        new() { Id = 7, Name = "Monthly rent", Amount = 8500, Frequency = "Monthly", NextDate = DateTime.Today.AddDays(5) },
        new() { Id = 8, Name = "Music subscription", Amount = 119, Frequency = "Monthly", NextDate = DateTime.Today.AddDays(12) }
    ];
    public List<CalendarEntry> CalendarEntries { get; } =
    [
        new() { Date = new DateTime(2026, 1, 5), Description = "Pocket money", Amount = 18000, IsIncome = true },
        new() { Date = new DateTime(2026, 1, 12), Description = "Rent", Amount = 8500 },
        new() { Date = new DateTime(2026, 1, 18), Description = "Food & dining", Amount = 4200 },
        new() { Date = new DateTime(2026, 2, 4), Description = "Pocket money", Amount = 18000, IsIncome = true },
        new() { Date = new DateTime(2026, 2, 15), Description = "Shopping", Amount = 22000 },
        new() { Date = new DateTime(2026, 3, 3), Description = "Pocket money", Amount = 20000, IsIncome = true },
        new() { Date = new DateTime(2026, 3, 14), Description = "Food & dining", Amount = 4200 },
        new() { Date = new DateTime(2026, 3, 20), Description = "Transport", Amount = 1800 }
    ];

    public int NewId() => Interlocked.Increment(ref _nextId);
}
