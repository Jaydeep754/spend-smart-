using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

namespace SpendSmart.Data;

/// <summary>
/// One-time bridge for databases created before EF Core migrations were introduced
/// (they were built with EnsureCreated() plus hand-written ALTER TABLE scripts).
/// If the database already has app tables but no __EFMigrationsHistory row, this
/// brings it up to the InitialBaseline schema without touching data and then records
/// InitialBaseline as applied, so MigrateAsync() only runs the later migrations.
/// Fresh databases and databases that are already baselined are left alone.
/// </summary>
public static class LegacyDatabaseBaseline
{
    public static async Task EnsureBaselinedAsync(SpendSmartDbContext db)
    {
        // No database yet: MigrateAsync() will create it.
        if (!await db.GetService<Microsoft.EntityFrameworkCore.Storage.IRelationalDatabaseCreator>().ExistsAsync())
            return;

        var baselineId = db.Database.GetMigrations().First();
        var applied = await db.Database.GetAppliedMigrationsAsync();
        if (applied.Contains(baselineId))
            return;

        // A brand-new database: let MigrateAsync() create everything.
        var hasLegacyTables = await db.Database
            .SqlQueryRaw<int>("SELECT CASE WHEN OBJECT_ID(N'[Users]', N'U') IS NULL THEN 0 ELSE 1 END AS [Value]")
            .SingleAsync() == 1;
        if (!hasLegacyTables)
            return;

        await using var tx = await db.Database.BeginTransactionAsync();

        // 1. Add any columns/tables an older pre-migrations database may still be missing.
        await db.Database.ExecuteSqlRawAsync(LegacyUpgradeSql);

        // 2. Create indexes the model expects but EnsureCreated-era scripts never added (no data change).
        await db.Database.ExecuteSqlRawAsync(BuildMissingIndexSql(db));

        // 3. Record the baseline as applied.
        var history = db.GetService<IHistoryRepository>();
        await db.Database.ExecuteSqlRawAsync(history.GetCreateIfNotExistsScript());
        var efVersion = typeof(DbContext).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .Select(a => a.InformationalVersion.Split('+')[0])
            .FirstOrDefault() ?? "8.0.10";
        await db.Database.ExecuteSqlRawAsync(history.GetInsertScript(new HistoryRow(baselineId, efVersion)));

        await tx.CommitAsync();
    }

    private static string BuildMissingIndexSql(SpendSmartDbContext db)
    {
        var sql = new System.Text.StringBuilder();
        foreach (var table in db.GetService<IDesignTimeModel>().Model.GetRelationalModel().Tables)
        {
            var qualified = table.Schema is null ? $"[{table.Name}]" : $"[{table.Schema}].[{table.Name}]";
            foreach (var index in table.Indexes)
            {
                var columns = string.Join(", ", index.Columns.Select((c, i) =>
                    $"[{c.Name}]" + (index.IsDescending is { } desc && i < desc.Count && desc[i] ? " DESC" : "")));
                var where = string.IsNullOrEmpty(index.Filter) ? "" : $" WHERE {index.Filter}";
                sql.AppendLine(
                    $"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'{index.Name}' AND object_id = OBJECT_ID(N'{qualified}')) " +
                    $"CREATE {(index.IsUnique ? "UNIQUE " : "")}INDEX [{index.Name}] ON {qualified} ({columns}){where};");
            }
        }
        return sql.Length == 0 ? "SELECT 1;" : sql.ToString();
    }

