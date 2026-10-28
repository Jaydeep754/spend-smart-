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
