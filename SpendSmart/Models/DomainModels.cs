using System.ComponentModel.DataAnnotations;

namespace SpendSmart.Models;

public sealed class AppUser
{
    public int Id { get; set; }
    [MaxLength(100)] public string UserName { get; set; } = "";
    [MaxLength(200)] public string DisplayName { get; set; } = "";
    [MaxLength(20)] public string Role { get; set; } = "User";
    [MaxLength(500)] public string PasswordHash { get; set; } = "";
    [MaxLength(320)] public string? Email { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public bool IsSuspended { get; set; }
    [MaxLength(200)] public string? PasswordResetCodeHash { get; set; }
    public DateTime? PasswordResetCodeExpiresAt { get; set; }
    public DateTime? PasswordResetVerifiedAt { get; set; }
    public ICollection<Transaction> Transactions { get; set; } = [];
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
    [Required] public string UserName { get; set; } = "";
}

public sealed class VerifyOtpViewModel
{
    [Required] public string UserName { get; set; } = "";
    [Required, StringLength(6, MinimumLength = 6)] public string Code { get; set; } = "";
}

public sealed class ChangePasswordViewModel
{
    [Required] public string UserName { get; set; } = "";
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
    public int UserId { get; set; }
    public AppUser User { get; set; } = null!;
    public int? RecurringTransactionId { get; set; }
    public RecurringTransaction? RecurringTransaction { get; set; }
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
    [MaxLength(200)] public string Description { get; set; } = "";
    [MaxLength(1000)] public string Remarks { get; set; } = "";
    [DataType(DataType.Date)] public DateTime TransactionDate { get; set; } = DateTime.Today;
}

public sealed class DashboardViewModel
{
    public decimal Income { get; init; }
    public decimal Expense { get; init; }
    public decimal Balance => Income - Expense;
    public IReadOnlyList<Transaction> RecentTransactions { get; init; } = [];
    public IReadOnlyList<CategoryTotal> ExpenseByCategory { get; init; } = [];
    public IReadOnlyList<MonthlyTotal> MonthlyTotals { get; init; } = [];
    public IReadOnlyList<InsightTotal> IncomeInsights { get; init; } = [];
    public IReadOnlyList<InsightTotal> ExpenseInsights { get; init; } = [];
    public IReadOnlyList<Alert> Alerts { get; init; } = [];
    public IReadOnlyList<RecurringTransaction> UpcomingRecurring { get; init; } = [];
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
    [MaxLength(30)] public string Status { get; set; } = "Open"; // Open, In Progress, Resolved, Closed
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
    public string Status { get; set; } = "Resolved";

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