    // The schema-upgrade script that DatabaseSeeder used to run on every startup. Each statement is
    // guarded (IF COL_LENGTH / OBJECT_ID ...), so it is a no-op on a database that is already current.
    // It now runs at most once per database, just before that database is marked as baselined.
    private const string LegacyUpgradeSql = """

            IF COL_LENGTH('Transactions', 'Remarks') IS NULL
                ALTER TABLE [Transactions] ADD [Remarks] nvarchar(1000) NOT NULL CONSTRAINT [DF_Transactions_Remarks] DEFAULT N'';
            IF COL_LENGTH('Transactions', 'TransferGroupId') IS NULL
                ALTER TABLE [Transactions] ADD [TransferGroupId] uniqueidentifier NULL;
            IF COL_LENGTH('Users', 'Email') IS NULL
                ALTER TABLE [Users] ADD [Email] nvarchar(320) NULL;
            IF COL_LENGTH('Users', 'PasswordResetCodeHash') IS NULL
                ALTER TABLE [Users] ADD [PasswordResetCodeHash] nvarchar(200) NULL;
            IF COL_LENGTH('Users', 'PasswordResetCodeExpiresAt') IS NULL
                ALTER TABLE [Users] ADD [PasswordResetCodeExpiresAt] datetime2 NULL;
            IF COL_LENGTH('Users', 'PasswordResetVerifiedAt') IS NULL
                ALTER TABLE [Users] ADD [PasswordResetVerifiedAt] datetime2 NULL;
            IF COL_LENGTH('Users', 'PasswordResetFailedAttempts') IS NULL
                ALTER TABLE [Users] ADD [PasswordResetFailedAttempts] int NOT NULL CONSTRAINT [DF_Users_PasswordResetFailedAttempts] DEFAULT 0;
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
            IF OBJECT_ID('RecurringTransactions', 'U') IS NOT NULL
            BEGIN
                IF COL_LENGTH('RecurringTransactions', 'CashAccountId') IS NULL
                BEGIN
                    ALTER TABLE [RecurringTransactions] ADD [CashAccountId] int NULL;
                    ALTER TABLE [RecurringTransactions] ADD CONSTRAINT [FK_RecurringTransactions_CashAccounts_CashAccountId]
                        FOREIGN KEY ([CashAccountId]) REFERENCES [CashAccounts]([Id]) ON DELETE NO ACTION;
                END;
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

            IF OBJECT_ID('CashAccounts', 'U') IS NULL
            BEGIN
                CREATE TABLE [CashAccounts] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_CashAccounts] PRIMARY KEY,
                    [UserId] int NOT NULL CONSTRAINT [FK_CashAccounts_Users_UserId] FOREIGN KEY REFERENCES [Users]([Id]) ON DELETE CASCADE,
                    [Name] nvarchar(100) NOT NULL,
                    [AccountType] nvarchar(50) NOT NULL,
                    [OpeningBalance] decimal(18,2) NOT NULL CONSTRAINT [DF_CashAccounts_OpeningBalance] DEFAULT 0,
                    [Currency] nvarchar(10) NOT NULL CONSTRAINT [DF_CashAccounts_Currency] DEFAULT N'INR',
                    [IsActive] bit NOT NULL CONSTRAINT [DF_CashAccounts_IsActive] DEFAULT 1,
                    [CreatedAt] datetime2 NOT NULL CONSTRAINT [DF_CashAccounts_CreatedAt] DEFAULT GETUTCDATE(),
                    [UpdatedAt] datetime2 NULL
                );
                CREATE INDEX [IX_CashAccounts_UserId_IsActive] ON [CashAccounts] ([UserId], [IsActive]);
            END;

            IF COL_LENGTH('Transactions', 'CashAccountId') IS NULL
            BEGIN
                ALTER TABLE [Transactions] ADD [CashAccountId] int NULL;
                ALTER TABLE [Transactions] ADD CONSTRAINT [FK_Transactions_CashAccounts_CashAccountId]
                    FOREIGN KEY ([CashAccountId]) REFERENCES [CashAccounts]([Id]) ON DELETE NO ACTION;
            END;

            IF OBJECT_ID('FixedDeposits', 'U') IS NULL
            BEGIN
                CREATE TABLE [FixedDeposits] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_FixedDeposits] PRIMARY KEY,
                    [UserId] int NOT NULL CONSTRAINT [FK_FixedDeposits_Users_UserId] FOREIGN KEY REFERENCES [Users]([Id]) ON DELETE CASCADE,
                    [InstitutionName] nvarchar(150) NOT NULL,
                    [Name] nvarchar(150) NOT NULL,
                    [PrincipalAmount] decimal(18,2) NOT NULL,
                    [AnnualInterestRate] decimal(5,2) NOT NULL,
                    [OpeningDate] datetime2 NOT NULL,
                    [MaturityDate] datetime2 NOT NULL,
                    [ExpectedMaturityAmount] decimal(18,2) NOT NULL,
                    [CompoundingFrequency] nvarchar(50) NOT NULL CONSTRAINT [DF_FixedDeposits_CompoundingFrequency] DEFAULT N'Quarterly',
                    [CashAccountId] int NOT NULL CONSTRAINT [FK_FixedDeposits_CashAccounts_CashAccountId] FOREIGN KEY REFERENCES [CashAccounts]([Id]),
                    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_FixedDeposits_Status] DEFAULT N'Active',
                    [Notes] nvarchar(1000) NULL,
                    [CreatedAt] datetime2 NOT NULL CONSTRAINT [DF_FixedDeposits_CreatedAt] DEFAULT GETUTCDATE(),
                    [MaturedAt] datetime2 NULL,
                    [ActualMaturityReceived] decimal(18,2) NULL,
                    [FundingTransactionId] int NULL,
                    [MaturityTransactionId] int NULL
                );
                CREATE INDEX [IX_FixedDeposits_UserId_Status] ON [FixedDeposits] ([UserId], [Status]);
            END;

            IF OBJECT_ID('RecurringDeposits', 'U') IS NULL
            BEGIN
                CREATE TABLE [RecurringDeposits] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_RecurringDeposits] PRIMARY KEY,
                    [UserId] int NOT NULL CONSTRAINT [FK_RecurringDeposits_Users_UserId] FOREIGN KEY REFERENCES [Users]([Id]) ON DELETE CASCADE,
                    [InstitutionName] nvarchar(150) NOT NULL,
                    [Name] nvarchar(150) NOT NULL,
                    [MonthlyInstallmentAmount] decimal(18,2) NOT NULL,
                    [OpeningDate] datetime2 NOT NULL,
                    [FirstInstallmentDate] datetime2 NOT NULL,
                    [InstallmentDay] int NOT NULL,
                    [MaturityDate] datetime2 NOT NULL,
                    [AnnualInterestRate] decimal(5,2) NULL,
                    [TotalExpectedInstallments] int NOT NULL,
                    [PaidInstallmentsCount] int NOT NULL CONSTRAINT [DF_RecurringDeposits_PaidCount] DEFAULT 0,
                    [TotalPrincipalPaid] decimal(18,2) NOT NULL CONSTRAINT [DF_RecurringDeposits_TotalPrincipal] DEFAULT 0,
                    [ExpectedMaturityAmount] decimal(18,2) NULL,
                    [CashAccountId] int NOT NULL CONSTRAINT [FK_RecurringDeposits_CashAccounts_CashAccountId] FOREIGN KEY REFERENCES [CashAccounts]([Id]),
                    [RecurringTransactionId] int NULL CONSTRAINT [FK_RecurringDeposits_RecurringTransactions_RecurringTransactionId] FOREIGN KEY REFERENCES [RecurringTransactions]([Id]),
                    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_RecurringDeposits_Status] DEFAULT N'Active',
                    [Notes] nvarchar(1000) NULL,
                    [CreatedAt] datetime2 NOT NULL CONSTRAINT [DF_RecurringDeposits_CreatedAt] DEFAULT GETUTCDATE()
                );
                CREATE INDEX [IX_RecurringDeposits_UserId_Status] ON [RecurringDeposits] ([UserId], [Status]);
            END;

            IF OBJECT_ID('RDInstallments', 'U') IS NULL
            BEGIN
                CREATE TABLE [RDInstallments] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_RDInstallments] PRIMARY KEY,
                    [RecurringDepositId] int NOT NULL CONSTRAINT [FK_RDInstallments_RecurringDeposits_RDId] FOREIGN KEY REFERENCES [RecurringDeposits]([Id]) ON DELETE CASCADE,
                    [InstallmentNumber] int NOT NULL,
                    [DueDate] datetime2 NOT NULL,
                    [Amount] decimal(18,2) NOT NULL,
                    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_RDInstallments_Status] DEFAULT N'Scheduled',
                    [PaidAt] datetime2 NULL,
                    [PaymentTransactionId] int NULL CONSTRAINT [FK_RDInstallments_Transactions_PaymentTxId] FOREIGN KEY REFERENCES [Transactions]([Id])
                );
                CREATE UNIQUE INDEX [IX_RDInstallments_RDId_Number] ON [RDInstallments] ([RecurringDepositId], [InstallmentNumber]);
            END;

            IF OBJECT_ID('StockInvestments', 'U') IS NULL
            BEGIN
                CREATE TABLE [StockInvestments] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_StockInvestments] PRIMARY KEY,
                    [UserId] int NOT NULL CONSTRAINT [FK_StockInvestments_Users_UserId] FOREIGN KEY REFERENCES [Users]([Id]) ON DELETE CASCADE,
                    [StockName] nvarchar(100) NOT NULL,
                    [InvestmentAmount] decimal(18,2) NOT NULL,
                    [InvestmentDate] datetime2 NOT NULL,
                    [CashAccountId] int NOT NULL CONSTRAINT [FK_StockInvestments_CashAccounts_CashAccountId] FOREIGN KEY REFERENCES [CashAccounts]([Id]),
                    [CurrentEstimatedValue] decimal(18,2) NULL,
                    [Notes] nvarchar(1000) NULL,
                    [CreatedAt] datetime2 NOT NULL CONSTRAINT [DF_StockInvestments_CreatedAt] DEFAULT GETUTCDATE(),
                    [UpdatedAt] datetime2 NULL,
                    [FundingTransactionId] int NULL
                );
                CREATE INDEX [IX_StockInvestments_UserId_StockName] ON [StockInvestments] ([UserId], [StockName]);
            END;

            IF OBJECT_ID('FixedDeposits', 'U') IS NOT NULL
            BEGIN
                IF COL_LENGTH('FixedDeposits', 'InterestCalculationMethod') IS NULL
                    ALTER TABLE [FixedDeposits] ADD [InterestCalculationMethod] nvarchar(30) NOT NULL CONSTRAINT [DF_FixedDeposits_Method] DEFAULT N'Compound';
                IF EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID('FixedDeposits') AND name = 'CompoundingFrequency' AND is_nullable = 0)
                    ALTER TABLE [FixedDeposits] ALTER COLUMN [CompoundingFrequency] nvarchar(50) NULL;
                IF COL_LENGTH('FixedDeposits', 'InterestPayoutFrequency') IS NULL
                    ALTER TABLE [FixedDeposits] ADD [InterestPayoutFrequency] nvarchar(50) NOT NULL CONSTRAINT [DF_FixedDeposits_PayoutFreq] DEFAULT N'At maturity';
                IF COL_LENGTH('FixedDeposits', 'BankReferenceNumber') IS NULL
                    ALTER TABLE [FixedDeposits] ADD [BankReferenceNumber] nvarchar(100) NULL;
                IF COL_LENGTH('FixedDeposits', 'PrematurePenaltyRate') IS NULL
                    ALTER TABLE [FixedDeposits] ADD [PrematurePenaltyRate] decimal(5,2) NULL;
                IF COL_LENGTH('FixedDeposits', 'PenaltyAmount') IS NULL
                    ALTER TABLE [FixedDeposits] ADD [PenaltyAmount] decimal(18,2) NULL;
                IF COL_LENGTH('FixedDeposits', 'TaxDeducted') IS NULL
                    ALTER TABLE [FixedDeposits] ADD [TaxDeducted] decimal(18,2) NULL;
                IF COL_LENGTH('FixedDeposits', 'InterestPaidPreviously') IS NULL
                    ALTER TABLE [FixedDeposits] ADD [InterestPaidPreviously] decimal(18,2) NOT NULL CONSTRAINT [DF_FixedDeposits_IntPaidPrev] DEFAULT 0;
                IF COL_LENGTH('FixedDeposits', 'ActualRedemptionDate') IS NULL
                    ALTER TABLE [FixedDeposits] ADD [ActualRedemptionDate] datetime2 NULL;
                IF COL_LENGTH('FixedDeposits', 'ActualSettlementAmount') IS NULL
                    ALTER TABLE [FixedDeposits] ADD [ActualSettlementAmount] decimal(18,2) NULL;
                IF COL_LENGTH('FixedDeposits', 'ConfirmedInterestReceived') IS NULL
                    ALTER TABLE [FixedDeposits] ADD [ConfirmedInterestReceived] decimal(18,2) NULL;
                IF COL_LENGTH('FixedDeposits', 'ReceivingCashAccountId') IS NULL
                BEGIN
                    ALTER TABLE [FixedDeposits] ADD [ReceivingCashAccountId] int NULL;
                    ALTER TABLE [FixedDeposits] ADD CONSTRAINT [FK_FixedDeposits_CashAccounts_ReceivingCashAccountId]
                        FOREIGN KEY ([ReceivingCashAccountId]) REFERENCES [CashAccounts]([Id]) ON DELETE NO ACTION;
                END;
            END;

            IF OBJECT_ID('RecurringDeposits', 'U') IS NOT NULL
            BEGIN
                IF COL_LENGTH('RecurringDeposits', 'InterestCalculationMethod') IS NULL
                    ALTER TABLE [RecurringDeposits] ADD [InterestCalculationMethod] nvarchar(30) NOT NULL CONSTRAINT [DF_RecurringDeposits_Method] DEFAULT N'Compound';
                IF COL_LENGTH('RecurringDeposits', 'CompoundingFrequency') IS NULL
                    ALTER TABLE [RecurringDeposits] ADD [CompoundingFrequency] nvarchar(50) NULL CONSTRAINT [DF_RecurringDeposits_CompFreq] DEFAULT N'Quarterly';
                IF COL_LENGTH('RecurringDeposits', 'InterestPayoutConvention') IS NULL
                    ALTER TABLE [RecurringDeposits] ADD [InterestPayoutConvention] nvarchar(50) NOT NULL CONSTRAINT [DF_RecurringDeposits_PayoutConv] DEFAULT N'At maturity';
                IF COL_LENGTH('RecurringDeposits', 'BankReferenceNumber') IS NULL
                    ALTER TABLE [RecurringDeposits] ADD [BankReferenceNumber] nvarchar(100) NULL;
                IF COL_LENGTH('RecurringDeposits', 'PrematurePenaltyRate') IS NULL
                    ALTER TABLE [RecurringDeposits] ADD [PrematurePenaltyRate] decimal(5,2) NULL;
                IF COL_LENGTH('RecurringDeposits', 'PenaltyAmount') IS NULL
                    ALTER TABLE [RecurringDeposits] ADD [PenaltyAmount] decimal(18,2) NULL;
                IF COL_LENGTH('RecurringDeposits', 'TaxDeducted') IS NULL
                    ALTER TABLE [RecurringDeposits] ADD [TaxDeducted] decimal(18,2) NULL;
                IF COL_LENGTH('RecurringDeposits', 'InterestPaidPreviously') IS NULL
                    ALTER TABLE [RecurringDeposits] ADD [InterestPaidPreviously] decimal(18,2) NOT NULL CONSTRAINT [DF_RecurringDeposits_IntPaidPrev] DEFAULT 0;
                IF COL_LENGTH('RecurringDeposits', 'ActualClosureDate') IS NULL
                    ALTER TABLE [RecurringDeposits] ADD [ActualClosureDate] datetime2 NULL;
                IF COL_LENGTH('RecurringDeposits', 'ActualSettlementAmount') IS NULL
                    ALTER TABLE [RecurringDeposits] ADD [ActualSettlementAmount] decimal(18,2) NULL;
                IF COL_LENGTH('RecurringDeposits', 'ConfirmedInterestReceived') IS NULL
                    ALTER TABLE [RecurringDeposits] ADD [ConfirmedInterestReceived] decimal(18,2) NULL;
                IF COL_LENGTH('RecurringDeposits', 'ReceivingCashAccountId') IS NULL
                BEGIN
                    ALTER TABLE [RecurringDeposits] ADD [ReceivingCashAccountId] int NULL;
                    ALTER TABLE [RecurringDeposits] ADD CONSTRAINT [FK_RecurringDeposits_CashAccounts_ReceivingCashAccountId]
                        FOREIGN KEY ([ReceivingCashAccountId]) REFERENCES [CashAccounts]([Id]) ON DELETE NO ACTION;
                END;
                IF COL_LENGTH('RecurringDeposits', 'SettlementTransactionId') IS NULL
                BEGIN
                    ALTER TABLE [RecurringDeposits] ADD [SettlementTransactionId] int NULL;
                    ALTER TABLE [RecurringDeposits] ADD CONSTRAINT [FK_RecurringDeposits_Transactions_SettlementTx]
                        FOREIGN KEY ([SettlementTransactionId]) REFERENCES [Transactions]([Id]) ON DELETE NO ACTION;
                END;
            END;

            IF OBJECT_ID('RDInstallments', 'U') IS NOT NULL
            BEGIN
                IF COL_LENGTH('RDInstallments', 'FundingCashAccountId') IS NULL
                BEGIN
                    ALTER TABLE [RDInstallments] ADD [FundingCashAccountId] int NULL;
                    ALTER TABLE [RDInstallments] ADD CONSTRAINT [FK_RDInstallments_CashAccounts_FundingAcc]
                        FOREIGN KEY ([FundingCashAccountId]) REFERENCES [CashAccounts]([Id]) ON DELETE NO ACTION;
                END;
                IF COL_LENGTH('RDInstallments', 'AmountPaid') IS NULL
                    ALTER TABLE [RDInstallments] ADD [AmountPaid] decimal(18,2) NULL;
                IF COL_LENGTH('RDInstallments', 'Notes') IS NULL
                    ALTER TABLE [RDInstallments] ADD [Notes] nvarchar(500) NULL;
            END;

            IF OBJECT_ID('StockInvestments', 'U') IS NOT NULL
            BEGIN
                IF COL_LENGTH('StockInvestments', 'Symbol') IS NULL
                    ALTER TABLE [StockInvestments] ADD [Symbol] nvarchar(50) NULL;
                IF COL_LENGTH('StockInvestments', 'Quantity') IS NULL
                    ALTER TABLE [StockInvestments] ADD [Quantity] decimal(18,4) NULL;
                IF COL_LENGTH('StockInvestments', 'BuyPrice') IS NULL
                    ALTER TABLE [StockInvestments] ADD [BuyPrice] decimal(18,2) NULL;
                IF COL_LENGTH('StockInvestments', 'RemainingAmount') IS NULL
                BEGIN
                    ALTER TABLE [StockInvestments] ADD [RemainingAmount] decimal(18,2) NULL;
                    EXEC('UPDATE [StockInvestments] SET [RemainingAmount] = [InvestmentAmount] WHERE [RemainingAmount] IS NULL');
                END;
                IF COL_LENGTH('StockInvestments', 'Status') IS NULL
                    ALTER TABLE [StockInvestments] ADD [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_StockInvestments_Status] DEFAULT N'Active';
            END;

            IF OBJECT_ID('StockSales', 'U') IS NULL
            BEGIN
                CREATE TABLE [StockSales] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_StockSales] PRIMARY KEY,
                    [UserId] int NOT NULL CONSTRAINT [FK_StockSales_Users] FOREIGN KEY REFERENCES [Users]([Id]) ON DELETE CASCADE,
                    [StockInvestmentId] int NOT NULL CONSTRAINT [FK_StockSales_StockInvestments] FOREIGN KEY REFERENCES [StockInvestments]([Id]) ON DELETE NO ACTION,
                    [StockName] nvarchar(100) NOT NULL,
                    [Symbol] nvarchar(50) NULL,
                    [QuantitySold] decimal(18,4) NULL,
                    [SalePrice] decimal(18,2) NULL,
                    [SaleProceeds] decimal(18,2) NOT NULL,
                    [CostBasis] decimal(18,2) NOT NULL,
                    [RealisedGainLoss] decimal(18,2) NOT NULL,
                    [SaleDate] datetime2 NOT NULL,
                    [CashAccountId] int NOT NULL CONSTRAINT [FK_StockSales_CashAccounts] FOREIGN KEY REFERENCES [CashAccounts]([Id]) ON DELETE NO ACTION,
                    [TransactionId] int NULL CONSTRAINT [FK_StockSales_Transactions] FOREIGN KEY REFERENCES [Transactions]([Id]) ON DELETE NO ACTION,
                    [ClientRequestId] nvarchar(100) NULL,
                    [Notes] nvarchar(1000) NULL,
                    [CreatedAt] datetime2 NOT NULL CONSTRAINT [DF_StockSales_CreatedAt] DEFAULT GETUTCDATE()
                );
                CREATE INDEX [IX_StockSales_UserId_StockName] ON [StockSales] ([UserId], [StockName]);
            END
            ELSE IF COL_LENGTH('StockSales', 'ClientRequestId') IS NULL
            BEGIN
                ALTER TABLE [StockSales] ADD [ClientRequestId] nvarchar(100) NULL;
            END;

            IF OBJECT_ID('StockPurchases', 'U') IS NULL
            BEGIN
                CREATE TABLE [StockPurchases] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_StockPurchases] PRIMARY KEY,
                    [UserId] int NOT NULL CONSTRAINT [FK_StockPurchases_Users] FOREIGN KEY REFERENCES [Users]([Id]) ON DELETE CASCADE,
                    [StockInvestmentId] int NOT NULL CONSTRAINT [FK_StockPurchases_StockInvestments] FOREIGN KEY REFERENCES [StockInvestments]([Id]) ON DELETE NO ACTION,
                    [StockName] nvarchar(100) NOT NULL,
                    [Symbol] nvarchar(50) NULL,
                    [Quantity] int NOT NULL,
                    [PurchasePrice] decimal(18,4) NOT NULL,
                    [TotalAmount] decimal(18,2) NOT NULL,
                    [PurchaseDate] datetime2 NOT NULL,
                    [CashAccountId] int NOT NULL CONSTRAINT [FK_StockPurchases_CashAccounts] FOREIGN KEY REFERENCES [CashAccounts]([Id]) ON DELETE NO ACTION,
                    [TransactionId] int NULL CONSTRAINT [FK_StockPurchases_Transactions] FOREIGN KEY REFERENCES [Transactions]([Id]) ON DELETE NO ACTION,
                    [ClientRequestId] nvarchar(100) NULL,
                    [Notes] nvarchar(1000) NULL,
                    [CreatedAt] datetime2 NOT NULL CONSTRAINT [DF_StockPurchases_CreatedAt] DEFAULT GETUTCDATE()
                );
                CREATE INDEX [IX_StockPurchases_UserId_StockName] ON [StockPurchases] ([UserId], [StockName]);
            END;

            IF OBJECT_ID('AdminAuditLogs', 'U') IS NULL
            BEGIN
                CREATE TABLE [AdminAuditLogs] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_AdminAuditLogs] PRIMARY KEY,
                    [AdminUserId] int NOT NULL CONSTRAINT [FK_AdminAuditLogs_Users_AdminUserId] FOREIGN KEY REFERENCES [Users]([Id]) ON DELETE CASCADE,
                    [ActionType] nvarchar(100) NOT NULL,
                    [Description] nvarchar(1000) NOT NULL,
                    [TargetUserId] int NULL,
                    [Timestamp] datetime2 NOT NULL CONSTRAINT [DF_AdminAuditLogs_Timestamp] DEFAULT GETUTCDATE()
                );
                CREATE INDEX [IX_AdminAuditLogs_Timestamp] ON [AdminAuditLogs] ([Timestamp] DESC);
            END;

            IF OBJECT_ID('MutualFundSips', 'U') IS NULL
            BEGIN
                CREATE TABLE [MutualFundSips] (
                    [Id] INT IDENTITY(1,1) NOT NULL CONSTRAINT [PK_MutualFundSips] PRIMARY KEY,
                    [UserId] INT NOT NULL CONSTRAINT [FK_MutualFundSips_Users_UserId] FOREIGN KEY REFERENCES [Users]([Id]) ON DELETE CASCADE,
                    [FundName] NVARCHAR(150) NOT NULL,
                    [SchemeName] NVARCHAR(200) NOT NULL,
                    [SchemeType] NVARCHAR(50) NULL,
                    [SchemeCode] NVARCHAR(50) NULL,
                    [MonthlyInstallmentAmount] DECIMAL(18,2) NOT NULL,
                    [StartDate] DATETIME2 NOT NULL,
                    [PaymentDay] INT NOT NULL,
                    [CashAccountId] INT NOT NULL CONSTRAINT [FK_MutualFundSips_CashAccounts_CashAccountId] FOREIGN KEY REFERENCES [CashAccounts]([Id]) ON DELETE NO ACTION,
                    [LatestNAV] DECIMAL(18,4) NULL,
                    [LatestNAVDate] DATETIME2 NULL,
                    [TotalInvestedAmount] DECIMAL(18,2) NOT NULL CONSTRAINT [DF_MutualFundSips_TotalInvestedAmount] DEFAULT 0.00,
                    [RemainingCostBasis] DECIMAL(18,2) NOT NULL CONSTRAINT [DF_MutualFundSips_RemainingCostBasis] DEFAULT 0.00,
                    [TotalUnitsHeld] DECIMAL(18,4) NOT NULL CONSTRAINT [DF_MutualFundSips_TotalUnitsHeld] DEFAULT 0.0000,
                    [AverageCostPerUnit] DECIMAL(18,4) NOT NULL CONSTRAINT [DF_MutualFundSips_AverageCostPerUnit] DEFAULT 0.0000,
                    [Status] NVARCHAR(30) NOT NULL CONSTRAINT [DF_MutualFundSips_Status] DEFAULT N'Active',
                    [Notes] NVARCHAR(1000) NULL,
                    [NextDueDate] DATETIME2 NULL,
                    [RecurringTransactionId] INT NULL CONSTRAINT [FK_MutualFundSips_RecurringTransactions_RecurringTransactionId] FOREIGN KEY REFERENCES [RecurringTransactions]([Id]) ON DELETE NO ACTION,
                    [CreatedAt] DATETIME2 NOT NULL CONSTRAINT [DF_MutualFundSips_CreatedAt] DEFAULT GETUTCDATE(),
                    [UpdatedAt] DATETIME2 NULL
                );
                CREATE INDEX [IX_MutualFundSips_UserId_Status] ON [MutualFundSips] ([UserId], [Status]);
            END;

            IF OBJECT_ID('SipInstallments', 'U') IS NULL
            BEGIN
                CREATE TABLE [SipInstallments] (
                    [Id] INT IDENTITY(1,1) NOT NULL CONSTRAINT [PK_SipInstallments] PRIMARY KEY,
                    [MutualFundSipId] INT NOT NULL CONSTRAINT [FK_SipInstallments_MutualFundSips_MutualFundSipId] FOREIGN KEY REFERENCES [MutualFundSips]([Id]) ON DELETE CASCADE,
                    [InstallmentNumber] INT NOT NULL,
                    [ScheduledDate] DATETIME2 NOT NULL,
                    [PaymentDate] DATETIME2 NULL,
                    [InvestmentAmount] DECIMAL(18,2) NOT NULL,
                    [ApplicableNAV] DECIMAL(18,4) NULL,
                    [NAVDate] DATETIME2 NULL,
                    [UnitsPurchased] DECIMAL(18,4) NULL,
                    [CashAccountId] INT NOT NULL CONSTRAINT [FK_SipInstallments_CashAccounts_CashAccountId] FOREIGN KEY REFERENCES [CashAccounts]([Id]) ON DELETE NO ACTION,
                    [PaymentStatus] NVARCHAR(30) NOT NULL CONSTRAINT [DF_SipInstallments_PaymentStatus] DEFAULT N'Scheduled',
                    [PaymentTransactionId] INT NULL CONSTRAINT [FK_SipInstallments_Transactions_PaymentTransactionId] FOREIGN KEY REFERENCES [Transactions]([Id]) ON DELETE NO ACTION,
                    [ClientRequestId] NVARCHAR(100) NULL,
                    [Notes] NVARCHAR(1000) NULL,
                    [CreatedAt] DATETIME2 NOT NULL CONSTRAINT [DF_SipInstallments_CreatedAt] DEFAULT GETUTCDATE()
                );
                CREATE INDEX [IX_SipInstallments_MutualFundSipId_ScheduledDate] ON [SipInstallments] ([MutualFundSipId], [ScheduledDate]);
            END;

            IF OBJECT_ID('SipRedemptions', 'U') IS NULL
            BEGIN
                CREATE TABLE [SipRedemptions] (
                    [Id] INT IDENTITY(1,1) NOT NULL CONSTRAINT [PK_SipRedemptions] PRIMARY KEY,
                    [UserId] INT NOT NULL CONSTRAINT [FK_SipRedemptions_Users_UserId] FOREIGN KEY REFERENCES [Users]([Id]) ON DELETE CASCADE,
                    [MutualFundSipId] INT NOT NULL CONSTRAINT [FK_SipRedemptions_MutualFundSips_MutualFundSipId] FOREIGN KEY REFERENCES [MutualFundSips]([Id]) ON DELETE NO ACTION,
                    [RedemptionType] NVARCHAR(30) NOT NULL,
                    [UnitsRedeemed] DECIMAL(18,4) NOT NULL,
                    [RedemptionNAV] DECIMAL(18,4) NOT NULL,
                    [NAVDate] DATETIME2 NOT NULL,
                    [GrossProceeds] DECIMAL(18,2) NOT NULL,
                    [CostBasis] DECIMAL(18,2) NOT NULL,
                    [RealisedProfitLoss] DECIMAL(18,2) NOT NULL,
                    [RedemptionDate] DATETIME2 NOT NULL,
                    [CashAccountId] INT NOT NULL CONSTRAINT [FK_SipRedemptions_CashAccounts_CashAccountId] FOREIGN KEY REFERENCES [CashAccounts]([Id]) ON DELETE NO ACTION,
                    [TransactionId] INT NULL CONSTRAINT [FK_SipRedemptions_Transactions_TransactionId] FOREIGN KEY REFERENCES [Transactions]([Id]) ON DELETE NO ACTION,
                    [ClientRequestId] NVARCHAR(100) NULL,
                    [Notes] NVARCHAR(1000) NULL,
                    [CreatedAt] DATETIME2 NOT NULL CONSTRAINT [DF_SipRedemptions_CreatedAt] DEFAULT GETUTCDATE()
                );
                CREATE INDEX [IX_SipRedemptions_UserId_MutualFundSipId] ON [SipRedemptions] ([UserId], [MutualFundSipId]);
            END;

            IF OBJECT_ID('SavingsGoals', 'U') IS NULL
            BEGIN
                CREATE TABLE [SavingsGoals] (
                    [Id] INT IDENTITY(1,1) NOT NULL CONSTRAINT [PK_SavingsGoals] PRIMARY KEY,
                    [UserId] INT NOT NULL CONSTRAINT [FK_SavingsGoals_Users_UserId] FOREIGN KEY REFERENCES [Users]([Id]) ON DELETE CASCADE,
                    [Name] NVARCHAR(200) NOT NULL,
                    [Target] DECIMAL(18,2) NOT NULL,
                    [Saved] DECIMAL(18,2) NOT NULL,
                    [TargetDate] DATETIME2 NOT NULL,
                    [CreatedAt] DATETIME2 NOT NULL CONSTRAINT [DF_SavingsGoals_CreatedAt] DEFAULT GETUTCDATE()
                );
                CREATE INDEX [IX_SavingsGoals_UserId] ON [SavingsGoals] ([UserId]);
            END;

            IF OBJECT_ID('SipModificationHistories', 'U') IS NULL
            BEGIN
                CREATE TABLE [SipModificationHistories] (
                    [Id] INT IDENTITY(1,1) NOT NULL CONSTRAINT [PK_SipModificationHistories] PRIMARY KEY,
                    [MutualFundSipId] INT NOT NULL CONSTRAINT [FK_SipModificationHistories_MutualFundSips_MutualFundSipId] FOREIGN KEY REFERENCES [MutualFundSips]([Id]) ON DELETE CASCADE,
                    [PreviousAmount] DECIMAL(18,2) NOT NULL,
                    [NewAmount] DECIMAL(18,2) NOT NULL,
                    [ModificationDate] DATETIME2 NOT NULL,
                    [EffectiveDate] DATETIME2 NOT NULL,
                    [PreviousCashAccountId] INT NULL CONSTRAINT [FK_SipMod_CashAccounts_Prev] FOREIGN KEY REFERENCES [CashAccounts]([Id]) ON DELETE NO ACTION,
                    [NewCashAccountId] INT NULL CONSTRAINT [FK_SipMod_CashAccounts_New] FOREIGN KEY REFERENCES [CashAccounts]([Id]) ON DELETE NO ACTION,
                    [Notes] NVARCHAR(1000) NULL,
                    [CreatedAt] DATETIME2 NOT NULL CONSTRAINT [DF_SipMod_CreatedAt] DEFAULT GETUTCDATE()
                );
                CREATE INDEX [IX_SipModificationHistories_MutualFundSipId] ON [SipModificationHistories] ([MutualFundSipId], [ModificationDate] DESC);
            END;
            """;
}
