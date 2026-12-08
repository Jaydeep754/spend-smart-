using Microsoft.EntityFrameworkCore;
using SpendSmart.Data;
using SpendSmart.Models;

namespace SpendSmart.Services;

public sealed record BalanceCorrectionResult(
    bool Succeeded, string Message, decimal RecordedBalance, decimal Difference, Transaction? Adjustment);

public interface IBalanceCorrectionService
{
    /// <summary>
    /// Makes an account's balance equal <paramref name="actualBalance"/> by recording the difference
    /// as an AdjustmentIn/AdjustmentOut transaction dated <paramref name="today"/>.
    /// The opening balance and past transactions are never changed, so history stays correct.
    /// </summary>
    Task<BalanceCorrectionResult> CorrectAsync(int userId, int accountId, decimal actualBalance, string? note, DateTime today);
}

public sealed class BalanceCorrectionService(SpendSmartDbContext db, IBalanceService balance) : IBalanceCorrectionService
{
    public const string CategoryName = "Balance adjustment";
    public const string CategoryType = "Adjustment";

    public async Task<BalanceCorrectionResult> CorrectAsync(int userId, int accountId, decimal actualBalance, string? note, DateTime today)
    {
        if (actualBalance < 0)
            return Fail("The actual balance can't be negative.");

        var account = await db.CashAccounts.SingleOrDefaultAsync(a => a.Id == accountId && a.UserId == userId && a.IsActive);
        if (account is null)
            return Fail("Account not found.");

        using var accountLock = await balance.LockAccountsAsync(account.Id);
        var recorded = await balance.GetBalanceAsync(userId, account.Id);
        var actual = Math.Round(actualBalance, 2);
        var difference = actual - recorded;

        if (difference == 0)
            return new(true, $"'{account.Name}' already shows ₹{actual:N2}. Nothing to correct.", recorded, 0m, null);

        var category = await GetOrCreateCategoryAsync();
        var cleanNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        var adjustment = new Transaction
        {
            UserId = userId,
            CashAccountId = account.Id,
            CategoryId = category.Id,
            Type = difference > 0 ? TransactionTypes.AdjustmentIn : TransactionTypes.AdjustmentOut,
            Amount = Math.Abs(difference),
            Description = difference > 0 ? "Balance correction (extra money)" : "Balance correction (unrecorded spending)",
            Remarks = $"Recorded balance was ₹{recorded:N2}; actual balance is ₹{actual:N2}." + (cleanNote is null ? "" : $" {cleanNote}"),
            TransactionDate = today.Date
        };
        db.Transactions.Add(adjustment);
        await db.SaveChangesAsync();

        var message = difference > 0
            ? $"'{account.Name}' corrected to ₹{actual:N2}: added ₹{difference:N2} that wasn't recorded."
            : $"'{account.Name}' corrected to ₹{actual:N2}: ₹{-difference:N2} was spent without being recorded.";
        return new(true, message, recorded, difference, adjustment);

        static BalanceCorrectionResult Fail(string message) => new(false, message, 0m, 0m, null);
    }

    private async Task<Category> GetOrCreateCategoryAsync()
    {
        var category = await db.Categories.FirstOrDefaultAsync(c => c.Name == CategoryName && c.Type == CategoryType);
        if (category is not null)
            return category;

        // Inactive so it never shows up in the income/expense category pickers or quick-add.
        category = new Category { Name = CategoryName, Type = CategoryType, Color = "#94A3B8", IsActive = false };
        db.Categories.Add(category);
        await db.SaveChangesAsync();
        return category;
    }
}
