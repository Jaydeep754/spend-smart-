using System.ComponentModel.DataAnnotations;

namespace SpendSmart.Models;

public sealed class AppUser
{
    public int Id { get; set; }
    [MaxLength(100)] public string UserName { get; set; } = "";
    [MaxLength(200)] public string DisplayName { get; set; } = "";
    [MaxLength(20)] public string Role { get; set; } = UserRoles.User;
    [MaxLength(500)] public string PasswordHash { get; set; } = "";
    [MaxLength(320)] public string? Email { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public bool IsSuspended { get; set; }
    [MaxLength(200)] public string? PasswordResetCodeHash { get; set; }
    public DateTime? PasswordResetCodeExpiresAt { get; set; }
    public DateTime? PasswordResetVerifiedAt { get; set; }
    public int PasswordResetFailedAttempts { get; set; }
    public ICollection<Transaction> Transactions { get; set; } = [];
    public ICollection<CashAccount> CashAccounts { get; set; } = [];
    public ICollection<FixedDeposit> FixedDeposits { get; set; } = [];
    public ICollection<RecurringDeposit> RecurringDeposits { get; set; } = [];
    public ICollection<StockInvestment> StockInvestments { get; set; } = [];
    public ICollection<MutualFundSip> MutualFundSips { get; set; } = [];
}

public sealed class AdminDashboardViewModel
{
    public int TotalUsers { get; init; }
    public int ActiveUsers { get; init; }
    public int NewUsersThisMonth { get; init; }
    public int SuspendedAccounts { get; init; }
    public int TotalTransactions { get; init; }
    public IReadOnlyList<AdminUserRowViewModel> Users { get; init; } = [];
    public int TotalTickets { get; init; }
    public int UnseenTicketsCount { get; init; }
    public IReadOnlyList<SupportTicket> RecentTickets { get; init; } = [];
    public IReadOnlyList<AdminAuditLog> RecentAuditLogs { get; init; } = [];
}

public sealed class AdminAuditLog
{
    public int Id { get; set; }
    public int AdminUserId { get; set; }
    public AppUser AdminUser { get; set; } = null!;
    [MaxLength(100)] public string ActionType { get; set; } = "";
    [MaxLength(1000)] public string Description { get; set; } = "";
    public int? TargetUserId { get; set; }
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
}

public sealed class AdminUserRowViewModel
{
    public int Id { get; init; }
    public string UserName { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string Role { get; init; } = "";
    public string? Email { get; init; }
    public bool IsSuspended { get; init; }
    public int TransactionCount { get; init; }
}

public sealed class AdminEmailViewModel
{
    [Required] public int UserId { get; set; }
    [Required, StringLength(200, MinimumLength = 1)] public string Subject { get; set; } = "";
    [Required, StringLength(5000, MinimumLength = 1)] public string Message { get; set; } = "";
}

public sealed class ProfileViewModel
{
    [Required, StringLength(200, MinimumLength = 2)] public string DisplayName { get; set; } = "";
    [EmailAddress, StringLength(320)] public string? Email { get; set; }
}

public sealed class ForgotPasswordViewModel
{
    [Required(ErrorMessage = "Enter your username or email address.")]
    [MaxLength(256)]
    [Display(Name = "Username or Email")]
    public string UserNameOrEmail { get; set; } = "";
}

public sealed class VerifyOtpViewModel
{
    [Required] public string UserName { get; set; } = "";
    [Required, StringLength(6, MinimumLength = 6)] public string Code { get; set; } = "";
}

public sealed class ChangePasswordViewModel
{
    [Required] public string UserName { get; set; } = "";
    /// <summary>One-time token proving this browser passed the OTP step.</summary>
    public string? ResetToken { get; set; }
    [Required, DataType(DataType.Password), StringLength(100, MinimumLength = 6)] public string NewPassword { get; set; } = "";
    [Required, DataType(DataType.Password), Compare(nameof(NewPassword))] public string ConfirmPassword { get; set; } = "";
}

public sealed class Category
{
    public int Id { get; set; }
    [MaxLength(100)] public string Name { get; set; } = "";
    [MaxLength(20)] public string Type { get; set; } = "Expense";
    [MaxLength(20)] public string Color { get; set; } = "#0F766E";
    public bool IsActive { get; set; } = true;
    public ICollection<Transaction> Transactions { get; set; } = [];
}

public sealed class Transaction
{
    public int Id { get; set; }
    [Required] public decimal Amount { get; set; }
    [MaxLength(20)] public string Type { get; set; } = "Expense";
    [MaxLength(200)] public string Description { get; set; } = "";
    [MaxLength(1000)] public string Remarks { get; set; } = "";
    public DateTime TransactionDate { get; set; } = DateTime.Today;
    public int CategoryId { get; set; }
    public Category Category { get; set; } = null!;
    public int? CashAccountId { get; set; }
    public CashAccount? CashAccount { get; set; }
    public int UserId { get; set; }
    public AppUser User { get; set; } = null!;
    public int? RecurringTransactionId { get; set; }
    public RecurringTransaction? RecurringTransaction { get; set; }
    /// <summary>Shared by the TransferOut and TransferIn legs of one wallet-to-wallet transfer.</summary>
    public Guid? TransferGroupId { get; set; }
}

/// <summary>A user's savings goal (previously kept in a shared in-memory list).</summary>
public sealed class SavingsGoal
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public AppUser User { get; set; } = null!;
    [MaxLength(200)] public string Name { get; set; } = "";
    public decimal Target { get; set; }
    public decimal Saved { get; set; }
    public DateTime TargetDate { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class Alert
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public AppUser User { get; set; } = null!;
    [MaxLength(50)] public string Type { get; set; } = "Recurring";
    [MaxLength(200)] public string Title { get; set; } = "";
    [MaxLength(500)] public string Message { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public bool IsRead { get; set; } = false;
    public int? RelatedTransactionId { get; set; }
    public Transaction? RelatedTransaction { get; set; }
}

public sealed class RecurringTransaction
{
    public int Id { get; set; }
    [Required, MaxLength(200)] public string Name { get; set; } = "";
    [Required] public decimal Amount { get; set; }
    [Required, MaxLength(20)] public string Frequency { get; set; } = "Monthly";
    public DateTime NextDueDate { get; set; } = DateTime.Today;
    public bool IsActive { get; set; } = true;
    public int CategoryId { get; set; }
    public Category Category { get; set; } = null!;
    public int? CashAccountId { get; set; }
    public CashAccount? CashAccount { get; set; }
    public int UserId { get; set; }
    public AppUser User { get; set; } = null!;
}

public sealed class RecurringTransactionViewModel
{
    [Required, StringLength(200, MinimumLength = 1)]
    public string Name { get; set; } = "";

    [Required, Range(0.01, 999999999)]
    public decimal Amount { get; set; }

    [Required]
    public string Frequency { get; set; } = "Monthly";

    [DataType(DataType.Date)]
    public DateTime NextDueDate { get; set; } = DateTime.Today;

    [Required]
    public int CategoryId { get; set; }

    public int? CashAccountId { get; set; }
    public string? SelectedAccountChoice { get; set; }
    public string? CustomAccountName { get; set; }
    public string? CustomAccountType { get; set; }
}

public sealed class LoginViewModel
{
    [Required(ErrorMessage = "Username or email is required.")]
    [Display(Name = "Username or Email")]
    public string UserNameOrEmail { get; set; } = "";

    // For backwards compatibility
    public string UserName { get => UserNameOrEmail; set => UserNameOrEmail = value; }

    [Required(ErrorMessage = "Password is required.")]
    [DataType(DataType.Password)]
    public string Password { get; set; } = "";

    public bool RememberMe { get; set; }
}

public sealed class RegisterViewModel
{
    [Required(ErrorMessage = "Email address is required.")]
    [EmailAddress(ErrorMessage = "Please enter a valid email address.")]
    [StringLength(320, ErrorMessage = "Email cannot exceed 320 characters.")]
    [Display(Name = "Email address")]
    public string Email { get; set; } = "";

    [Required(ErrorMessage = "Username is required.")]
    [StringLength(100, MinimumLength = 3, ErrorMessage = "Username must be between 3 and 100 characters.")]
    [RegularExpression(@"^[a-zA-Z0-9_\.\-]+$", ErrorMessage = "Username can only contain letters, numbers, hyphens, dots, and underscores.")]
    [Display(Name = "Username")]
    public string UserName { get; set; } = "";

    [Required(ErrorMessage = "Password is required.")]
    [DataType(DataType.Password)]
    [StringLength(100, MinimumLength = 6, ErrorMessage = "Password must be at least 6 characters long.")]
    public string Password { get; set; } = "";

    [Required(ErrorMessage = "Please confirm your password.")]
    [DataType(DataType.Password)]
    [Compare(nameof(Password), ErrorMessage = "Passwords do not match.")]
    [Display(Name = "Confirm password")]
    public string ConfirmPassword { get; set; } = "";
}

public sealed class TransactionViewModel
{
    public int Id { get; set; }
    [Required, Range(0.01, 999999999)] public decimal Amount { get; set; }
    [Required] public string Type { get; set; } = "Expense";
    public int CategoryId { get; set; }
    public string CategoryName { get; set; } = "";
    // Optional on the form: nullable so ASP.NET doesn't treat them as implicitly [Required].
    [MaxLength(200)] public string? Description { get; set; } = "";
    [MaxLength(1000)] public string? Remarks { get; set; } = "";
    public int? CashAccountId { get; set; }
    public string? CashAccountName { get; set; }
    [DataType(DataType.Date)] public DateTime TransactionDate { get; set; } = DateTime.Today;
}

public sealed class DashboardViewModel
{
    public decimal Income { get; init; }
    public decimal Expense { get; init; }
    public decimal Balance => Income - Expense;
    public decimal AvailableCash { get; init; }
    public decimal InvestmentContributionsThisMonth { get; init; }
    public decimal MonthlyCashFlow => Income - Expense - InvestmentContributionsThisMonth;
    public decimal TotalInvestedPrincipal { get; init; }
    public decimal CurrentPortfolioValue { get; init; }
    public decimal NetWorth => AvailableCash + CurrentPortfolioValue;

    public string SelectedPeriod { get; init; } = "this-month";
    public string SelectedPeriodLabel { get; init; } = "This month";
    public decimal CashWalletBalance { get; init; }
    public decimal BankAccountsBalance { get; init; }
    public IReadOnlyList<CashAccountViewModel> Accounts { get; init; } = [];

    public int TotalAccountsCount { get; init; }
    public IReadOnlyList<Transaction> RecentTransactions { get; init; } = [];
    public IReadOnlyList<CategoryTotal> ExpenseByCategory { get; init; } = [];
    public IReadOnlyList<MonthlyTotal> MonthlyTotals { get; init; } = [];
    public IReadOnlyList<InsightTotal> IncomeInsights { get; init; } = [];
    public IReadOnlyList<InsightTotal> ExpenseInsights { get; init; } = [];
    public IReadOnlyList<Alert> Alerts { get; init; } = [];
    public IReadOnlyList<RecurringTransaction> UpcomingRecurring { get; init; } = [];
    public IReadOnlyList<FixedDeposit> UpcomingFDMaturities { get; init; } = [];
    public IReadOnlyList<RDInstallment> UpcomingRDInstallments { get; init; } = [];
}

public sealed record CategoryTotal(string Category, decimal Amount, string Color);
public sealed record MonthlyTotal(string Label, decimal Income, decimal Expense);
public sealed record InsightTotal(string Category, decimal Amount, decimal Percentage, string Color);


public sealed class SupportTicket
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public AppUser User { get; set; } = null!;

    [MaxLength(200)] public string Subject { get; set; } = "";
    [MaxLength(50)] public string Category { get; set; } = "Bug / Error";
    [MaxLength(20)] public string Priority { get; set; } = "Medium";
    [MaxLength(4000)] public string Description { get; set; } = "";
    [MaxLength(30)] public string Status { get; set; } = TicketStatuses.Open; // Open, In Progress, Resolved, Closed
    public bool IsSeenByAdmin { get; set; } = false;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }

