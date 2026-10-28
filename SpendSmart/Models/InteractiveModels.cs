namespace SpendSmart.Models;

public sealed class CategoryItem
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Type { get; set; } = "Expense";
    public string Color { get; set; } = "#0F766E";
}

public sealed class BudgetItem
{
    public int Id { get; set; }
    public string Category { get; set; } = "";
    public decimal Limit { get; set; }
    public decimal Spent { get; set; }
}

public sealed class GoalItem
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public decimal Target { get; set; }
    public decimal Saved { get; set; }
    public DateTime TargetDate { get; set; }
}

public sealed class RecurringItem
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public decimal Amount { get; set; }
    public string Frequency { get; set; } = "Monthly";
    public DateTime NextDate { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class CalendarEntry
{
    public DateTime Date { get; set; }
    public string Description { get; set; } = "";
    public decimal Amount { get; set; }
    public bool IsIncome { get; set; }
}
