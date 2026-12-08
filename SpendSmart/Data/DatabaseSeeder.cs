using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SpendSmart.Models;

namespace SpendSmart.Data;

public static class DatabaseSeeder
{
    public static async Task SeedAsync(IServiceProvider services)
    {
        var db = services.GetRequiredService<SpendSmartDbContext>();
        if (db.Database.IsSqlite())
        {
            await db.Database.EnsureCreatedAsync();
        }
        else
        {
            await LegacyDatabaseBaseline.EnsureBaselinedAsync(db);
            await db.Database.MigrateAsync();
        }

        if (!await db.Users.AnyAsync())
        {
            var hasher = new PasswordHasher<AppUser>();
            var admin = new AppUser { UserName = "boss", DisplayName = "Main Boss", Role = UserRoles.Admin };
            admin.PasswordHash = hasher.HashPassword(admin, "Boss@123");
            var user = new AppUser { UserName = "jaydeep", DisplayName = "Jaydeep Modi", Role = UserRoles.User };
            user.PasswordHash = hasher.HashPassword(user, "Jaydeep@123");
            db.Users.AddRange(admin, user);
        }
        // Demo passwords are only set when the accounts are first created. (This used to re-hash
        // jaydeep's password on every startup, silently undoing any password change.)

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
            var adminUser = await db.Users.FirstOrDefaultAsync(x => x.Role == UserRoles.Admin);
            if (jaydeep is not null)
            {
                db.SupportTickets.Add(new SupportTicket
                {
                    UserId = jaydeep.Id,
                    Subject = "Need help with budget tracking progress bar",
                    Category = "Budget Issue",
                    Priority = "Medium",
                    Description = "The progress bar on the budgets page wasn't reflecting my custom monthly limits properly.",
                    Status = TicketStatuses.Resolved,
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

        // Seed default CashAccounts for users who don't have one
        var usersWithoutAccounts = await db.Users
            .Where(u => !db.CashAccounts.Any(a => a.UserId == u.Id))
            .ToListAsync();

        foreach (var u in usersWithoutAccounts)
        {
            var defaultWallet = new CashAccount
            {
                UserId = u.Id,
                Name = "Cash Wallet",
                AccountType = "Cash Wallet",
                OpeningBalance = 0m,
                Currency = "INR",
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };
            db.CashAccounts.Add(defaultWallet);
        }
        await db.SaveChangesAsync();

        // Assign unassigned transactions to user's first cash account
        var unassignedTransactions = await db.Transactions
            .Where(t => t.CashAccountId == null)
            .ToListAsync();
        if (unassignedTransactions.Count > 0)
        {
            var userFirstAccounts = await db.CashAccounts
                .GroupBy(a => a.UserId)
                .Select(g => new { UserId = g.Key, FirstAccountId = g.OrderBy(a => a.Id).Select(a => a.Id).First() })
                .ToDictionaryAsync(x => x.UserId, x => x.FirstAccountId);

            foreach (var tx in unassignedTransactions)
            {
                if (userFirstAccounts.TryGetValue(tx.UserId, out var accountId))
                {
                    tx.CashAccountId = accountId;
                }
            }
            await db.SaveChangesAsync();
        }
    }
}
