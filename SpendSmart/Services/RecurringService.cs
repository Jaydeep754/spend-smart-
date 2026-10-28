using System.Data;
using Microsoft.EntityFrameworkCore;
using SpendSmart.Data;
using SpendSmart.Models;

namespace SpendSmart.Services;

public sealed class RecurringService : IRecurringService
{
    private readonly SpendSmartDbContext _db;
    private readonly ILogger<RecurringService> _logger;

    public RecurringService(SpendSmartDbContext db, ILogger<RecurringService> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task<int> ProcessDueRulesAsync(CancellationToken cancellationToken = default)
    {
        return await ProcessInternalAsync(null, cancellationToken);
    }

    public async Task<int> ProcessDueRulesForUserAsync(int userId, CancellationToken cancellationToken = default)
    {
        return await ProcessInternalAsync(userId, cancellationToken);
    }

    private async Task<int> ProcessInternalAsync(int? userId, CancellationToken cancellationToken)
    {
        int processedCount = 0;
        try
        {
            var today = DateTime.Today;
            var query = _db.RecurringTransactions
                .Include(x => x.Category)
                .Include(x => x.User)
                .Where(x => x.IsActive && x.NextDueDate <= today);

            if (userId.HasValue)
            {
                query = query.Where(x => x.UserId == userId.Value);
            }

            var dueRules = await query.ToListAsync(cancellationToken);
            if (dueRules.Count == 0) return 0;

            foreach (var rule in dueRules)
            {
                await using var dbTransaction = await _db.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable, cancellationToken);

                var current = await _db.RecurringTransactions
                    .Include(x => x.Category)
                    .SingleOrDefaultAsync(x => x.Id == rule.Id && x.IsActive, cancellationToken);

                if (current is null || current.NextDueDate > today)
                {
                    continue;
                }

                var txDate = current.NextDueDate;
                var categoryName = current.Category?.Name ?? "Recurring Expense";

                // 1. Create Transaction in user's expense history
                var newTx = new Transaction
                {
                    Amount = current.Amount,
                    Type = "Expense",
                    Description = current.Name,
                    Remarks = $"Auto-generated from recurring rule '{current.Name}' ({current.Frequency})",
                    TransactionDate = txDate,
                    CategoryId = current.CategoryId,
                    UserId = current.UserId,
                    RecurringTransactionId = current.Id
                };
                _db.Transactions.Add(newTx);
                await _db.SaveChangesAsync(cancellationToken);

                // 2. Create Alert for the user's dashboard and activity feed
                var alert = new Alert
                {
                    UserId = current.UserId,
                    Type = "Recurring",
                    Title = $"Recurring payment processed: {current.Name}",
                    Message = $"₹{current.Amount:N2} was automatically recorded under '{categoryName}' on {txDate:dd MMM yyyy}.",
                    CreatedAt = DateTime.UtcNow,
                    IsRead = false,
                    RelatedTransactionId = newTx.Id
                };
                _db.Alerts.Add(alert);

                // 3. Advance NextDueDate based on frequency
                current.NextDueDate = CalculateNextDueDate(current.NextDueDate, current.Frequency);

                await _db.SaveChangesAsync(cancellationToken);
                await dbTransaction.CommitAsync(cancellationToken);

                processedCount++;
                _logger.LogInformation("Processed recurring rule '{Name}' (ID {RuleId}) for user {UserId}. Created Transaction #{TxId} and Alert #{AlertId}.",
                    current.Name, current.Id, current.UserId, newTx.Id, alert.Id);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to process due recurring transactions.");
        }

        return processedCount;
    }

    public DateTime CalculateNextDueDate(DateTime currentDate, string frequency) => frequency switch
    {
        "Daily" => currentDate.AddDays(1),
        "Weekly" => currentDate.AddDays(7),
        "Yearly" => currentDate.AddYears(1),
        _ => currentDate.AddMonths(1) // "Monthly" default
    };
}