    [MaxLength(4000)] public string? AdminNotes { get; set; }
    public int? ResolvedByAdminId { get; set; }
    public AppUser? ResolvedByAdmin { get; set; }
    public DateTime? ResolvedAt { get; set; }
}

public sealed class CreateTicketViewModel
{
    [Required(ErrorMessage = "Please provide a subject for your problem report.")]
    [StringLength(200, MinimumLength = 3, ErrorMessage = "Subject must be between 3 and 200 characters.")]
    [Display(Name = "Subject")]
    public string Subject { get; set; } = "";

    [Required(ErrorMessage = "Please select a category.")]
    [MaxLength(50)]
    [Display(Name = "Category")]
    public string Category { get; set; } = "Bug / Error";

    [Required(ErrorMessage = "Please select a priority.")]
    [MaxLength(20)]
    [Display(Name = "Priority")]
    public string Priority { get; set; } = "Medium";

    [Required(ErrorMessage = "Please describe the problem you encountered.")]
    [StringLength(4000, MinimumLength = 3, ErrorMessage = "Description must be at least 3 characters.")]
    [Display(Name = "Description")]
    public string Description { get; set; } = "";
}

public sealed class UpdateTicketResolutionViewModel
{
    [Required]
    public int TicketId { get; set; }

    [Required(ErrorMessage = "Please select a resolution status.")]
    [MaxLength(30)]
    [Display(Name = "Resolution Status")]
    public string Status { get; set; } = TicketStatuses.Resolved;

    [MaxLength(4000, ErrorMessage = "Resolution notes cannot exceed 4000 characters.")]
    [Display(Name = "Admin Resolution Notes")]
    public string? AdminNotes { get; set; }
}

public sealed class HelpCenterIndexViewModel
{
    public bool IsAdmin { get; init; }
    public bool IsAuthenticated { get; init; }
    public IReadOnlyList<SupportTicket> Tickets { get; init; } = [];
    public CreateTicketViewModel NewTicket { get; init; } = new();

    // Admin Metrics
    public int TotalTickets { get; init; }
    public int OpenTickets { get; init; }
    public int InProgressTickets { get; init; }
    public int ResolvedTickets { get; init; }
    public string? SelectedStatusFilter { get; init; }
}


public sealed class Budget
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public AppUser User { get; set; } = null!;
    public int CategoryId { get; set; }
    public Category Category { get; set; } = null!;
    public decimal MonthlyLimit { get; set; }
    public int Month { get; set; }
    public int Year { get; set; }
    public bool EmailAlertSent { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class BudgetViewModel
{
    public int Id { get; set; }
    public int CategoryId { get; set; }
    public string CategoryName { get; set; } = "";
    public string CategoryColor { get; set; } = "#0F766E";
    public decimal Limit { get; set; }
    public decimal Spent { get; set; }
    public decimal Percentage => Limit <= 0 ? 0 : Math.Min(100, Math.Round(Spent / Limit * 100, 1));
    public bool IsNinetyPercentOrMore => Limit > 0 && (Spent / Limit) >= 0.90m;
    public bool IsExceeded => Limit > 0 && Spent >= Limit;
}

public sealed class BudgetPageViewModel
{
    public string MonthName { get; set; } = "";
    public int Month { get; set; }
    public int Year { get; set; }
    public IReadOnlyList<BudgetViewModel> Budgets { get; set; } = [];
    public IReadOnlyList<Category> AvailableCategories { get; set; } = [];
}


// -------------------------------------------------------------
// Cash & Bank Account Management
// -------------------------------------------------------------
public sealed class CashAccount
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public AppUser User { get; set; } = null!;

    [Required, MaxLength(100)]
    public string Name { get; set; } = "";

    [Required, MaxLength(50)]
    public string AccountType { get; set; } = "Savings Bank"; // "Cash Wallet", "Savings Bank", "Salary Account", "Digital Wallet"

    public decimal OpeningBalance { get; set; }

    [MaxLength(10)]
    public string Currency { get; set; } = "INR";

    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }

