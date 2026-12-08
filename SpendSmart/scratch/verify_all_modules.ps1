$connectionString = "Server=localhost\SQLEXPRESS;Database=SpendSmart;Trusted_Connection=True;TrustServerCertificate=True;"
$conn = New-Object System.Data.SqlClient.SqlConnection($connectionString)
$conn.Open()

Write-Host "--- Checking Schema Integrity ---" -ForegroundColor Cyan
$query = @"
SELECT TABLE_NAME, COLUMN_NAME, DATA_TYPE, CHARACTER_MAXIMUM_LENGTH 
FROM INFORMATION_SCHEMA.COLUMNS 
WHERE TABLE_NAME IN ('FixedDeposits', 'RecurringDeposits', 'RDInstallments', 'StockInvestments', 'StockSales')
ORDER BY TABLE_NAME, ORDINAL_POSITION
"@

$cmd = $conn.CreateCommand()
$cmd.CommandText = $query
$reader = $cmd.ExecuteReader()
$currentTable = ""
while ($reader.Read()) {
    $tbl = $reader["TABLE_NAME"]
    if ($tbl -ne $currentTable) {
        $currentTable = $tbl
        Write-Host "`nTable: $tbl" -ForegroundColor Yellow
    }
    Write-Host ("  - {0} ({1})" -f $reader["COLUMN_NAME"], $reader["DATA_TYPE"])
}
$reader.Close()

Write-Host "`n--- Checking Recent Users & Accounts ---" -ForegroundColor Cyan
$cmd.CommandText = "SELECT TOP 5 Id, Username, Email FROM Users ORDER BY Id DESC"
$reader = $cmd.ExecuteReader()
while ($reader.Read()) {
    Write-Host ("  User #{0}: {1} ({2})" -f $reader["Id"], $reader["Username"], $reader["Email"])
}
$reader.Close()

$cmd.CommandText = "SELECT TOP 10 Id, UserId, Name, AccountType, OpeningBalance, IsActive FROM CashAccounts WHERE IsActive = 1"
$reader = $cmd.ExecuteReader()
Write-Host "`nActive Cash Accounts:"
while ($reader.Read()) {
    Write-Host ("  Account #{0} (User {1}): {2} [{3}] - Opening: {4}" -f $reader["Id"], $reader["UserId"], $reader["Name"], $reader["AccountType"], $reader["OpeningBalance"])
}
$reader.Close()

$conn.Close()
Write-Host "`nSchema & DB check complete!" -ForegroundColor Green
