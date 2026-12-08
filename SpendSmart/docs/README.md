# SpendSmart

SpendSmart is a student-friendly smart expense tracker built with ASP.NET Core MVC and Razor. This repository follows the supplied `SpendSmart_Blueprint.pdf` phase plan.

## Current status

The app uses ASP.NET Core MVC, EF Core with SQLite by default (or optional SQL Server), cookie authentication, hashed passwords, and database-backed transactions. Users can record income and expenses, while the `Admin` role can manage categories. The dashboard and monthly reports are calculated from stored transactions and render income/expense charts.

## Run locally

The app uses SQLite by default, so no database server installation is needed. From the repository root, run:

```powershell
cd .\SpendSmart
dotnet restore
dotnet run
```

The SQLite database file (`spendsmart.db`) is created automatically in the working directory on first startup. The project targets .NET 8 and can roll forward to a newer installed runtime. To use SQL Server instead, set the provider and connection string in the same terminal before running:

```powershell
$env:DatabaseProvider = "SqlServer"
$env:ConnectionStrings__SpendSmart = "Server=localhost\SQLEXPRESS;Database=SpendSmart;Trusted_Connection=True;TrustServerCertificate=True"
dotnet run
```

On first start, the database and tables are created and sample data is seeded automatically. Seeded accounts are:

- Admin: `boss` / `Boss@123` (can manage categories)
- User: `jaydeep` / `Jaydeep@123` (can add income and expenses)

Change these passwords before deploying. Passwords are stored as hashes; the seeded values are only development credentials.