    public ICollection<Transaction> Transactions { get; set; } = [];
    public ICollection<FixedDeposit> FixedDeposits { get; set; } = [];
    public ICollection<RecurringDeposit> RecurringDeposits { get; set; } = [];
    public ICollection<StockInvestment> StockInvestments { get; set; } = [];
    public ICollection<MutualFundSip> MutualFundSips { get; set; } = [];
}

public sealed class CashAccountViewModel
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string AccountType { get; set; } = "";
    public decimal OpeningBalance { get; set; }
    public decimal CurrentBalance { get; set; }
    public string Currency { get; set; } = "INR";
    public bool IsActive { get; set; }
    public int TransactionCount { get; set; }
    /// <summary>Net of all balance corrections so far (negative = money that went unrecorded).</summary>
    public decimal AdjustmentTotal { get; set; }
}

public sealed class CreateCashAccountViewModel
{
    [Required(ErrorMessage = "Account name is required (e.g. SBI Savings, Cash Wallet).")]
    [StringLength(100, MinimumLength = 2, ErrorMessage = "Account name must be between 2 and 100 characters.")]
    [Display(Name = "Account Name")]
    public string Name { get; set; } = "";

    [Required(ErrorMessage = "Please select an account type.")]
    [MaxLength(50)]
    [Display(Name = "Account Type")]
    public string AccountType { get; set; } = "Savings Bank";

    [Required(ErrorMessage = "Opening balance is required.")]
    [Range(0, 999999999, ErrorMessage = "Opening balance cannot be negative.")]
    [Display(Name = "Opening Balance (₹)")]
    public decimal OpeningBalance { get; set; } = 0m;
}

public sealed class TransferFundsViewModel
{
    [Required(ErrorMessage = "Please select the source account to transfer from.")]
    [Display(Name = "From Account")]
    public int SourceAccountId { get; set; }

    [Required(ErrorMessage = "Please select the destination account to transfer to.")]
    [Display(Name = "To Account")]
    public int DestinationAccountId { get; set; }

    [Required(ErrorMessage = "Transfer amount is required.")]
    [Range(0.01, 999999999, ErrorMessage = "Transfer amount must be greater than ₹0.00.")]
    [Display(Name = "Transfer Amount (₹)")]
    public decimal Amount { get; set; }

    [MaxLength(200)]
    [Display(Name = "Note / Remarks")]
    public string? Remarks { get; set; }
}

/// <summary>"I actually have ₹X in this account now." Posted from the Correct balance modal.</summary>
public sealed class CorrectBalanceViewModel
{
    public int CashAccountId { get; set; }

    [Required(ErrorMessage = "Enter the balance you actually have.")]
    [Range(0, 999999999, ErrorMessage = "The actual balance can't be negative.")]
    [Display(Name = "Actual balance now (₹)")]
    public decimal ActualBalance { get; set; }

    [MaxLength(200)]
    public string? Note { get; set; }
}

public sealed class WalletsPageViewModel
{
    public bool IsAuthenticated { get; set; }
    public decimal TotalBalance { get; set; }
    public decimal TotalInflow { get; set; }
    public decimal TotalOutflow { get; set; }
    public IReadOnlyList<CashAccountViewModel> Accounts { get; set; } = [];
    public CreateCashAccountViewModel NewAccount { get; set; } = new();
    public TransferFundsViewModel TransferModel { get; set; } = new();
}

// -------------------------------------------------------------
// Investment Portfolio Modules (FD, RD, Stocks, SIP)
// -------------------------------------------------------------

public sealed class FixedDeposit
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public AppUser User { get; set; } = null!;

    [Required, MaxLength(150)]
    public string InstitutionName { get; set; } = ""; // e.g. "HDFC Bank", "State Bank of India"

    [Required, MaxLength(150)]
    public string Name { get; set; } = ""; // e.g. "FD - 1 Year Term", "Tax Saver FD"

    [MaxLength(100)]
    public string? BankReferenceNumber { get; set; }

    [Range(0.01, 999999999)]
    public decimal PrincipalAmount { get; set; }

    [Range(0, 100)]
    public decimal AnnualInterestRate { get; set; } // e.g. 7.1%

    public DateTime OpeningDate { get; set; }
    public DateTime MaturityDate { get; set; }

    public decimal ExpectedMaturityAmount { get; set; }

    [MaxLength(30)]
    public string InterestCalculationMethod { get; set; } = "Compound"; // "Simple", "Compound"

    [MaxLength(50)]
    public string? CompoundingFrequency { get; set; } // "Monthly", "Quarterly", "Half-Yearly", "Annually" - NULL for Simple

    [MaxLength(50)]
    public string InterestPayoutFrequency { get; set; } = "At maturity"; // "At maturity", "Monthly payout", "Quarterly payout", "Half-yearly payout", "Yearly payout"

    public int CashAccountId { get; set; }
    public CashAccount CashAccount { get; set; } = null!;

    [MaxLength(30)]
    public string Status { get; set; } = DepositStatuses.Active; // "Active", "Matured", "Redeemed", "Closed"

    public decimal? PrematurePenaltyRate { get; set; }
    public decimal? PenaltyAmount { get; set; }
    public decimal? TaxDeducted { get; set; }
    public decimal InterestPaidPreviously { get; set; } = 0m;

    public DateTime? ActualRedemptionDate { get; set; }
    public decimal? ActualSettlementAmount { get; set; }
    public decimal? ConfirmedInterestReceived { get; set; }

    public int? ReceivingCashAccountId { get; set; }
    public CashAccount? ReceivingCashAccount { get; set; }

    [MaxLength(1000)]
    public string? Notes { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? MaturedAt { get; set; }
    public decimal? ActualMaturityReceived { get; set; }
    public int? FundingTransactionId { get; set; }
    public int? MaturityTransactionId { get; set; }
}

public sealed class RecurringDeposit
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public AppUser User { get; set; } = null!;

    [Required, MaxLength(150)]
    public string InstitutionName { get; set; } = ""; // e.g. "ICICI Bank"

    [Required, MaxLength(150)]
    public string Name { get; set; } = ""; // e.g. "Monthly Savings RD"

    [MaxLength(100)]
    public string? BankReferenceNumber { get; set; }

    [Range(0.01, 999999999)]
    public decimal MonthlyInstallmentAmount { get; set; }

    public DateTime OpeningDate { get; set; }
    public DateTime FirstInstallmentDate { get; set; }

    [Range(1, 31)]
    public int InstallmentDay { get; set; } // 1..31

    public DateTime MaturityDate { get; set; }

    [Range(0, 100)]
    public decimal? AnnualInterestRate { get; set; }

    [MaxLength(30)]
    public string InterestCalculationMethod { get; set; } = "Compound"; // "Simple", "Compound"

    [MaxLength(50)]
    public string? CompoundingFrequency { get; set; } = "Quarterly"; // "Monthly", "Quarterly", "Half-Yearly", "Annually" - NULL for Simple

    [MaxLength(50)]
    public string InterestPayoutConvention { get; set; } = "At maturity"; // "At maturity"

    public int TotalExpectedInstallments { get; set; }
    public int PaidInstallmentsCount { get; set; }
    public decimal TotalPrincipalPaid { get; set; }

    public decimal? ExpectedMaturityAmount { get; set; }

    public int CashAccountId { get; set; }
    public CashAccount CashAccount { get; set; } = null!;

    public int? RecurringTransactionId { get; set; }
    public RecurringTransaction? RecurringTransaction { get; set; }

    [MaxLength(30)]
    public string Status { get; set; } = DepositStatuses.Active; // "Active", "Matured", "Cancelled", "Closed"

    public decimal? PrematurePenaltyRate { get; set; }
    public decimal? PenaltyAmount { get; set; }
    public decimal? TaxDeducted { get; set; }
    public decimal InterestPaidPreviously { get; set; } = 0m;

    public DateTime? ActualClosureDate { get; set; }
    public decimal? ActualSettlementAmount { get; set; }
    public decimal? ConfirmedInterestReceived { get; set; }

    public int? ReceivingCashAccountId { get; set; }
    public CashAccount? ReceivingCashAccount { get; set; }

    public int? SettlementTransactionId { get; set; }
    public Transaction? SettlementTransaction { get; set; }

    [MaxLength(1000)]
    public string? Notes { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<RDInstallment> Installments { get; set; } = [];
}

