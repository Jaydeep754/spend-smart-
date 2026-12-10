using Microsoft.EntityFrameworkCore;
using SpendSmart.Models;

namespace SpendSmart.Data;

public sealed class SpendSmartDbContext : DbContext
{
    public SpendSmartDbContext(DbContextOptions<SpendSmartDbContext> options) : base(options) { }

    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Transaction> Transactions => Set<Transaction>();
    public DbSet<RecurringTransaction> RecurringTransactions => Set<RecurringTransaction>();
    public DbSet<Alert> Alerts => Set<Alert>();
    public DbSet<SupportTicket> SupportTickets => Set<SupportTicket>();
    public DbSet<Budget> Budgets => Set<Budget>();
    public DbSet<CashAccount> CashAccounts => Set<CashAccount>();
    public DbSet<FixedDeposit> FixedDeposits => Set<FixedDeposit>();
    public DbSet<RecurringDeposit> RecurringDeposits => Set<RecurringDeposit>();
    public DbSet<RDInstallment> RDInstallments => Set<RDInstallment>();
    public DbSet<StockInvestment> StockInvestments => Set<StockInvestment>();
    public DbSet<StockPurchase> StockPurchases => Set<StockPurchase>();
    public DbSet<StockSale> StockSales => Set<StockSale>();
    public DbSet<AdminAuditLog> AdminAuditLogs => Set<AdminAuditLog>();
    public DbSet<MutualFundSip> MutualFundSips => Set<MutualFundSip>();
    public DbSet<SipInstallment> SipInstallments => Set<SipInstallment>();
    public DbSet<SipRedemption> SipRedemptions => Set<SipRedemption>();
    public DbSet<SipModificationHistory> SipModificationHistories => Set<SipModificationHistory>();
    public DbSet<SavingsGoal> SavingsGoals => Set<SavingsGoal>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // SQLite has no native decimal type and cannot SUM/AVG/MIN/MAX decimal columns
        // (EF stores them as TEXT). Store money as REAL on SQLite so totals work.
        // SQL Server keeps real decimal(18,2) columns.
        if (Database.IsSqlite())
        {
            configurationBuilder.Properties<decimal>().HaveConversion<double>();
            configurationBuilder.Properties<decimal?>().HaveConversion<double?>();
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var utcNowDefault = Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite"
            ? "CURRENT_TIMESTAMP"
            : "GETUTCDATE()";

        modelBuilder.Entity<AppUser>().HasIndex(x => x.UserName).IsUnique();
        modelBuilder.Entity<AppUser>().HasIndex(x => x.Email).IsUnique().HasFilter("[Email] IS NOT NULL")
            .HasDatabaseName("IX_Users_Email_Unique");
        modelBuilder.Entity<AppUser>().Property(x => x.CreatedAt).HasDefaultValueSql(utcNowDefault);
        modelBuilder.Entity<AppUser>().Property(x => x.IsSuspended).HasDefaultValue(false);

        modelBuilder.Entity<Transaction>().Property(x => x.Amount).HasPrecision(18, 2);

        modelBuilder.Entity<SavingsGoal>().Property(x => x.Target).HasPrecision(18, 2);
        modelBuilder.Entity<SavingsGoal>().Property(x => x.Saved).HasPrecision(18, 2);
        modelBuilder.Entity<SavingsGoal>().Property(x => x.CreatedAt).HasDefaultValueSql(utcNowDefault);
        modelBuilder.Entity<SavingsGoal>()
            .HasOne(x => x.User).WithMany()
            .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<SavingsGoal>().HasIndex(x => x.UserId);
        modelBuilder.Entity<Transaction>()
            .HasOne(x => x.Category).WithMany(x => x.Transactions)
            .HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Transaction>()
            .HasOne(x => x.User).WithMany(x => x.Transactions)
            .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<Transaction>()
            .HasOne(x => x.RecurringTransaction).WithMany()
            .HasForeignKey(x => x.RecurringTransactionId).OnDelete(DeleteBehavior.NoAction);

        modelBuilder.Entity<RecurringTransaction>().Property(x => x.Amount).HasPrecision(18, 2);
        modelBuilder.Entity<RecurringTransaction>()
            .HasOne(x => x.Category).WithMany()
            .HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<RecurringTransaction>()
            .HasOne(x => x.User).WithMany()
            .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<RecurringTransaction>()
            .HasOne(x => x.CashAccount).WithMany()
            .HasForeignKey(x => x.CashAccountId).OnDelete(DeleteBehavior.NoAction);
        modelBuilder.Entity<RecurringTransaction>()
            .HasIndex(x => new { x.UserId, x.IsActive, x.NextDueDate });

        modelBuilder.Entity<Alert>().Property(x => x.CreatedAt).HasDefaultValueSql(utcNowDefault);
        modelBuilder.Entity<Alert>().Property(x => x.IsRead).HasDefaultValue(false);
        modelBuilder.Entity<Alert>()
            .HasOne(x => x.User).WithMany()
            .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<Alert>()
            .HasOne(x => x.RelatedTransaction).WithMany()
            .HasForeignKey(x => x.RelatedTransactionId).OnDelete(DeleteBehavior.NoAction);
        modelBuilder.Entity<Alert>()
            .HasIndex(x => new { x.UserId, x.IsRead, x.CreatedAt }).IsDescending(false, false, true);

        modelBuilder.Entity<SupportTicket>().Property(x => x.CreatedAt).HasDefaultValueSql(utcNowDefault);
        modelBuilder.Entity<SupportTicket>().Property(x => x.Status).HasDefaultValue(TicketStatuses.Open);
        modelBuilder.Entity<SupportTicket>()
            .HasOne(x => x.User).WithMany()
            .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<SupportTicket>()
            .HasOne(x => x.ResolvedByAdmin).WithMany()
            .HasForeignKey(x => x.ResolvedByAdminId).OnDelete(DeleteBehavior.NoAction);
        modelBuilder.Entity<SupportTicket>()
            .HasIndex(x => new { x.UserId, x.Status, x.CreatedAt }).IsDescending(false, false, true);

        modelBuilder.Entity<Budget>().Property(x => x.MonthlyLimit).HasPrecision(18, 2);
        modelBuilder.Entity<Budget>().Property(x => x.CreatedAt).HasDefaultValueSql(utcNowDefault);
        modelBuilder.Entity<Budget>().Property(x => x.EmailAlertSent).HasDefaultValue(false);
        modelBuilder.Entity<Budget>()
            .HasOne(x => x.User).WithMany()
            .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<Budget>()
            .HasOne(x => x.Category).WithMany()
            .HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Budget>()
            .HasIndex(x => new { x.UserId, x.CategoryId, x.Year, x.Month }).IsUnique();

        // CashAccount configuration
        modelBuilder.Entity<CashAccount>().Property(x => x.OpeningBalance).HasPrecision(18, 2);
        modelBuilder.Entity<CashAccount>().Property(x => x.CreatedAt).HasDefaultValueSql(utcNowDefault);
        modelBuilder.Entity<CashAccount>().Property(x => x.IsActive).HasDefaultValue(true);
        modelBuilder.Entity<CashAccount>()
            .HasOne(x => x.User).WithMany(x => x.CashAccounts)
            .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<CashAccount>()
            .HasIndex(x => new { x.UserId, x.IsActive });

        // Link Transaction to CashAccount
        modelBuilder.Entity<Transaction>()
            .HasOne(x => x.CashAccount).WithMany(x => x.Transactions)
            .HasForeignKey(x => x.CashAccountId).OnDelete(DeleteBehavior.NoAction);

        // FixedDeposit configuration
        modelBuilder.Entity<FixedDeposit>().Property(x => x.PrincipalAmount).HasPrecision(18, 2);
        modelBuilder.Entity<FixedDeposit>().Property(x => x.AnnualInterestRate).HasPrecision(5, 2);
        modelBuilder.Entity<FixedDeposit>().Property(x => x.ExpectedMaturityAmount).HasPrecision(18, 2);
        modelBuilder.Entity<FixedDeposit>().Property(x => x.ActualMaturityReceived).HasPrecision(18, 2);
        modelBuilder.Entity<FixedDeposit>().Property(x => x.PrematurePenaltyRate).HasPrecision(5, 2);
        modelBuilder.Entity<FixedDeposit>().Property(x => x.PenaltyAmount).HasPrecision(18, 2);
        modelBuilder.Entity<FixedDeposit>().Property(x => x.TaxDeducted).HasPrecision(18, 2);
        modelBuilder.Entity<FixedDeposit>().Property(x => x.InterestPaidPreviously).HasPrecision(18, 2);
        modelBuilder.Entity<FixedDeposit>().Property(x => x.ActualSettlementAmount).HasPrecision(18, 2);
        modelBuilder.Entity<FixedDeposit>().Property(x => x.ConfirmedInterestReceived).HasPrecision(18, 2);
        modelBuilder.Entity<FixedDeposit>().Property(x => x.CreatedAt).HasDefaultValueSql(utcNowDefault);
        modelBuilder.Entity<FixedDeposit>()
            .HasOne(x => x.User).WithMany(x => x.FixedDeposits)
            .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<FixedDeposit>()
            .HasOne(x => x.CashAccount).WithMany(x => x.FixedDeposits)
            .HasForeignKey(x => x.CashAccountId).OnDelete(DeleteBehavior.NoAction);
        modelBuilder.Entity<FixedDeposit>()
            .HasOne(x => x.ReceivingCashAccount).WithMany()
            .HasForeignKey(x => x.ReceivingCashAccountId).OnDelete(DeleteBehavior.NoAction);

        modelBuilder.Entity<FixedDeposit>().HasIndex(x => new { x.UserId, x.Status });

        // RecurringDeposit configuration
        modelBuilder.Entity<RecurringDeposit>().Property(x => x.MonthlyInstallmentAmount).HasPrecision(18, 2);
        modelBuilder.Entity<RecurringDeposit>().Property(x => x.TotalPrincipalPaid).HasPrecision(18, 2);
        modelBuilder.Entity<RecurringDeposit>().Property(x => x.AnnualInterestRate).HasPrecision(5, 2);
        modelBuilder.Entity<RecurringDeposit>().Property(x => x.ExpectedMaturityAmount).HasPrecision(18, 2);
        modelBuilder.Entity<RecurringDeposit>().Property(x => x.PrematurePenaltyRate).HasPrecision(5, 2);
        modelBuilder.Entity<RecurringDeposit>().Property(x => x.PenaltyAmount).HasPrecision(18, 2);
        modelBuilder.Entity<RecurringDeposit>().Property(x => x.TaxDeducted).HasPrecision(18, 2);
        modelBuilder.Entity<RecurringDeposit>().Property(x => x.InterestPaidPreviously).HasPrecision(18, 2);
        modelBuilder.Entity<RecurringDeposit>().Property(x => x.ActualSettlementAmount).HasPrecision(18, 2);
        modelBuilder.Entity<RecurringDeposit>().Property(x => x.ConfirmedInterestReceived).HasPrecision(18, 2);
        modelBuilder.Entity<RecurringDeposit>().Property(x => x.CreatedAt).HasDefaultValueSql(utcNowDefault);
        modelBuilder.Entity<RecurringDeposit>()
            .HasOne(x => x.User).WithMany(x => x.RecurringDeposits)
            .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<RecurringDeposit>()
            .HasOne(x => x.CashAccount).WithMany(x => x.RecurringDeposits)
            .HasForeignKey(x => x.CashAccountId).OnDelete(DeleteBehavior.NoAction);
        modelBuilder.Entity<RecurringDeposit>()
            .HasOne(x => x.ReceivingCashAccount).WithMany()
            .HasForeignKey(x => x.ReceivingCashAccountId).OnDelete(DeleteBehavior.NoAction);
        modelBuilder.Entity<RecurringDeposit>()
            .HasOne(x => x.RecurringTransaction).WithMany()
            .HasForeignKey(x => x.RecurringTransactionId).OnDelete(DeleteBehavior.NoAction);
        modelBuilder.Entity<RecurringDeposit>()
            .HasOne(x => x.SettlementTransaction).WithMany()
            .HasForeignKey(x => x.SettlementTransactionId).OnDelete(DeleteBehavior.NoAction);

        modelBuilder.Entity<RecurringDeposit>().HasIndex(x => new { x.UserId, x.Status });

        // RDInstallment configuration
        modelBuilder.Entity<RDInstallment>().Property(x => x.Amount).HasPrecision(18, 2);
        modelBuilder.Entity<RDInstallment>().Property(x => x.AmountPaid).HasPrecision(18, 2);
        modelBuilder.Entity<RDInstallment>()
            .HasOne(x => x.RecurringDeposit).WithMany(x => x.Installments)
            .HasForeignKey(x => x.RecurringDepositId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<RDInstallment>()
            .HasOne(x => x.FundingCashAccount).WithMany()
            .HasForeignKey(x => x.FundingCashAccountId).OnDelete(DeleteBehavior.NoAction);
        modelBuilder.Entity<RDInstallment>()
            .HasOne(x => x.PaymentTransaction).WithMany()
            .HasForeignKey(x => x.PaymentTransactionId).OnDelete(DeleteBehavior.NoAction);
        modelBuilder.Entity<RDInstallment>()
            .HasIndex(x => new { x.RecurringDepositId, x.InstallmentNumber }).IsUnique()
            .HasDatabaseName("IX_RDInstallments_RDId_Number");

        // StockInvestment configuration
        modelBuilder.Entity<StockInvestment>().Property(x => x.InvestmentAmount).HasPrecision(18, 2);
        modelBuilder.Entity<StockInvestment>().Property(x => x.Quantity).HasPrecision(18, 4);
        modelBuilder.Entity<StockInvestment>().Property(x => x.BuyPrice).HasPrecision(18, 2);
        modelBuilder.Entity<StockInvestment>().Property(x => x.RemainingAmount).HasPrecision(18, 2);
        modelBuilder.Entity<StockInvestment>().Property(x => x.CurrentEstimatedValue).HasPrecision(18, 2);
        modelBuilder.Entity<StockInvestment>().Property(x => x.CreatedAt).HasDefaultValueSql(utcNowDefault);
        modelBuilder.Entity<StockInvestment>()
            .HasOne(x => x.User).WithMany(x => x.StockInvestments)
            .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<StockInvestment>()
            .HasOne(x => x.CashAccount).WithMany(x => x.StockInvestments)
            .HasForeignKey(x => x.CashAccountId).OnDelete(DeleteBehavior.NoAction);
        modelBuilder.Entity<StockInvestment>()
            .HasIndex(x => new { x.UserId, x.StockName });

        // StockPurchase configuration
        modelBuilder.Entity<StockPurchase>().Property(x => x.PurchasePrice).HasPrecision(18, 4);
        modelBuilder.Entity<StockPurchase>().Property(x => x.TotalAmount).HasPrecision(18, 2);
        modelBuilder.Entity<StockPurchase>().Property(x => x.CreatedAt).HasDefaultValueSql(utcNowDefault);
        modelBuilder.Entity<StockPurchase>()
            .HasOne(x => x.User).WithMany()
            .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<StockPurchase>()
            .HasOne(x => x.StockInvestment).WithMany(x => x.Purchases)
            .HasForeignKey(x => x.StockInvestmentId).OnDelete(DeleteBehavior.NoAction);
        modelBuilder.Entity<StockPurchase>()
            .HasOne(x => x.CashAccount).WithMany()
            .HasForeignKey(x => x.CashAccountId).OnDelete(DeleteBehavior.NoAction);
        modelBuilder.Entity<StockPurchase>()
            .HasOne(x => x.Transaction).WithMany()
            .HasForeignKey(x => x.TransactionId).OnDelete(DeleteBehavior.NoAction);
        modelBuilder.Entity<StockPurchase>()
            .HasIndex(x => new { x.UserId, x.StockName });
        modelBuilder.Entity<StockPurchase>().HasIndex(x => x.ClientRequestId);

        // StockSale configuration
        modelBuilder.Entity<StockSale>().Property(x => x.SaleProceeds).HasPrecision(18, 2);
        modelBuilder.Entity<StockSale>().Property(x => x.CostBasis).HasPrecision(18, 2);
        modelBuilder.Entity<StockSale>().Property(x => x.RealisedGainLoss).HasPrecision(18, 2);
        modelBuilder.Entity<StockSale>().Property(x => x.QuantitySold).HasPrecision(18, 4);
        modelBuilder.Entity<StockSale>().Property(x => x.SalePrice).HasPrecision(18, 2);
        modelBuilder.Entity<StockSale>().Property(x => x.CreatedAt).HasDefaultValueSql(utcNowDefault);
        modelBuilder.Entity<StockSale>()
            .HasOne(x => x.User).WithMany()
            .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<StockSale>()
            .HasOne(x => x.StockInvestment).WithMany(x => x.Sales)
            .HasForeignKey(x => x.StockInvestmentId).OnDelete(DeleteBehavior.NoAction);
        modelBuilder.Entity<StockSale>()
            .HasOne(x => x.CashAccount).WithMany()
            .HasForeignKey(x => x.CashAccountId).OnDelete(DeleteBehavior.NoAction);
        modelBuilder.Entity<StockSale>()
            .HasOne(x => x.Transaction).WithMany()
            .HasForeignKey(x => x.TransactionId).OnDelete(DeleteBehavior.NoAction);
        modelBuilder.Entity<StockSale>()
            .HasIndex(x => new { x.UserId, x.StockName });
        modelBuilder.Entity<StockSale>().HasIndex(x => x.ClientRequestId);

        modelBuilder.Entity<AdminAuditLog>().Property(x => x.Timestamp).HasDefaultValueSql(utcNowDefault);
        modelBuilder.Entity<AdminAuditLog>()
            .HasOne(x => x.AdminUser).WithMany()
            .HasForeignKey(x => x.AdminUserId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<AdminAuditLog>().HasIndex(x => x.Timestamp).IsDescending();

        // MutualFundSip configuration
        modelBuilder.Entity<MutualFundSip>().Property(x => x.MonthlyInstallmentAmount).HasPrecision(18, 2);
        modelBuilder.Entity<MutualFundSip>().Property(x => x.LatestNAV).HasPrecision(18, 4);
        modelBuilder.Entity<MutualFundSip>().Property(x => x.TotalInvestedAmount).HasPrecision(18, 2);
        modelBuilder.Entity<MutualFundSip>().Property(x => x.RemainingCostBasis).HasPrecision(18, 2);
        modelBuilder.Entity<MutualFundSip>().Property(x => x.TotalUnitsHeld).HasPrecision(18, 4);
        modelBuilder.Entity<MutualFundSip>().Property(x => x.AverageCostPerUnit).HasPrecision(18, 4);
        modelBuilder.Entity<MutualFundSip>().Property(x => x.CreatedAt).HasDefaultValueSql(utcNowDefault);
        modelBuilder.Entity<MutualFundSip>()
            .HasOne(x => x.User).WithMany(x => x.MutualFundSips)
            .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<MutualFundSip>()
            .HasOne(x => x.CashAccount).WithMany(x => x.MutualFundSips)
            .HasForeignKey(x => x.CashAccountId).OnDelete(DeleteBehavior.NoAction);
        modelBuilder.Entity<MutualFundSip>()
            .HasOne(x => x.RecurringTransaction).WithMany()
            .HasForeignKey(x => x.RecurringTransactionId).OnDelete(DeleteBehavior.NoAction);

        modelBuilder.Entity<MutualFundSip>().HasIndex(x => new { x.UserId, x.Status });

        // SipInstallment configuration
        modelBuilder.Entity<SipInstallment>().Property(x => x.InvestmentAmount).HasPrecision(18, 2);
        modelBuilder.Entity<SipInstallment>().Property(x => x.ApplicableNAV).HasPrecision(18, 4);
        modelBuilder.Entity<SipInstallment>().Property(x => x.UnitsPurchased).HasPrecision(18, 4);
        modelBuilder.Entity<SipInstallment>().Property(x => x.CreatedAt).HasDefaultValueSql(utcNowDefault);
        modelBuilder.Entity<SipInstallment>()
            .HasOne(x => x.MutualFundSip).WithMany(x => x.Installments)
            .HasForeignKey(x => x.MutualFundSipId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<SipInstallment>()
            .HasOne(x => x.CashAccount).WithMany()
            .HasForeignKey(x => x.CashAccountId).OnDelete(DeleteBehavior.NoAction);
        modelBuilder.Entity<SipInstallment>()
            .HasOne(x => x.PaymentTransaction).WithMany()
            .HasForeignKey(x => x.PaymentTransactionId).OnDelete(DeleteBehavior.NoAction);

        modelBuilder.Entity<SipInstallment>().HasIndex(x => new { x.MutualFundSipId, x.ScheduledDate });

        // SipRedemption configuration
        modelBuilder.Entity<SipRedemption>().Property(x => x.UnitsRedeemed).HasPrecision(18, 4);
        modelBuilder.Entity<SipRedemption>().Property(x => x.RedemptionNAV).HasPrecision(18, 4);
        modelBuilder.Entity<SipRedemption>().Property(x => x.GrossProceeds).HasPrecision(18, 2);
        modelBuilder.Entity<SipRedemption>().Property(x => x.CostBasis).HasPrecision(18, 2);
        modelBuilder.Entity<SipRedemption>().Property(x => x.RealisedProfitLoss).HasPrecision(18, 2);
        modelBuilder.Entity<SipRedemption>().Property(x => x.CreatedAt).HasDefaultValueSql(utcNowDefault);
        modelBuilder.Entity<SipRedemption>()
            .HasOne(x => x.User).WithMany()
            .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<SipRedemption>()
            .HasOne(x => x.MutualFundSip).WithMany(x => x.Redemptions)
            .HasForeignKey(x => x.MutualFundSipId).OnDelete(DeleteBehavior.NoAction);
        modelBuilder.Entity<SipRedemption>()
            .HasOne(x => x.CashAccount).WithMany()
            .HasForeignKey(x => x.CashAccountId).OnDelete(DeleteBehavior.NoAction);
        modelBuilder.Entity<SipRedemption>()
            .HasOne(x => x.Transaction).WithMany()
            .HasForeignKey(x => x.TransactionId).OnDelete(DeleteBehavior.NoAction);

        modelBuilder.Entity<SipRedemption>().HasIndex(x => new { x.UserId, x.MutualFundSipId });

        // SipModificationHistory configuration
        modelBuilder.Entity<SipModificationHistory>().Property(x => x.PreviousAmount).HasPrecision(18, 2);
        modelBuilder.Entity<SipModificationHistory>().Property(x => x.NewAmount).HasPrecision(18, 2);
        modelBuilder.Entity<SipModificationHistory>().Property(x => x.CreatedAt).HasDefaultValueSql(utcNowDefault);
        modelBuilder.Entity<SipModificationHistory>()
            .HasOne(x => x.MutualFundSip).WithMany(x => x.Modifications)
            .HasForeignKey(x => x.MutualFundSipId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<SipModificationHistory>()
            .HasOne(x => x.PreviousCashAccount).WithMany()
            .HasForeignKey(x => x.PreviousCashAccountId).OnDelete(DeleteBehavior.NoAction);
        modelBuilder.Entity<SipModificationHistory>()
            .HasOne(x => x.NewCashAccount).WithMany()
            .HasForeignKey(x => x.NewCashAccountId).OnDelete(DeleteBehavior.NoAction);
        modelBuilder.Entity<SipModificationHistory>()
            .HasIndex(x => new { x.MutualFundSipId, x.ModificationDate }).IsDescending(false, true)
            .HasDatabaseName("IX_SipModificationHistories_MutualFundSipId");

        // EF Core's SQLite provider cannot SUM, AVG, MIN or MAX decimal columns (SQL Server can), so on SQLite
        // money is stored as REAL. Amounts have two decimal places and stay well inside double's exact range.
        if (Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite")
        {
            foreach (var property in modelBuilder.Model.GetEntityTypes().SelectMany(e => e.GetProperties()))
            {
                if (property.ClrType == typeof(decimal))
                    property.SetProviderClrType(typeof(double));
                else if (property.ClrType == typeof(decimal?))
                    property.SetProviderClrType(typeof(double?));
            }
        }
    }
}
