namespace SpendSmart.Services;

public interface IRecurringService
{
    Task<int> ProcessDueRulesAsync(CancellationToken cancellationToken = default);
    Task<int> ProcessDueRulesForUserAsync(int userId, CancellationToken cancellationToken = default);
    DateTime CalculateNextDueDate(DateTime currentDate, string frequency);
}