public sealed class RDInstallment
{
    public int Id { get; set; }
    public int RecurringDepositId { get; set; }
    public RecurringDeposit RecurringDeposit { get; set; } = null!;

    public int InstallmentNumber { get; set; }
    public DateTime DueDate { get; set; }
    public decimal Amount { get; set; }

    [MaxLength(30)]
    public string Status { get; set; } = InstallmentStatuses.Scheduled; // "Scheduled", "Due", "Paid", "Skipped", "Cancelled", "Failed"

    public DateTime? PaidAt { get; set; }
    public decimal? AmountPaid { get; set; }
    public int? FundingCashAccountId { get; set; }
    public CashAccount? FundingCashAccount { get; set; }
    public int? PaymentTransactionId { get; set; }
    public Transaction? PaymentTransaction { get; set; }

    [MaxLength(500)]
    public string? Notes { get; set; }
}

public sealed class StockInvestment
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public AppUser User { get; set; } = null!;

    [Required(ErrorMessage = "Stock name is required."), MaxLength(100)]
    public string StockName { get; set; } = ""; // e.g. "TCS", "Reliance", "XYZ"

    [MaxLength(50)]
    public string? Symbol { get; set; } // e.g. "TCS.NS", "RELIANCE"

    public decimal? Quantity { get; set; }
    public decimal? BuyPrice { get; set; }

    [Range(0.01, 999999999, ErrorMessage = "Investment amount must be greater than ₹0.00.")]
    public decimal InvestmentAmount { get; set; }

    public decimal? RemainingAmount { get; set; } // Cost basis remaining in active holdings

    public DateTime InvestmentDate { get; set; } = DateTime.Today;

    public int CashAccountId { get; set; }
    public CashAccount CashAccount { get; set; } = null!;

    public decimal? CurrentEstimatedValue { get; set; } // Optional manual estimated valuation

    [MaxLength(30)]
    public string Status { get; set; } = StockHoldingStatuses.Active; // "Active", "Partially Sold", "Fully Sold"

    [MaxLength(1000)]
    public string? Notes { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
    public int? FundingTransactionId { get; set; }

    public ICollection<StockPurchase> Purchases { get; set; } = [];
    public ICollection<StockSale> Sales { get; set; } = [];
}

