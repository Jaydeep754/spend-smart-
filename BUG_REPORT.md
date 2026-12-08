# SpendSmart – Bug & Crash Report

Tested on 2026-12-05 against the running dev server (`http://localhost:5005`, SQL Server Express).
Build: **succeeds, 0 errors**. "CONFIRMED" = reproduced live (HTTP 500). Others are from code review.

## Fix status (2026-12-05)
- **Fixed:** all of sections A, B and C, plus a new SIP double-charge bug (B13). B12 was fixed together with A4.
- **Also fixed:** the password-change step now needs a one-time token that only the browser that passed the OTP step receives. The OTP page now shows its error message.
- **The 18 wrong SIP expense rows were deleted.** Copies are kept in `Backup_20261205_SipAutoExpenses` and `Backup_20261205_SipAutoExpenseAlerts`.
- **Still open:** section D only (restructuring, not bugs).
- **Sender email:** it's now in .NET user-secrets on this machine, not in `appsettings*.json`. It's still in the first git commit's history.
- **B13 (new):** the background job posted a plain Expense for every overdue SIP installment, then you got charged again when you paid it. It never bought any units. Now SIPs work like RDs: the installment is marked Due and you get an alert. **18 such Expense rows already exist in the dev DB** and need manual review.
- **Balance locks:** these are in-process per-account locks (`AccountLockRegistry`). They work for a single server. Running several instances would need a database lock instead.

---

## A. Crashes (HTTP 500 – unhandled exceptions)

| # | Where | How to trigger | Cause | Status |
|---|-------|----------------|-------|--------|
| A1 | `TransactionsController.Delete` (line 257) | Delete a transaction created by a stock buy / SIP / RD / FD | `StockPurchases.TransactionId`, `SipInstallments.PaymentTransactionId`, `RDInstallments.PaymentTransactionId`, `StockSales.TransactionId` etc. are FKs with `NoAction` → SQL FK violation | **CONFIRMED** |
| A2 | `WalletsController.Create` (line ~117) | Submit "Add account" with an empty name | Duplicate check calls `newAccount.Name.Trim()` even when `Name` is null | **CONFIRMED** |
| A3 | `AccountController.ChangePassword` GET (line 130) | Open `/Account/ChangePassword` without `?userName=` (works even logged out) | `userName.Trim()` on null | **CONFIRMED** |
| A4 | `Views/Calendar/Month.cshtml` line 5 | `/Calendar/Month?year=0&month=1` (or `year=10000`) | `new DateTime(year, …)` with year outside 1–9999; controller only validates month | **CONFIRMED** |
| A5 | `RecurringTransactionsController.Delete` (line 171) | Delete a recurring rule that belongs to an SIP or RD | `MutualFundSips.RecurringTransactionId` / `RecurringDeposits.RecurringTransactionId` FK `NoAction`; also deletes transactions referenced by `SipInstallments.PaymentTransactionId` | Code review |
| A6 | `TransactionsController.Create` (line 91) | Admin creates two active categories with the same name+type, then any user adds a transaction in it | `SingleOrDefaultAsync` by **name** throws when >1 match; `CategoriesController.Create` has no duplicate check | Code review |
| A7 | `AccountController.Login` (line 32) | A user registers with an email equal to another user's username (or vice-versa) | `SingleOrDefaultAsync` on `UserName == input OR Email == input` can match 2 rows | Code review |
| A8 | `AccountController.CurrentUserAsync` (line 218) | User deleted while their cookie is still valid → open Profile | `SingleAsync` throws | Code review |

## B. Data-corruption / logic bugs (no crash, wrong results)

