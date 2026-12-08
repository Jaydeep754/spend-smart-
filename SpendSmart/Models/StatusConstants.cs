namespace SpendSmart.Models;

// The valid values of the string status/type columns. Use these instead of string literals:
// a typo in a literal compiles fine and silently matches nothing. The values are stored in the
// database, so never change an existing value; only add new ones.

/// <summary>Values of <see cref="FixedDeposit.Status"/> and <see cref="RecurringDeposit.Status"/>.</summary>
public static class DepositStatuses
{
    public const string Active = "Active";
    public const string Matured = "Matured";
    /// <summary>RD whose installments are all paid, waiting to be closed.</summary>
    public const string Completed = "Completed";
    public const string Redeemed = "Redeemed";
    public const string RedeemedPremature = "Redeemed (Premature)";
    public const string Closed = "Closed";
    public const string ClosedPremature = "Closed (Premature)";
    public const string Cancelled = "Cancelled";
}

/// <summary>Values of <see cref="RDInstallment.Status"/> and <see cref="SipInstallment.PaymentStatus"/>.</summary>
public static class InstallmentStatuses
{
    public const string Scheduled = "Scheduled";
    public const string Due = "Due";
    public const string Paid = "Paid";
    public const string Skipped = "Skipped";
    public const string Cancelled = "Cancelled";
    public const string Failed = "Failed";
}

/// <summary>Values of <see cref="StockInvestment.Status"/>.</summary>
public static class StockHoldingStatuses
{
    public const string Active = "Active";
    public const string PartiallySold = "Partially Sold";
    public const string FullySold = "Fully Sold";
}

/// <summary>Values of <see cref="MutualFundSip.Status"/>.</summary>
public static class SipStatuses
{
    public const string Active = "Active";
    public const string Paused = "Paused";
    public const string Stopped = "Stopped";
    public const string FullyRedeemed = "Fully Redeemed";
}

/// <summary>Values of <see cref="SipRedemption.RedemptionType"/>.</summary>
public static class RedemptionTypes
{
    public const string Partial = "Partial";
    public const string Full = "Full";
}

/// <summary>Values of <see cref="SupportTicket.Status"/>.</summary>
public static class TicketStatuses
{
    public const string Open = "Open";
    public const string InProgress = "In Progress";
    public const string Resolved = "Resolved";
    public const string Closed = "Closed";
}

/// <summary>Values of <see cref="AppUser.Role"/> (also the cookie's role claim).</summary>
public static class UserRoles
{
    public const string Admin = "Admin";
    public const string User = "User";
}
