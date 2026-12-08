using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SpendSmart.Models;

namespace SpendSmart.Data;

public static class DatabaseSeeder
{
    public static async Task SeedAsync(IServiceProvider services)
    {
        var db = services.GetRequiredService<SpendSmartDbContext>();
        await db.Database.EnsureCreatedAsync();
        if (db.Database.IsSqlServer())
        {
            await db.Database.ExecuteSqlRawAsync("""
            IF COL_LENGTH('Transactions', 'Remarks') IS NULL
                ALTER TABLE [Transactions] ADD [Remarks] nvarchar(1000) NOT NULL CONSTRAINT [DF_Transactions_Remarks] DEFAULT N'';
            IF COL_LENGTH('Users', 'Email') IS NULL
                ALTER TABLE [Users] ADD [Email] nvarchar(320) NULL;
            IF COL_LENGTH('Users', 'PasswordResetCodeHash') IS NULL
                ALTER TABLE [Users] ADD [PasswordResetCodeHash] nvarchar(200) NULL;
            IF COL_LENGTH('Users', 'PasswordResetCodeExpiresAt') IS NULL
                ALTER TABLE [Users] ADD [PasswordResetCodeExpiresAt] datetime2 NULL;
            IF COL_LENGTH('Users', 'PasswordResetVerifiedAt') IS NULL
                ALTER TABLE [Users] ADD [PasswordResetVerifiedAt] datetime2 NULL;
            IF COL_LENGTH('Users', 'CreatedAt') IS NULL
            BEGIN
                ALTER TABLE [Users] ADD [CreatedAt] datetime2 NOT NULL CONSTRAINT [DF_Users_CreatedAt] DEFAULT GETUTCDATE();
            END;
            IF COL_LENGTH('Users', 'IsSuspended') IS NULL
                ALTER TABLE [Users] ADD [IsSuspended] bit NOT NULL CONSTRAINT [DF_Users_IsSuspended] DEFAULT 0;
            IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_Users_Email_Unique' AND object_id = OBJECT_ID('Users'))
            BEGIN
                IF EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_Users_Email' AND object_id = OBJECT_ID('Users'))
                    DROP INDEX [IX_Users_Email] ON [Users];
                CREATE UNIQUE NONCLUSTERED INDEX [IX_Users_Email_Unique]
                    ON [Users] ([Email])
                    WHERE [Email] IS NOT NULL;
            END;
            IF OBJECT_ID('RecurringTransactions', 'U') IS NULL
            BEGIN
                CREATE TABLE [RecurringTransactions] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_RecurringTransactions] PRIMARY KEY,
                    [Name] nvarchar(200) NOT NULL,
                    [Amount] decimal(18,2) NOT NULL,
                    [Frequency] nvarchar(20) NOT NULL,
                    [NextDueDate] datetime2 NOT NULL,
                    [IsActive] bit NOT NULL CONSTRAINT [DF_RecurringTransactions_IsActive] DEFAULT 1,
                    [CategoryId] int NOT NULL,
                    [UserId] int NOT NULL,
                    CONSTRAINT [FK_RecurringTransactions_Categories_CategoryId] FOREIGN KEY ([CategoryId]) REFERENCES [Categories]([Id]),
                    CONSTRAINT [FK_RecurringTransactions_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users]([Id]) ON DELETE CASCADE
                );
                CREATE INDEX [IX_RecurringTransactions_UserId_IsActive_NextDueDate]
                    ON [RecurringTransactions] ([UserId], [IsActive], [NextDueDate]);
            END;
            IF COL_LENGTH('Transactions', 'RecurringTransactionId') IS NULL
            BEGIN
                ALTER TABLE [Transactions] ADD [RecurringTransactionId] int NULL;
                ALTER TABLE [Transactions] ADD CONSTRAINT [FK_Transactions_RecurringTransactions_RecurringTransactionId]
                    FOREIGN KEY ([RecurringTransactionId]) REFERENCES [RecurringTransactions]([Id]) ON DELETE NO ACTION;
            END;
            IF OBJECT_ID('Alerts', 'U') IS NULL
            BEGIN
                CREATE TABLE [Alerts] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_Alerts] PRIMARY KEY,
                    [UserId] int NOT NULL CONSTRAINT [FK_Alerts_Users_UserId] FOREIGN KEY REFERENCES [Users]([Id]) ON DELETE CASCADE,
                    [Type] nvarchar(50) NOT NULL,
                    [Title] nvarchar(200) NOT NULL,
                    [Message] nvarchar(500) NOT NULL,
                    [CreatedAt] datetime2 NOT NULL CONSTRAINT [DF_Alerts_CreatedAt] DEFAULT GETUTCDATE(),
                    [IsRead] bit NOT NULL CONSTRAINT [DF_Alerts_IsRead] DEFAULT 0,
                    [RelatedTransactionId] int NULL CONSTRAINT [FK_Alerts_Transactions_RelatedTransactionId] FOREIGN KEY REFERENCES [Transactions]([Id]) ON DELETE NO ACTION
                );
                CREATE INDEX [IX_Alerts_UserId_IsRead_CreatedAt]
                    ON [Alerts] ([UserId], [IsRead], [CreatedAt] DESC);
            END;
            IF OBJECT_ID('SupportTickets', 'U') IS NULL
            BEGIN
                CREATE TABLE [SupportTickets] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_SupportTickets] PRIMARY KEY,
                    [UserId] int NOT NULL CONSTRAINT [FK_SupportTickets_Users_UserId] FOREIGN KEY REFERENCES [Users]([Id]) ON DELETE CASCADE,
                    [Subject] nvarchar(200) NOT NULL,
                    [Category] nvarchar(50) NOT NULL,
                    [Priority] nvarchar(20) NOT NULL,
                    [Description] nvarchar(4000) NOT NULL,
                    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_SupportTickets_Status] DEFAULT N'Open',
                    [CreatedAt] datetime2 NOT NULL CONSTRAINT [DF_SupportTickets_CreatedAt] DEFAULT GETUTCDATE(),
                    [UpdatedAt] datetime2 NULL,
                    [AdminNotes] nvarchar(4000) NULL,
                    [ResolvedByAdminId] int NULL CONSTRAINT [FK_SupportTickets_Users_ResolvedByAdminId] FOREIGN KEY REFERENCES [Users]([Id]) ON DELETE NO ACTION,
                    [ResolvedAt] datetime2 NULL
                );
                CREATE INDEX [IX_SupportTickets_UserId_Status_CreatedAt]
                    ON [SupportTickets] ([UserId], [Status], [CreatedAt] DESC);
            END;
            IF OBJECT_ID('SupportTickets', 'U') IS NOT NULL
            BEGIN
                IF COL_LENGTH('SupportTickets', 'IsSeenByAdmin') IS NULL
                    ALTER TABLE [SupportTickets] ADD [IsSeenByAdmin] bit NOT NULL CONSTRAINT [DF_SupportTickets_IsSeenByAdmin] DEFAULT 0;
            END;
            IF OBJECT_ID('Budgets', 'U') IS NULL
            BEGIN
                CREATE TABLE [Budgets] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_Budgets] PRIMARY KEY,
                    [UserId] int NOT NULL CONSTRAINT [FK_Budgets_Users_UserId] FOREIGN KEY REFERENCES [Users]([Id]) ON DELETE CASCADE,
                    [CategoryId] int NOT NULL CONSTRAINT [FK_Budgets_Categories_CategoryId] FOREIGN KEY REFERENCES [Categories]([Id]),
                    [MonthlyLimit] decimal(18,2) NOT NULL,
                    [Month] int NOT NULL,
                    [Year] int NOT NULL,
                    [EmailAlertSent] bit NOT NULL CONSTRAINT [DF_Budgets_EmailAlertSent] DEFAULT 0,
                    [CreatedAt] datetime2 NOT NULL CONSTRAINT [DF_Budgets_CreatedAt] DEFAULT GETUTCDATE()
                );
                CREATE UNIQUE INDEX [IX_Budgets_UserId_CategoryId_Year_Month]
                    ON [Budgets] ([UserId], [CategoryId], [Year], [Month]);
            END;
            """);
        }

        if (!await db.Users.AnyAsync())
        {
            var hasher = new PasswordHasher<AppUser>();
            var admin = new AppUser { UserName = "boss", DisplayName = "Main Boss", Role = "Admin" };
            admin.PasswordHash = hasher.HashPassword(admin, "Boss@123");
            var user = new AppUser { UserName = "jaydeep", DisplayName = "Jaydeep Modi", Role = "User" };
            user.PasswordHash = hasher.HashPassword(user, "Jaydeep@123");
            db.Users.AddRange(admin, user);
        }

        var expenseCategories = new (string Name, string Color)[]
        {
            ("Home and living", "#0F766E"), ("Food and dining", "#F59E0B"), ("Gifts", "#EC4899"),
            ("Transportation", "#3B82F6"), ("Shopping", "#8255A8"), ("Health and wellness", "#14B8A6"),
            ("Education", "#2563EB"), ("Bills and subscriptions", "#64748B"), ("Entertainment", "#F97316"),
            ("Finance and debt", "#DC2626"), ("Miscellaneous", "#718283"), ("Others", "#94A3B8")
        };
        var incomeCategories = new (string Name, string Color)[]
        {
            ("Salary", "#16A34A"), ("Investments", "#0D9488"), ("Gift", "#EC4899"),
            ("Business", "#2563EB"), ("Other", "#718283")
        };

        var oldExpenseNames = new[] { "Food & Dining", "Transport", "Other" };
        var oldExpenseCategories = await db.Categories
            .Where(x => x.Type == "Expense" && oldExpenseNames.Contains(x.Name) && x.IsActive)
            .ToListAsync();
        foreach (var category in oldExpenseCategories)
            category.IsActive = false;

        foreach (var item in expenseCategories.Concat(incomeCategories))
        {
            var type = incomeCategories.Any(x => x.Name == item.Name) ? "Income" : "Expense";
            if (!await db.Categories.AnyAsync(x => x.Name == item.Name && x.Type == type))
                db.Categories.Add(new Category { Name = item.Name, Type = type, Color = item.Color });
        }

        await db.SaveChangesAsync();

        if (!await db.SupportTickets.AnyAsync())
        {
            var jaydeep = await db.Users.FirstOrDefaultAsync(x => x.UserName == "jaydeep");
            var adminUser = await db.Users.FirstOrDefaultAsync(x => x.Role == "Admin");
            if (jaydeep is not null)
            {
                db.SupportTickets.Add(new SupportTicket
                {
                    UserId = jaydeep.Id,
                    Subject = "Need help with budget tracking progress bar",
                    Category = "Budget Issue",
                    Priority = "Medium",
                    Description = "The progress bar on the budgets page wasn't reflecting my custom monthly limits properly.",
                    Status = "Resolved",
                    CreatedAt = DateTime.UtcNow.AddDays(-2),
                    UpdatedAt = DateTime.UtcNow.AddDays(-1),
                    AdminNotes = "The budget calculation logic has been verified and updated. All values now calculate correctly.",
                    ResolvedAt = DateTime.UtcNow.AddDays(-1),
                    ResolvedByAdminId = adminUser?.Id
                });
                await db.SaveChangesAsync();
            }
        }

        if (!await db.Budgets.AnyAsync())
        {
            var jaydeep = await db.Users.FirstOrDefaultAsync(x => x.UserName == "jaydeep");
            if (jaydeep is not null)
            {
                var foodCat = await db.Categories.FirstOrDefaultAsync(x => x.Name == "Food and dining" && x.Type == "Expense");
                var transCat = await db.Categories.FirstOrDefaultAsync(x => x.Name == "Transportation" && x.Type == "Expense");
                var now = DateTime.Today;

                if (foodCat is not null)
                {
                    db.Budgets.Add(new Budget
                    {
                        UserId = jaydeep.Id,
                        CategoryId = foodCat.Id,
                        MonthlyLimit = 5000,
                        Month = now.Month,
                        Year = now.Year,
                        CreatedAt = DateTime.UtcNow
                    });
                }

                if (transCat is not null)
                {
                    db.Budgets.Add(new Budget
                    {
                        UserId = jaydeep.Id,
                        CategoryId = transCat.Id,
                        MonthlyLimit = 3000,
                        Month = now.Month,
                        Year = now.Year,
                        CreatedAt = DateTime.UtcNow
                    });
                }

                await db.SaveChangesAsync();
            }
        }
    }
}
