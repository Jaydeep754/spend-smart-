using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SpendSmart.Data.Migrations
{
    /// <inheritdoc />
    public partial class ConvertLegacyTransfers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Legacy wallet transfers were stored as an Expense + Income pair in the "Transfer" category,
            // which inflated income/expense totals. Convert them to TransferOut/TransferIn.
            // The credit leg was always inserted right after the debit leg, so pair them by Id + 1.
            // Idempotent: rows that are already converted no longer match the WHERE clauses.
            migrationBuilder.Sql("""
                DECLARE @pairs TABLE (DebitId int, CreditId int, Gid uniqueidentifier);
                INSERT INTO @pairs (DebitId, CreditId, Gid)
                SELECT d.Id, c.Id, NEWID()
                FROM [Transactions] d
                JOIN [Transactions] c ON c.Id = d.Id + 1 AND c.UserId = d.UserId AND c.Amount = d.Amount
                                     AND c.TransactionDate = d.TransactionDate AND c.CategoryId = d.CategoryId
                JOIN [Categories] cat ON cat.Id = d.CategoryId AND cat.Name = N'Transfer'
                WHERE d.Type = N'Expense' AND c.Type = N'Income'
                  AND d.Remarks LIKE N'Self account transfer to %' AND c.Remarks LIKE N'Self account transfer from %';
                UPDATE t SET t.Type = N'TransferOut', t.TransferGroupId = p.Gid FROM [Transactions] t JOIN @pairs p ON t.Id = p.DebitId;
                UPDATE t SET t.Type = N'TransferIn',  t.TransferGroupId = p.Gid FROM [Transactions] t JOIN @pairs p ON t.Id = p.CreditId;

                -- Any leftover unpaired legs: still a transfer, just without a partner id.
                UPDATE t SET t.Type = N'TransferOut' FROM [Transactions] t JOIN [Categories] cat ON cat.Id = t.CategoryId AND cat.Name = N'Transfer'
                WHERE t.Type = N'Expense' AND t.Remarks LIKE N'Self account transfer to %';
                UPDATE t SET t.Type = N'TransferIn' FROM [Transactions] t JOIN [Categories] cat ON cat.Id = t.CategoryId AND cat.Name = N'Transfer'
                WHERE t.Type = N'Income' AND t.Remarks LIKE N'Self account transfer from %';

                -- The Transfer category is not an expense category (keeps it out of expense dropdowns and budgets).
                UPDATE [Categories] SET [Type] = N'Transfer' WHERE [Name] = N'Transfer' AND [Type] <> N'Transfer';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Data conversion only; the old Expense/Income representation is not restored.
        }
    }
}