public sealed class StockPurchase
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public AppUser User { get; set; } = null!;

    public int StockInvestmentId { get; set; }
    public StockInvestment StockInvestment { get; set; } = null!;

    [Required, MaxLength(100)]
    public string StockName { get; set; } = "";

    [MaxLength(50)]
    public string? Symbol { get; set; }

    public int Quantity { get; set; }
    public decimal PurchasePrice { get; set; }
    public decimal TotalAmount { get; set; }

    public DateTime PurchaseDate { get; set; } = DateTime.Today;

    public int CashAccountId { get; set; }
    public CashAccount CashAccount { get; set; } = null!;

    public int? TransactionId { get; set; }
    public Transaction? Transaction { get; set; }

    [MaxLength(100)]
    public string? ClientRequestId { get; set; }

    [MaxLength(1000)]
    public string? Notes { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class StockSale
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public AppUser User { get; set; } = null!;

    public int StockInvestmentId { get; set; }
    public StockInvestment StockInvestment { get; set; } = null!;

    [Required, MaxLength(100)]
    public string StockName { get; set; } = "";

    [MaxLength(50)]
    public string? Symbol { get; set; }

    public decimal? QuantitySold { get; set; }
    public decimal? SalePrice { get; set; }

    [Range(0.01, 999999999)]
    public decimal SaleProceeds { get; set; } // Total cash received (Selling Price * Quantity Sold)

    [Range(0, 999999999)]
    public decimal CostBasis { get; set; } // Purchase cost allocated to sold portion (Average Purchase Price * Quantity Sold)

    public decimal RealisedGainLoss { get; set; } // SaleProceeds - CostBasis

    public DateTime SaleDate { get; set; } = DateTime.Today;

    public int CashAccountId { get; set; }
    public CashAccount CashAccount { get; set; } = null!;

    public int? TransactionId { get; set; }
    public Transaction? Transaction { get; set; }

    [MaxLength(100)]
    public string? ClientRequestId { get; set; }

    [MaxLength(1000)]
    public string? Notes { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// -------------------------------------------------------------
// Mutual Fund SIP Entities
// -------------------------------------------------------------

public sealed class MutualFundSip
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public AppUser User { get; set; } = null!;

    [Required(ErrorMessage = "Mutual fund company name is required."), MaxLength(150)]
    public string FundName { get; set; } = ""; // e.g. "HDFC Mutual Fund", "SBI Mutual Fund"

    [Required(ErrorMessage = "Scheme name is required."), MaxLength(200)]
    public string SchemeName { get; set; } = ""; // e.g. "HDFC Top 100 Fund - Direct Growth"

    [MaxLength(50)]
    public string? SchemeType { get; set; } // e.g. "Equity - Large Cap", "Debt", "Hybrid", "Index"

    [MaxLength(50)]
    public string? SchemeCode { get; set; } // e.g. AMFI Code / ISIN

    [Range(0.01, 999999999, ErrorMessage = "SIP installment amount must be greater than zero.")]
    public decimal MonthlyInstallmentAmount { get; set; }

    public DateTime StartDate { get; set; } = DateTime.Today;

    [Range(1, 31, ErrorMessage = "Monthly payment day must be between 1 and 31.")]
    public int PaymentDay { get; set; } = 10;

    public int CashAccountId { get; set; }
    public CashAccount CashAccount { get; set; } = null!;

    public decimal? LatestNAV { get; set; }
    public DateTime? LatestNAVDate { get; set; }

    public decimal TotalInvestedAmount { get; set; } // Cumulative investment across all paid installments
    public decimal RemainingCostBasis { get; set; } // Cost basis of current unsold units
    public decimal TotalUnitsHeld { get; set; } // Current unsold units
    public decimal AverageCostPerUnit { get; set; } // RemainingCostBasis / TotalUnitsHeld

    [MaxLength(30)]
    public string Status { get; set; } = SipStatuses.Active; // "Active", "Paused", "Stopped", "Fully Redeemed"

    [MaxLength(1000)]
    public string? Notes { get; set; }

    public DateTime? NextDueDate { get; set; }

    public int? RecurringTransactionId { get; set; }
    public RecurringTransaction? RecurringTransaction { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }

    public ICollection<SipInstallment> Installments { get; set; } = [];
    public ICollection<SipRedemption> Redemptions { get; set; } = [];
    public ICollection<SipModificationHistory> Modifications { get; set; } = [];
}

public sealed class SipInstallment
{
    public int Id { get; set; }
    public int MutualFundSipId { get; set; }
    public MutualFundSip MutualFundSip { get; set; } = null!;

    public int InstallmentNumber { get; set; }
    public DateTime ScheduledDate { get; set; }
    public DateTime? PaymentDate { get; set; }

    [Range(0.01, 999999999)]
    public decimal InvestmentAmount { get; set; }

    public decimal? ApplicableNAV { get; set; }
    public DateTime? NAVDate { get; set; }
    public decimal? UnitsPurchased { get; set; }

    public int CashAccountId { get; set; }
    public CashAccount CashAccount { get; set; } = null!;

    [MaxLength(30)]
    public string PaymentStatus { get; set; } = InstallmentStatuses.Scheduled; // "Scheduled", "Due", "Paid", "Skipped", "Failed"

    public int? PaymentTransactionId { get; set; }
    public Transaction? PaymentTransaction { get; set; }

    [MaxLength(100)]
    public string? ClientRequestId { get; set; }

    [MaxLength(1000)]
    public string? Notes { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class SipRedemption
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public AppUser User { get; set; } = null!;

    public int MutualFundSipId { get; set; }
    public MutualFundSip MutualFundSip { get; set; } = null!;

    [MaxLength(30)]
    public string RedemptionType { get; set; } = RedemptionTypes.Partial; // "Partial", "Full"

    [Range(0.0001, 999999999)]
    public decimal UnitsRedeemed { get; set; }

    [Range(0.0001, 999999999)]
    public decimal RedemptionNAV { get; set; }

    public DateTime NAVDate { get; set; } = DateTime.Today;

    [Range(0.01, 999999999)]
    public decimal GrossProceeds { get; set; }

    [Range(0, 999999999)]
    public decimal CostBasis { get; set; }

    public decimal RealisedProfitLoss { get; set; } // GrossProceeds - CostBasis

    public DateTime RedemptionDate { get; set; } = DateTime.Today;

    public int CashAccountId { get; set; }
    public CashAccount CashAccount { get; set; } = null!;

    public int? TransactionId { get; set; }
    public Transaction? Transaction { get; set; }

    [MaxLength(100)]
    public string? ClientRequestId { get; set; }

    [MaxLength(1000)]
    public string? Notes { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class SipModificationHistory
{
    public int Id { get; set; }
    public int MutualFundSipId { get; set; }
    public MutualFundSip MutualFundSip { get; set; } = null!;

    public decimal PreviousAmount { get; set; }
    public decimal NewAmount { get; set; }

    public DateTime ModificationDate { get; set; } = DateTime.UtcNow;
    public DateTime EffectiveDate { get; set; }

    public int? PreviousCashAccountId { get; set; }
    public CashAccount? PreviousCashAccount { get; set; }

    public int? NewCashAccountId { get; set; }
    public CashAccount? NewCashAccount { get; set; }

    [MaxLength(1000)]
    public string? Notes { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// -------------------------------------------------------------
// Investment ViewModels
// -------------------------------------------------------------

public sealed class CreateFixedDepositViewModel
{
    [Required(ErrorMessage = "Financial institution name is required (e.g. SBI, HDFC).")]
    [MaxLength(150)]
    [Display(Name = "Bank / Institution")]
    public string InstitutionName { get; set; } = "";

    [Required(ErrorMessage = "FD name / reference is required.")]
    [MaxLength(150)]
    [Display(Name = "FD Name / Reference")]
    public string Name { get; set; } = "";

    [MaxLength(100)]
    [Display(Name = "Bank Reference / Certificate #")]
    public string? BankReferenceNumber { get; set; }

    [Required(ErrorMessage = "Principal amount is required.")]
    [Range(0.01, 999999999, ErrorMessage = "Principal amount must be greater than ₹0.00.")]
    [Display(Name = "Principal Amount (₹)")]
    public decimal PrincipalAmount { get; set; }

    [Required(ErrorMessage = "Annual interest rate is required.")]
    [Range(0, 100, ErrorMessage = "Interest rate must be between 0% and 100%.")]
    [Display(Name = "Annual Interest Rate (%)")]
    public decimal AnnualInterestRate { get; set; } = 7.0m;

    [Required(ErrorMessage = "Opening date is required.")]
    [DataType(DataType.Date)]
    [Display(Name = "Opening Date")]
    public DateTime OpeningDate { get; set; } = DateTime.Today;

    [Required(ErrorMessage = "Maturity date is required.")]
    [DataType(DataType.Date)]
    [Display(Name = "Maturity Date")]
    public DateTime MaturityDate { get; set; } = DateTime.Today.AddYears(1);

    [Required(ErrorMessage = "Interest calculation method is required.")]
    [MaxLength(30)]
    [Display(Name = "Interest Calculation Method")]
    public string InterestCalculationMethod { get; set; } = "Compound"; // "Simple", "Compound"

    [MaxLength(50)]
    [Display(Name = "Compounding Frequency")]
    public string? CompoundingFrequency { get; set; } = "Quarterly"; // Show only for Compound, NULL for Simple

    [Required(ErrorMessage = "Interest payout frequency is required.")]
    [MaxLength(50)]
    [Display(Name = "Interest Payout Frequency")]
    public string InterestPayoutFrequency { get; set; } = "At maturity"; // "At maturity", "Monthly payout", "Quarterly payout", "Half-yearly payout", "Yearly payout"

    [Display(Name = "Premature Closure Penalty Rate (% p.a.)")]
    [Range(0, 20, ErrorMessage = "Penalty rate must be between 0% and 20%.")]
    public decimal? PrematurePenaltyRate { get; set; } = 1.0m;

    [Display(Name = "Bank-Provided Maturity Amount (Optional Override)")]
    public decimal? ManualMaturityAmount { get; set; }

    [Required(ErrorMessage = "Please select the source cash account to fund this FD.")]
    [Display(Name = "Fund From Account")]
    public int CashAccountId { get; set; }

    [MaxLength(1000)]
    [Display(Name = "Notes")]
    public string? Notes { get; set; }
}

public sealed class RedeemFixedDepositViewModel
{
    [Required]
    public int Id { get; set; }

    [Required(ErrorMessage = "Actual redemption date is required.")]
    [DataType(DataType.Date)]
    [Display(Name = "Actual Redemption Date")]
    public DateTime ActualRedemptionDate { get; set; } = DateTime.Today;

    [Required(ErrorMessage = "Please select the account to receive proceeds.")]
    [Display(Name = "Credit Proceeds To Account")]
    public int ReceivingCashAccountId { get; set; }

    [Display(Name = "Bank-Confirmed Net Settlement Amount (Optional Override)")]
    public decimal? ActualSettlementAmount { get; set; }

    [Display(Name = "Premature Penalty Deducted (₹)")]
    public decimal? ManualPenalty { get; set; }

    [Display(Name = "Tax / TDS Deducted (₹)")]
    public decimal? ManualTds { get; set; }

    [MaxLength(500)]
    [Display(Name = "Settlement Remarks / Reference #")]
    public string? Notes { get; set; }
}

public sealed class CreateRecurringDepositViewModel
{
    [Required(ErrorMessage = "Financial institution name is required.")]
    [MaxLength(150)]
    [Display(Name = "Bank / Institution")]
    public string InstitutionName { get; set; } = "";

    [Required(ErrorMessage = "RD name / reference is required.")]
    [MaxLength(150)]
    [Display(Name = "RD Name / Reference")]
    public string Name { get; set; } = "";

    [MaxLength(100)]
    [Display(Name = "Bank Reference / Account #")]
    public string? BankReferenceNumber { get; set; }

    [Required(ErrorMessage = "Monthly installment amount is required.")]
    [Range(0.01, 999999999, ErrorMessage = "Installment amount must be greater than ₹0.00.")]
    [Display(Name = "Monthly Installment (₹)")]
    public decimal MonthlyInstallmentAmount { get; set; }

    [Required(ErrorMessage = "Opening date is required.")]
    [DataType(DataType.Date)]
    [Display(Name = "Opening Date")]
    public DateTime OpeningDate { get; set; } = DateTime.Today;

    [Required(ErrorMessage = "First installment date is required.")]
    [DataType(DataType.Date)]
    [Display(Name = "First Installment Date")]
    public DateTime FirstInstallmentDate { get; set; } = DateTime.Today;

    [Required, Range(1, 31, ErrorMessage = "Monthly installment day must be between 1 and 31.")]
    [Display(Name = "Installment Day (1-31)")]
    public int InstallmentDay { get; set; } = 10;

    [Required, Range(1, 120, ErrorMessage = "Tenure must be between 1 and 120 months.")]
    [Display(Name = "Tenure (in months)")]
    public int TotalMonths { get; set; } = 12;
    public int? TenureMonths { get => TotalMonths; set { if (value.HasValue && value.Value > 0) TotalMonths = value.Value; } }

    [Range(0, 100, ErrorMessage = "Interest rate must be between 0% and 100%.")]
    [Display(Name = "Interest Rate (% p.a.)")]
    public decimal? AnnualInterestRate { get; set; } = 6.5m;

    [Required(ErrorMessage = "Interest calculation method is required.")]
    [MaxLength(30)]
    [Display(Name = "Interest Calculation Method")]
    public string InterestCalculationMethod { get; set; } = "Compound"; // "Simple", "Compound"

    [MaxLength(50)]
    [Display(Name = "Compounding Frequency")]
    public string? CompoundingFrequency { get; set; } = "Quarterly"; // Show only for Compound, NULL for Simple

    [MaxLength(50)]
    [Display(Name = "Interest Payout Convention")]
    public string InterestPayoutConvention { get; set; } = "At maturity";

    [Display(Name = "Premature Closure Penalty Rate (% p.a.)")]
    [Range(0, 20, ErrorMessage = "Penalty rate must be between 0% and 20%.")]
    public decimal? PrematurePenaltyRate { get; set; } = 1.0m;

    [Display(Name = "Bank-Provided Maturity Amount (Optional Override)")]
    public decimal? ManualMaturityAmount { get; set; }

    [Required(ErrorMessage = "Please select the source cash account for installments.")]
    [Display(Name = "Fund From Account")]
    public int CashAccountId { get; set; }

    [MaxLength(1000)]
    [Display(Name = "Notes")]
    public string? Notes { get; set; }
}

public sealed class CloseRecurringDepositViewModel
{
    [Required]
    public int Id { get; set; }

    [Required(ErrorMessage = "Actual closure date is required.")]
    [DataType(DataType.Date)]
    [Display(Name = "Actual Closure Date")]
    public DateTime ActualClosureDate { get; set; } = DateTime.Today;

    [Required(ErrorMessage = "Please select the account to receive proceeds.")]
    [Display(Name = "Credit Proceeds To Account")]
    public int ReceivingCashAccountId { get; set; }

    [Display(Name = "Bank-Confirmed Net Settlement Amount (Optional Override)")]
    public decimal? ActualSettlementAmount { get; set; }

    [Display(Name = "Premature Penalty Deducted (₹)")]
    public decimal? ManualPenalty { get; set; }

    [Display(Name = "Tax / TDS Deducted (₹)")]
    public decimal? ManualTds { get; set; }

    [MaxLength(500)]
    [Display(Name = "Settlement Remarks / Reference #")]
    public string? Notes { get; set; }
}

public sealed class PayRDInstallmentViewModel
{
    [Required]
    public int InstallmentId { get; set; }

    [Display(Name = "Funding Account (Optional Override)")]
    public int? FundingCashAccountId { get; set; }

    [MaxLength(500)]
    [Display(Name = "Payment Notes")]
    public string? Notes { get; set; }
}

public sealed class CreateStockInvestmentViewModel
{
    [Required(ErrorMessage = "Stock name is required.")]
    [StringLength(100, MinimumLength = 1, ErrorMessage = "Stock name cannot exceed 100 characters.")]
    [Display(Name = "Stock Name / Symbol")]
    public string StockName { get; set; } = "";

    [MaxLength(50)]
    [Display(Name = "Stock Symbol (Optional)")]
    public string? Symbol { get; set; }

    [Required(ErrorMessage = "Quantity is required.")]
    [Range(1, 10000000, ErrorMessage = "Quantity must be a positive whole number.")]
    [Display(Name = "Quantity (Shares)")]
    public int Quantity { get; set; } = 1;

    [Required(ErrorMessage = "Purchase price per share is required.")]
    [Range(0.01, 999999999, ErrorMessage = "Purchase price per share must be greater than zero.")]
    [Display(Name = "Purchase Price Per Share (₹)")]
    public decimal BuyPrice { get; set; }

    [Required(ErrorMessage = "Purchase date is required.")]
    [DataType(DataType.Date)]
    [Display(Name = "Purchase Date")]
    public DateTime InvestmentDate { get; set; } = DateTime.Today;
    public DateTime PurchaseDate { get => InvestmentDate; set => InvestmentDate = value; }

    public decimal InvestmentAmount { get; set; }

    [Required(ErrorMessage = "Please select the funding bank or cash account.")]
    [Display(Name = "Fund From Account")]
    public int CashAccountId { get; set; }

    [MaxLength(100)]
    public string? ClientRequestId { get; set; }

    [MaxLength(1000)]
    [Display(Name = "Notes")]
    public string? Notes { get; set; }
}

public sealed class SellStockViewModel
{
    public int? StockInvestmentId { get; set; }
    public string? Symbol { get; set; }
    [Required(ErrorMessage = "Please select a stock holding.")]
    [Display(Name = "Stock Name / Symbol")]
    public string StockName { get; set; } = "";

    [Display(Name = "Available Quantity")]
    public int AvailableQuantity { get; set; }

    [Display(Name = "Average Purchase Price (₹)")]
    public decimal AveragePurchasePrice { get; set; }

    [Required(ErrorMessage = "Selling price per share is required.")]
    [Range(0.01, 999999999, ErrorMessage = "Selling price must be greater than zero.")]
    [Display(Name = "Selling Price Per Share (₹)")]
    public decimal SalePrice { get; set; }
    public decimal SellingPrice { get => SalePrice; set => SalePrice = value; }

    [Required(ErrorMessage = "Quantity to sell is required.")]
    [Range(1, 10000000, ErrorMessage = "Quantity to sell must be a positive whole number.")]
    [Display(Name = "Quantity to Sell")]
    public int QuantitySold { get; set; } = 1;
    public int QuantityToSell { get => QuantitySold; set => QuantitySold = value; }

    [Required(ErrorMessage = "Sale date is required.")]
    [DataType(DataType.Date)]
    [Display(Name = "Sale Date")]
    public DateTime SaleDate { get; set; } = DateTime.Today;

    [Required(ErrorMessage = "Please select the receiving bank or cash account.")]
    [Display(Name = "Receive Money Into Account")]
    public int CashAccountId { get; set; }

    [MaxLength(100)]
    public string? ClientRequestId { get; set; }

    [MaxLength(1000)]
    [Display(Name = "Notes")]
    public string? Notes { get; set; }
}

public sealed class UpdateStockValuationViewModel
{
    [Required]
    public int StockId { get; set; }
    public int StockInvestmentId { get => StockId; set => StockId = value; }

    [Required(ErrorMessage = "Estimated valuation amount is required.")]
    [Range(0, 999999999, ErrorMessage = "Valuation cannot be negative.")]
    [Display(Name = "Current Total Estimated Value (₹)")]
    public decimal EstimatedValue { get; set; }
    public decimal CurrentEstimatedValue { get => EstimatedValue; set => EstimatedValue = value; }
}

public sealed class StockPortfolioItemViewModel
{
    public int StockInvestmentId { get; set; }
    public string StockName { get; set; } = "";
    public string? Symbol { get; set; }
    public int RemainingQuantity { get; set; }
    public decimal AveragePurchasePrice { get; set; }
    public decimal TotalPurchased { get; set; }
    public decimal RemainingCostBasis { get; set; }
    public decimal? LatestEstimatedValue { get; set; }
    public decimal RealisedGainLoss { get; set; }
    public int PurchaseCount { get; set; }
    public int SaleCount { get; set; }
    public string HoldingsStatus { get; set; } = StockHoldingStatuses.Active; // "Active", "Partially Sold", "Fully Sold"

    public decimal? UnrealisedGainLoss => LatestEstimatedValue.HasValue ? (LatestEstimatedValue.Value - RemainingCostBasis) : null;
    public decimal? ReturnPercentage => LatestEstimatedValue.HasValue && RemainingCostBasis > 0
        ? Math.Round(((LatestEstimatedValue.Value - RemainingCostBasis) / RemainingCostBasis) * 100, 2)
        : null;

    public IReadOnlyList<StockPurchase> Purchases { get; set; } = [];
    public IReadOnlyList<StockSale> Sales { get; set; } = [];
}

public sealed class EditFixedDepositViewModel
{
    [Required]
    public int Id { get; set; }

    [Required(ErrorMessage = "Financial institution name is required.")]
    [MaxLength(150)]
    [Display(Name = "Bank / Institution")]
    public string InstitutionName { get; set; } = "";

    [Required(ErrorMessage = "FD display name is required.")]
    [MaxLength(150)]
    [Display(Name = "FD Name / Reference")]
    public string Name { get; set; } = "";

    [MaxLength(100)]
    [Display(Name = "Bank Reference #")]
    public string? BankReferenceNumber { get; set; }

    [Required(ErrorMessage = "Principal amount is required.")]
    [Range(0.01, 999999999, ErrorMessage = "Principal amount must be greater than ₹0.00.")]
    [Display(Name = "Principal Amount (₹)")]
    public decimal PrincipalAmount { get; set; }

    [Required(ErrorMessage = "Annual interest rate is required.")]
    [Range(0, 100, ErrorMessage = "Interest rate must be between 0% and 100%.")]
    [Display(Name = "Annual Interest Rate (%)")]
    public decimal AnnualInterestRate { get; set; }

    [Required(ErrorMessage = "Opening date is required.")]
    [DataType(DataType.Date)]
    [Display(Name = "Opening Date")]
    public DateTime OpeningDate { get; set; }

    [Required(ErrorMessage = "Maturity date is required.")]
    [DataType(DataType.Date)]
    [Display(Name = "Maturity Date")]
    public DateTime MaturityDate { get; set; }

    [Required(ErrorMessage = "Interest calculation method is required.")]
    [MaxLength(30)]
    [Display(Name = "Interest Calculation Method")]
    public string InterestCalculationMethod { get; set; } = "Compound";

    [MaxLength(50)]
    [Display(Name = "Compounding Frequency")]
    public string? CompoundingFrequency { get; set; } = "Quarterly";

    [Required(ErrorMessage = "Interest payout frequency is required.")]
    [MaxLength(50)]
    [Display(Name = "Interest Payout Frequency")]
    public string InterestPayoutFrequency { get; set; } = "At maturity";

    [Display(Name = "Premature Penalty Rate (% p.a.)")]
    public decimal? PrematurePenaltyRate { get; set; }

    [Display(Name = "Manual Expected Maturity (Optional Override)")]
    public decimal? ManualMaturityAmount { get; set; }

    [Required(ErrorMessage = "Please select the source cash account.")]
    [Display(Name = "Fund From Account")]
    public int CashAccountId { get; set; }

    [MaxLength(1000)]
    [Display(Name = "Notes")]
    public string? Notes { get; set; }
}

public sealed class EditRecurringDepositViewModel
{
    [Required]
    public int Id { get; set; }

    [Required(ErrorMessage = "Financial institution name is required.")]
    [MaxLength(150)]
    [Display(Name = "Bank / Institution")]
    public string InstitutionName { get; set; } = "";

    [Required(ErrorMessage = "RD name / reference is required.")]
    [MaxLength(150)]
    [Display(Name = "RD Name / Reference")]
    public string Name { get; set; } = "";

    [MaxLength(100)]
    [Display(Name = "Bank Reference #")]
    public string? BankReferenceNumber { get; set; }

    [Required(ErrorMessage = "Monthly installment amount is required.")]
    [Range(0.01, 999999999, ErrorMessage = "Installment amount must be greater than ₹0.00.")]
    [Display(Name = "Monthly Installment (₹)")]
    public decimal MonthlyInstallmentAmount { get; set; }

    [Required, Range(1, 31, ErrorMessage = "Monthly installment day must be between 1 and 31.")]
    [Display(Name = "Installment Day (1-31)")]
    public int InstallmentDay { get; set; } = 10;

    [Range(0, 100, ErrorMessage = "Interest rate must be between 0% and 100%.")]
    [Display(Name = "Interest Rate (% p.a.)")]
    public decimal? AnnualInterestRate { get; set; }

    [MaxLength(30)]
    [Display(Name = "Interest Calculation Method")]
    public string InterestCalculationMethod { get; set; } = "Compound";

    [MaxLength(50)]
    [Display(Name = "Compounding Frequency")]
    public string? CompoundingFrequency { get; set; } = "Quarterly";

    [MaxLength(50)]
    [Display(Name = "Interest Payout Convention")]
    public string InterestPayoutConvention { get; set; } = "At maturity";

    [Display(Name = "Premature Penalty Rate (% p.a.)")]
    public decimal? PrematurePenaltyRate { get; set; }

    [Required(ErrorMessage = "Please select the funding account.")]
    [Display(Name = "Fund From Account")]
    public int CashAccountId { get; set; }

    [MaxLength(1000)]
    [Display(Name = "Notes")]
    public string? Notes { get; set; }
}

public sealed class EditStockInvestmentViewModel
{
    [Required]
    public int Id { get; set; }

    [Required(ErrorMessage = "Stock name is required."), MaxLength(100)]
    [Display(Name = "Stock Name")]
    public string StockName { get; set; } = "";

    [MaxLength(50)]
    [Display(Name = "Stock Symbol (Optional)")]
    public string? Symbol { get; set; }

    [Range(0.0001, 999999999, ErrorMessage = "Quantity must be greater than zero.")]
    [Display(Name = "Quantity (Optional)")]
    public decimal? Quantity { get; set; }

    [Range(0.01, 999999999, ErrorMessage = "Price per share must be greater than ₹0.00.")]
    [Display(Name = "Purchase Price Per Share (₹)")]
    public decimal? BuyPrice { get; set; }

    [Required(ErrorMessage = "Investment amount is required.")]
    [Range(0.01, 999999999, ErrorMessage = "Investment amount must be greater than ₹0.00.")]
    [Display(Name = "Investment Amount (₹)")]
    public decimal InvestmentAmount { get; set; }

    [Required(ErrorMessage = "Investment date is required.")]
    [DataType(DataType.Date)]
    [Display(Name = "Investment Date")]
    public DateTime InvestmentDate { get; set; }

    [Range(0, 999999999, ErrorMessage = "Valuation cannot be negative.")]
    [Display(Name = "Current Estimated Valuation (₹)")]
    public decimal? CurrentEstimatedValue { get; set; }

    [Required(ErrorMessage = "Please select the source account.")]
    [Display(Name = "Fund From Account")]
    public int CashAccountId { get; set; }

    [MaxLength(1000)]
    [Display(Name = "Notes")]
    public string? Notes { get; set; }
}

// -------------------------------------------------------------
// Mutual Fund SIP ViewModels
// -------------------------------------------------------------

public sealed class CreateMutualFundSipViewModel
{
    [Required(ErrorMessage = "Mutual fund name is required.")]
    [MaxLength(150)]
    [Display(Name = "Mutual Fund Name")]
    public string FundName { get; set; } = "";

    [Required(ErrorMessage = "Scheme name is required.")]
    [MaxLength(200)]
    [Display(Name = "Scheme Name")]
    public string SchemeName { get; set; } = "";

    [MaxLength(50)]
    [Display(Name = "Scheme Type (Optional)")]
    public string? SchemeType { get; set; }

    [MaxLength(50)]
    [Display(Name = "Scheme Code (Optional)")]
    public string? SchemeCode { get; set; }

    [Required(ErrorMessage = "Monthly SIP amount is required.")]
    [Range(0.01, 999999999, ErrorMessage = "SIP amount must be greater than zero.")]
    [Display(Name = "Monthly SIP Amount (₹)")]
    public decimal MonthlyInstallmentAmount { get; set; }

    [Required(ErrorMessage = "SIP start date is required.")]
    [DataType(DataType.Date)]
    [Display(Name = "SIP Start Date")]
    public DateTime StartDate { get; set; } = DateTime.Today;

    [Required, Range(1, 31, ErrorMessage = "Monthly payment day must be between 1 and 31.")]
    [Display(Name = "Monthly Payment Day (1-31)")]
    public int PaymentDay { get; set; } = 10;

    [Required(ErrorMessage = "Funding bank/cash account is required.")]
    [Display(Name = "Funding Account")]
    public int CashAccountId { get; set; }

    [Required(ErrorMessage = "Applicable NAV is required.")]
    [Range(0.0001, 999999999, ErrorMessage = "Applicable NAV must be greater than zero.")]
    [Display(Name = "Initial Applicable NAV (₹)")]
    public decimal ApplicableNAV { get; set; } = 10.0000m;

    [DataType(DataType.Date)]
    [Display(Name = "NAV Date")]
    public DateTime NAVDate { get; set; } = DateTime.Today;

    public bool PayFirstInstallmentNow { get; set; } = false;

    /// <summary>
    /// For a backdated SIP (start date in the past): one entry per installment date that already fell
    /// before today, in schedule order. A row with a NAV is recorded as Paid; a row left blank stays Due.
    /// </summary>
    public List<PastSipInstallmentInput> PastInstallments { get; set; } = new();

    /// <summary>When true, recorded past installments debit the funding account (dated on each installment date).</summary>
    public bool DeductPastInstallments { get; set; } = true;

    [MaxLength(1000)]
    [Display(Name = "Notes")]
    public string? Notes { get; set; }
}

public sealed class PastSipInstallmentInput
{
    public DateTime ScheduledDate { get; set; }
    public decimal? ApplicableNAV { get; set; }
}

public sealed class PaySipInstallmentViewModel
{
    [Required]
    public int InstallmentId { get; set; }

    [Required(ErrorMessage = "Applicable NAV is required.")]
    [Range(0.0001, 999999999, ErrorMessage = "Applicable NAV must be greater than zero.")]
    [Display(Name = "Applicable NAV (₹)")]
    public decimal ApplicableNAV { get; set; }

    [Required(ErrorMessage = "NAV Date is required.")]
    [DataType(DataType.Date)]
    [Display(Name = "NAV Date")]
    public DateTime NAVDate { get; set; } = DateTime.Today;

    [Required(ErrorMessage = "Funding account is required.")]
    [Display(Name = "Payment Account")]
    public int CashAccountId { get; set; }

    [MaxLength(100)]
    public string? ClientRequestId { get; set; }

    [MaxLength(1000)]
    [Display(Name = "Notes")]
    public string? Notes { get; set; }
}

public sealed class ModifySipViewModel
{
    [Required]
    public int MutualFundSipId { get; set; }

    public string FundName { get; set; } = "";
    public string SchemeName { get; set; } = "";
    public decimal CurrentAmount { get; set; }

    [Required(ErrorMessage = "New monthly installment amount is required.")]
    [Range(0.01, 999999999, ErrorMessage = "New installment amount must be greater than zero.")]
    [Display(Name = "New Monthly Installment (₹)")]
    public decimal NewAmount { get; set; }

    [Required(ErrorMessage = "Effective from date is required.")]
    [DataType(DataType.Date)]
    [Display(Name = "Effective From Date")]
    public DateTime EffectiveDate { get; set; } = DateTime.Today;

    [Required(ErrorMessage = "Funding account is required.")]
    [Display(Name = "Funding Account")]
    public int CashAccountId { get; set; }

    [MaxLength(1000)]
    [Display(Name = "Reason / Notes")]
    public string? Notes { get; set; }
}

public sealed class RedeemSipViewModel
{
    [Required]
    public int MutualFundSipId { get; set; }

    public string FundName { get; set; } = "";
    public string SchemeName { get; set; } = "";
    public decimal AvailableUnits { get; set; }
    public decimal AverageCostPerUnit { get; set; }

    [Required(ErrorMessage = "Redemption type is required.")]
    public string RedemptionType { get; set; } = RedemptionTypes.Partial; // "Partial" or "Full"

    public string RedeemBy { get; set; } = "Units"; // "Units" or "Amount"

    [Range(0.0001, 999999999, ErrorMessage = "Units to redeem must be greater than zero.")]
    [Display(Name = "Units to Redeem")]
    public decimal? UnitsToRedeem { get; set; }

    [Range(0.01, 999999999, ErrorMessage = "Redemption gross amount must be greater than zero.")]
    [Display(Name = "Gross Amount to Redeem (₹)")]
    public decimal? GrossAmountToRedeem { get; set; }

    [Required(ErrorMessage = "Applicable redemption NAV is required.")]
    [Range(0.0001, 999999999, ErrorMessage = "Redemption NAV must be greater than zero.")]
    [Display(Name = "Redemption NAV (₹)")]
    public decimal RedemptionNAV { get; set; }

    [Required(ErrorMessage = "NAV Date is required.")]
    [DataType(DataType.Date)]
    [Display(Name = "NAV Date")]
    public DateTime NAVDate { get; set; } = DateTime.Today;

    [Required(ErrorMessage = "Receiving cash/bank account is required.")]
    [Display(Name = "Receive Money Into Account")]
    public int CashAccountId { get; set; }

    [MaxLength(100)]
    public string? ClientRequestId { get; set; }

    [MaxLength(1000)]
    [Display(Name = "Notes")]
    public string? Notes { get; set; }
}

public sealed class SipPortfolioItemViewModel
{
    public MutualFundSip Sip { get; set; } = null!;
    public decimal TotalUnits => Sip.TotalUnitsHeld;
    public decimal AverageCost => Sip.AverageCostPerUnit;
    public decimal RemainingCostBasis => Sip.RemainingCostBasis;
    public decimal LatestNAV => Sip.LatestNAV ?? 0m;
    public DateTime? LatestNAVDate => Sip.LatestNAVDate;
    public decimal CurrentValuation => TotalUnits * LatestNAV;
    public decimal UnrealisedGainLoss => CurrentValuation - RemainingCostBasis;
    public decimal UnrealisedReturnPct => RemainingCostBasis > 0 ? Math.Round(((CurrentValuation - RemainingCostBasis) / RemainingCostBasis) * 100, 2) : 0;
    public decimal RealisedGainLoss { get; set; }
    public int PaidInstallmentsCount { get; set; }
    public IReadOnlyList<SipInstallment> Installments { get; set; } = [];
    public IReadOnlyList<SipRedemption> Redemptions { get; set; } = [];
    public IReadOnlyList<SipModificationHistory> Modifications { get; set; } = [];
}

public sealed class InvestmentDashboardViewModel
{
    public bool IsAuthenticated { get; set; }
    public decimal TotalInvestedPrincipal { get; set; }
    public decimal CurrentEstimatedPortfolioValue { get; set; }
    public decimal? TotalGainLoss => CurrentEstimatedPortfolioValue - TotalInvestedPrincipal;
    public decimal TotalRealisedGainLoss { get; set; }
    public decimal MonthContributions { get; set; }

    // Allocations
    public decimal FDPrincipal { get; set; }
    public decimal RDPrincipal { get; set; }
    public decimal StocksPrincipal { get; set; }
    public decimal SipPrincipal { get; set; }
    public decimal SipValuation { get; set; }
    public decimal SipRealisedGainLoss { get; set; }

    public IReadOnlyList<FixedDeposit> FixedDeposits { get; set; } = [];
    public IReadOnlyList<RecurringDeposit> RecurringDeposits { get; set; } = [];
    public IReadOnlyList<StockPortfolioItemViewModel> Stocks { get; set; } = [];
    public IReadOnlyList<SipPortfolioItemViewModel> MutualFundSips { get; set; } = [];
    public IReadOnlyList<RDInstallment> UpcomingRDInstallments { get; set; } = [];
    public IReadOnlyList<SipInstallment> UpcomingSipInstallments { get; set; } = [];
    public IReadOnlyList<CashAccount> AvailableAccounts { get; set; } = [];
    public IReadOnlyList<CashAccount> Accounts => AvailableAccounts;

    // Modals / forms
    public CreateFixedDepositViewModel NewFD { get; set; } = new();
    public RedeemFixedDepositViewModel RedeemFD { get; set; } = new();
    public CreateRecurringDepositViewModel NewRD { get; set; } = new();
    public CloseRecurringDepositViewModel CloseRD { get; set; } = new();
    public CreateStockInvestmentViewModel NewStock { get; set; } = new();
    public SellStockViewModel NewSale { get; set; } = new();
    public CreateMutualFundSipViewModel NewSip { get; set; } = new();
    public PaySipInstallmentViewModel PaySip { get; set; } = new();
    public ModifySipViewModel ModifySip { get; set; } = new();
    public RedeemSipViewModel RedeemSip { get; set; } = new();
}
