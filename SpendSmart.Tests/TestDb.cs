using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using SpendSmart.Data;
using SpendSmart.Models;

namespace SpendSmart.Tests;

/// <summary>
/// A throwaway in-memory SQLite database with the app's schema. Never touches SQL Server.
/// The connection stays open for the lifetime of this object (closing it drops the database).
/// </summary>
public sealed class TestDb : IDisposable
{
    private readonly SqliteConnection _connection;

    public TestDb()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        // The model uses SQL Server's GETUTCDATE() for some column defaults.
        _connection.CreateFunction("GETUTCDATE", () => DateTime.UtcNow);
        using var db = CreateContext();
        db.Database.EnsureCreated();
    }

    /// <summary>A new context on the shared database (use one per "request").</summary>
    public SpendSmartDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<SpendSmartDbContext>()
            .UseSqlite(_connection)
            .ReplaceService<IModelCustomizer, SqliteDecimalModelCustomizer>()
            .Options);

    public void Dispose() => _connection.Dispose();

    // ---- seed helpers ----

    public AppUser AddUser(string userName = "tester")
    {
        using var db = CreateContext();
        var user = new AppUser { UserName = userName, DisplayName = userName, PasswordHash = "x", Role = UserRoles.User };
        db.Users.Add(user);
        db.SaveChanges();
        return user;
    }

    public Category AddCategory(string name = "Food", string type = TransactionTypes.Expense)
    {
        using var db = CreateContext();
        var category = new Category { Name = name, Type = type, Color = "#000000" };
        db.Categories.Add(category);
        db.SaveChanges();
        return category;
    }

    public CashAccount AddAccount(int userId, decimal openingBalance = 0m, string name = "Bank", bool isActive = true)
    {
        using var db = CreateContext();
        var account = new CashAccount
        {
            UserId = userId, Name = name, AccountType = "Bank Account", OpeningBalance = openingBalance,
            Currency = "INR", IsActive = isActive, CreatedAt = DateTime.UtcNow
        };
        db.CashAccounts.Add(account);
        db.SaveChanges();
        return account;
    }

    public Transaction AddTransaction(int userId, int categoryId, int? accountId, string type, decimal amount, DateTime? date = null)
    {
        using var db = CreateContext();
        var tx = new Transaction
        {
            UserId = userId, CategoryId = categoryId, CashAccountId = accountId, Type = type, Amount = amount,
            Description = type, TransactionDate = date ?? DateTime.Today
        };
        db.Transactions.Add(tx);
        db.SaveChanges();
        return tx;
    }
}

/// <summary>
/// EF Core's SQLite provider cannot SUM decimal columns (SQL Server can), so the test database
/// stores decimals as REAL. Values used in the tests are small enough to stay exact.
/// </summary>
internal sealed class SqliteDecimalModelCustomizer(ModelCustomizerDependencies dependencies)
    : RelationalModelCustomizer(dependencies)
{
    public override void Customize(ModelBuilder modelBuilder, DbContext context)
    {
        base.Customize(modelBuilder, context);
        foreach (var property in modelBuilder.Model.GetEntityTypes().SelectMany(e => e.GetProperties()))
        {
            if (property.ClrType == typeof(decimal))
                property.SetProviderClrType(typeof(double));
            else if (property.ClrType == typeof(decimal?))
                property.SetProviderClrType(typeof(double?));
        }
    }
}
