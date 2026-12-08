namespace SpendSmart.Models;

/// <summary>
/// The only valid values of <see cref="Transaction.Type"/>.
/// Transfers between a user's own accounts move money but are neither income nor expense,
/// so they get their own types and are excluded from income/expense totals, reports and budgets.
/// Balance adjustments ("I actually have ₹X now") work the same way: they change an account's
/// balance but are not real income or spending.
/// </summary>
public static class TransactionTypes
{
    public const string Income = "Income";
    public const string Expense = "Expense";
    public const string Investment = "Investment";
    public const string TransferIn = "TransferIn";
    public const string TransferOut = "TransferOut";
    /// <summary>Balance correction that adds money (the user has more than was recorded).</summary>
    public const string AdjustmentIn = "AdjustmentIn";
    /// <summary>Balance correction that removes money (unrecorded spending, lost cash).</summary>
    public const string AdjustmentOut = "AdjustmentOut";

    /// <summary>Money coming into an account.</summary>
    public static bool IsInflow(string? type) => type is Income or TransferIn or AdjustmentIn;

    public static bool IsTransfer(string? type) => type is TransferIn or TransferOut;

    public static bool IsAdjustment(string? type) => type is AdjustmentIn or AdjustmentOut;

    /// <summary>Amount with the sign it has on the account balance (+ inflow, - outflow).</summary>
    public static decimal SignedAmount(string? type, decimal amount) => IsInflow(type) ? amount : -amount;
}