1. **Deleting a recurring rule erases its history** – `RecurringTransactionsController.Delete` removes every past auto-posted transaction (and even matches by `Description == Name && Remarks.Contains("recurring")`). Cancelling Netflix wipes all past Netflix payments and silently rewrites account balances.
2. **Wallet transfers counted as income/expense** – `WalletsController.Transfer` writes an `Expense` + `Income` pair in a "Transfer" category. Dashboard income/expense totals, reports, charts and budgets are all inflated by self-transfers. Use a dedicated `Transfer` type (excluded from income/expense).
3. **RD-linked recurring rules never advance** – `RecurringService` (RD branch, ~line 66) never updates `NextDueDate`, so the rule is re-processed every minute forever and counted as "processed".
4. **One bad rule stops all others** – the `try/catch` in `RecurringService.ProcessInternalAsync` wraps the whole `foreach`; one exception aborts every remaining user's rules for that run.
5. **Race conditions on balances** – every balance check (Transactions Create/Edit, Transfer, Investments) is read-then-write without a lock or transaction; two quick submits can overdraw an account.
6. **Income edits/deletes can make balances negative** – balance check only runs when the *new* type is `Expense`. Lowering, changing or deleting an income has no check.
7. **Failed form still creates wallets** – `ResolveAccountAsync` saves new accounts (TOP:/OTHER choices) *before* validation; an invalid transaction still leaves a new account behind.
8. **Description & Remarks are secretly required** – with `<Nullable>enable</Nullable>`, non-nullable `string` props are implicitly `[Required]`. Blank Remarks → "The Remarks field is required." (CONFIRMED). The fallback `Description = category.Name` code is dead. Make them `string?`.
9. **Budget alert spam** – `CheckBudgetThresholdAsync` adds a new Alert on *every* expense once you're above 90%; `BudgetsController.Create` adds one every time you re-save. `EmailAlertSent` is never reset when the limit is raised.
10. **Goals are global & in-memory** – `GoalsController` uses the singleton `DemoDataStore`: every user sees/edits/deletes the *same* goals, they vanish on restart, and `List<T>` isn't thread-safe.
11. **Seeder resets a real password on every startup** – `DatabaseSeeder` (line ~497) re-hashes `jaydeep`'s password to the default each launch.
12. **Calendar `year` unvalidated** – `/Calendar?year=99999` runs a pointless query; clamp to a sane range like `ReportsController` does.

## C. Security issues

1. **OTP brute-force** – `VerifyOtp` has no attempt limit; a 6-digit code over 10 minutes is guessable by script. Add lockout after ~5 tries.
2. **Secrets/PII in config** – real personal email in `appsettings.json` `Email:From`; SMTP password intended to live there too. Use User Secrets / env vars.
3. **No rate limiting on Login/Register/ForgotPassword.**
4. **Admin can create categories with arbitrary `color` strings** rendered into views – check views encode them in `style=` attributes (possible CSS/attribute injection).

## D. Robustness / maintainability (why it breaks easily)

- **No EF migrations** – schema is `EnsureCreated()` + ~70 hand-written `IF COL_LENGTH… ALTER TABLE` statements in `DatabaseSeeder`. Any model change risks schema drift. Switch to `dotnet ef migrations`.
- **Balance formula copy-pasted in 5+ places** (Transactions, Wallets, Dashboard, Investments, Budgets) and computed by loading *all* transactions into memory, per account (N+1 in Dashboard). Put it in one `IBalanceService` using a SQL `SUM`.
- **`InvestmentsController` is 2,800 lines; `Investments/Index.cshtml` is 3,200 lines.** Split into FD / RD / Stock / SIP controllers + services.
- **Status strings everywhere** (`"Active"`, `"Due"`, `"Scheduled"`, `"Expense"`…) – use enums/constants; one typo = silent bug.
- **Every controller re-implements `GetCurrentUserId()`** – three different versions (`int.Parse` crash vs return 0 vs return null). Make one base controller / extension.
- **Test users litter the dev DB** – `scratch/` scripts created ~25 users (`cash_user_*`, `fdrd_user*`, …). Use a separate test DB.
- **No automated test project.**

---

### Suggested fix order
1. A1–A5 (crashes users can hit today)
2. B1, B2, B3 (silent wrong money numbers)
3. B5, B6, C1
4. Migrations + shared `BalanceService` + split Investments
