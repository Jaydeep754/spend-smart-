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
                // Each rule is isolated: one failing rule must not stop every other user's payments.
                try
                {
                    if (await ProcessRuleAsync(rule.Id, today, cancellationToken))
                        processedCount++;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to process recurring rule {RuleId}; continuing with the next rule.", rule.Id);
                    _db.ChangeTracker.Clear();
                }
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

    /// <summary>Posts one due occurrence of a rule. Returns true when something was processed.</summary>
    private async Task<bool> ProcessRuleAsync(int ruleId, DateTime today, CancellationToken cancellationToken)
    {
        await using var dbTransaction = await _db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        var current = await _db.RecurringTransactions
            .Include(x => x.Category)
            .Include(x => x.CashAccount)
            .SingleOrDefaultAsync(x => x.Id == ruleId && x.IsActive, cancellationToken);

        if (current is null || current.NextDueDate > today)
            return false;

        // Rules that schedule an RD or SIP are reminders only: the user pays the installment from the
        // Investments page (which buys units / records the installment). Auto-posting an Expense here
        // would double-charge the account once the user pays, and would never buy any units.
        var linkedRD = await _db.RecurringDeposits
            .Include(r => r.Installments)
            .FirstOrDefaultAsync(r => r.RecurringTransactionId == current.Id, cancellationToken);
        var linkedSip = linkedRD is null
            ? await _db.MutualFundSips
                .Include(s => s.Installments)
                .FirstOrDefaultAsync(s => s.RecurringTransactionId == current.Id, cancellationToken)
            : null;

        if (linkedRD is not null || linkedSip is not null)
        {
            string name, alertType;
            decimal amount;
            if (linkedRD is not null)
            {
                name = linkedRD.Name;
                alertType = "RD_Due";
                amount = linkedRD.MonthlyInstallmentAmount;
                foreach (var inst in linkedRD.Installments.Where(i => i.Status == InstallmentStatuses.Scheduled && i.DueDate.Date <= today))
                    inst.Status = InstallmentStatuses.Due;
            }
            else
            {
                name = current.Name;
                alertType = "SIP_Due";
                amount = linkedSip!.MonthlyInstallmentAmount;
                foreach (var inst in linkedSip.Installments.Where(i => i.PaymentStatus == InstallmentStatuses.Scheduled && i.ScheduledDate.Date <= today))
                    inst.PaymentStatus = InstallmentStatuses.Due;
            }

            var alertAlreadySent = await _db.Alerts.AnyAsync(a =>
                a.UserId == current.UserId && a.Type == alertType && a.Title.Contains(name) && !a.IsRead, cancellationToken);
            if (!alertAlreadySent)
            {
                _db.Alerts.Add(new Alert
                {
                    UserId = current.UserId,
                    Type = alertType,
                    Title = $"{(linkedRD is not null ? "RD" : "SIP")} Installment Due: {name}",
                    Message = $"Installment of ₹{amount:N2} is now due. Visit your Investment Portfolio to pay.",
                    CreatedAt = DateTime.UtcNow,
                    IsRead = false
                });
            }

            // Move the reminder forward, otherwise this rule is "due" again every minute forever.
            current.NextDueDate = CalculateNextDueDate(current.NextDueDate, current.Frequency);

            await _db.SaveChangesAsync(cancellationToken);
            await dbTransaction.CommitAsync(cancellationToken);
            return true;
        }

        var txDate = current.NextDueDate;
        var categoryName = current.Category?.Name ?? "Recurring Expense";

        // Ensure a valid bank or cash account is linked to deduct from
        int targetAccountId;
        string accountName;
        if (current.CashAccount is not null && current.CashAccount.IsActive)
        {
            targetAccountId = current.CashAccount.Id;
            accountName = current.CashAccount.Name;
        }
        else
        {
            var fallbackAccount = await _db.CashAccounts
                .Where(a => a.UserId == current.UserId && a.IsActive)
                .OrderBy(a => a.Id)
                .FirstOrDefaultAsync(cancellationToken);

            if (fallbackAccount is null)
            {
                fallbackAccount = new CashAccount
                {
                    UserId = current.UserId,
                    Name = "Cash Wallet",
                    AccountType = "Cash Wallet",
                    OpeningBalance = 0m,
                    Currency = "INR",
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow
                };
                _db.CashAccounts.Add(fallbackAccount);
                await _db.SaveChangesAsync(cancellationToken);
            }

            targetAccountId = fallbackAccount.Id;
            accountName = fallbackAccount.Name;
            current.CashAccountId = targetAccountId;
        }

        // 1. Create Transaction in user's expense history linked to the chosen account
        var newTx = new Transaction
        {
            Amount = current.Amount,
            Type = TransactionTypes.Expense,
            Description = current.Name,
            Remarks = $"Auto-generated from recurring rule '{current.Name}' ({current.Frequency})",
            TransactionDate = txDate,
            CategoryId = current.CategoryId,
            UserId = current.UserId,
            CashAccountId = targetAccountId,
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
            Message = $"₹{current.Amount:N2} was deducted from {accountName} and recorded under '{categoryName}' on {txDate:dd MMM yyyy}.",
            CreatedAt = DateTime.UtcNow,
            IsRead = false,
            RelatedTransactionId = newTx.Id
        };
        _db.Alerts.Add(alert);

        // 3. Advance NextDueDate based on frequency
        current.NextDueDate = CalculateNextDueDate(current.NextDueDate, current.Frequency);

        await _db.SaveChangesAsync(cancellationToken);
        await dbTransaction.CommitAsync(cancellationToken);

        _logger.LogInformation("Processed recurring rule '{Name}' (ID {RuleId}) for user {UserId}. Deducted from Account #{AccountId} ({AccountName}). Created Transaction #{TxId} and Alert #{AlertId}.",
            current.Name, current.Id, current.UserId, targetAccountId, accountName, newTx.Id, alert.Id);
        return true;
    }

    public DateTime CalculateNextDueDate(DateTime currentDate, string frequency) => frequency switch
    {
        "Daily" => currentDate.AddDays(1),
        "Weekly" => currentDate.AddDays(7),
        "Yearly" => currentDate.AddYears(1),
        _ => currentDate.AddMonths(1) // "Monthly" default
    };
}
