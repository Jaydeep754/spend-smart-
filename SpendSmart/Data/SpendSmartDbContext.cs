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

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var utcNowDefault = Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite"
            ? "CURRENT_TIMESTAMP"
            : "GETUTCDATE()";

        modelBuilder.Entity<AppUser>().HasIndex(x => x.UserName).IsUnique();
        modelBuilder.Entity<AppUser>().HasIndex(x => x.Email).IsUnique().HasFilter("[Email] IS NOT NULL");
        modelBuilder.Entity<AppUser>().Property(x => x.CreatedAt).HasDefaultValueSql(utcNowDefault);
        modelBuilder.Entity<AppUser>().Property(x => x.IsSuspended).HasDefaultValue(false);

        modelBuilder.Entity<Transaction>().Property(x => x.Amount).HasPrecision(18, 2);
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
            .HasIndex(x => new { x.UserId, x.IsRead, x.CreatedAt });

        modelBuilder.Entity<SupportTicket>().Property(x => x.CreatedAt).HasDefaultValueSql(utcNowDefault);
        modelBuilder.Entity<SupportTicket>().Property(x => x.Status).HasDefaultValue("Open");
        modelBuilder.Entity<SupportTicket>()
            .HasOne(x => x.User).WithMany()
            .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<SupportTicket>()
            .HasOne(x => x.ResolvedByAdmin).WithMany()
            .HasForeignKey(x => x.ResolvedByAdminId).OnDelete(DeleteBehavior.NoAction);
        modelBuilder.Entity<SupportTicket>()
            .HasIndex(x => new { x.UserId, x.Status, x.CreatedAt });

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
    }
}
