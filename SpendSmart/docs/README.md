# SpendSmart

SpendSmart is a student-friendly smart expense tracker built with ASP.NET Core MVC and Razor. This repository follows the supplied `SpendSmart_Blueprint.pdf` phase plan.

## Current status

The app now uses ASP.NET Core MVC, EF Core SQL Server, cookie authentication, hashed passwords, and database-backed transactions. Users can record income and expenses, while the `Admin` role can manage categories. The dashboard and monthly reports are calculated from stored transactions and render income/expense charts.

## Run locally

Install SQL Server Express or LocalDB first. The default connection targets `(localdb)\\MSSQLLocalDB`; for a full SQL Server instance, override it with an environment variable or edit `appsettings.Development.json`:

```powershell
$env:ConnectionStrings__SpendSmart = "Server=localhost;Database=SpendSmart;Trusted_Connection=True;TrustServerCertificate=True"
```

For SQL Server Express, a typical connection string is:

```powershell
$env:ConnectionStrings__SpendSmart = "Server=localhost\\SQLEXPRESS;Database=SpendSmart;Trusted_Connection=True;TrustServerCertificate=True"
```

Set the variable in the same terminal before `dotnet run`. If startup reports that the LocalDB runtime cannot be found, that is an environment setup problem: this machine does not currently have LocalDB or a SQL Server service installed.

```powershell
cd SpendSmart
dotnet restore
dotnet run
```

On first start, the database and tables are created automatically. Seeded accounts are:

- Admin: `boss` / `Boss@123` (can manage categories)
- User: `jaydeep` / `Jaydeep@123` (can add income and expenses)

Change these passwords before deploying. Passwords are stored as hashes; the seeded values are only development credentials.

## Database schema (EF Core migrations)

The schema is managed with EF Core migrations in `Data/Migrations`. On startup, `DatabaseSeeder` runs `Database.MigrateAsync()`, so a new database is created and an existing one is upgraded automatically.

Databases created before migrations were introduced (with `EnsureCreated()`) are detected by `Data/LegacyDatabaseBaseline.cs`: it adds any missing columns/indexes and records `InitialBaseline` as already applied in `__EFMigrationsHistory`, without touching data. This runs once per database.

To change the schema, edit the model and add a migration (needs the `dotnet-ef` tool, version 8.x):

```powershell
dotnet tool install --global dotnet-ef --version 8.0.10
cd SpendSmart
dotnet ef migrations add <Name> -o Data/Migrations
```

Do not edit `InitialBaseline`; add a new migration instead. One-off data fixes go in a migration's `Up()` via `migrationBuilder.Sql(...)` and should be idempotent.

## Tests

`SpendSmart.Tests` (xUnit) covers `BalanceService`, `DepositCalculationService`, `RecurringService` and `QuickEntryParser`. Database tests use an in-memory SQLite database, so they never touch SQL Server. From the repository root:

```powershell
dotnet test
```
