$connectionString = "Server=localhost\SQLEXPRESS;Database=SpendSmart;Trusted_Connection=True;TrustServerCertificate=True;"
$conn = New-Object System.Data.SqlClient.SqlConnection($connectionString)
$conn.Open()

Write-Host "=== 1. Creating StockPurchases Table ===" -ForegroundColor Cyan
$cmd = $conn.CreateCommand()
$cmd.CommandText = @"
IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_NAME = 'StockPurchases')
BEGIN
    CREATE TABLE StockPurchases (
        Id INT IDENTITY(1,1) PRIMARY KEY,
        UserId INT NOT NULL CONSTRAINT FK_StockPurchases_Users REFERENCES Users(Id) ON DELETE CASCADE,
        StockInvestmentId INT NOT NULL CONSTRAINT FK_StockPurchases_StockInvestments REFERENCES StockInvestments(Id) ON DELETE NO ACTION,
        StockName NVARCHAR(100) NOT NULL,
        Symbol NVARCHAR(50) NULL,
        Quantity INT NOT NULL,
        PurchasePrice DECIMAL(18, 4) NOT NULL,
        TotalAmount DECIMAL(18, 2) NOT NULL,
        PurchaseDate DATETIME2 NOT NULL,
        CashAccountId INT NOT NULL CONSTRAINT FK_StockPurchases_CashAccounts REFERENCES CashAccounts(Id) ON DELETE NO ACTION,
        TransactionId INT NULL CONSTRAINT FK_StockPurchases_Transactions REFERENCES Transactions(Id) ON DELETE NO ACTION,
        ClientRequestId NVARCHAR(100) NULL,
        Notes NVARCHAR(1000) NULL,
        CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_StockPurchases_CreatedAt DEFAULT GETUTCDATE()
    );
    CREATE INDEX IX_StockPurchases_UserId ON StockPurchases(UserId);
    CREATE INDEX IX_StockPurchases_StockInvestmentId ON StockPurchases(StockInvestmentId);
    CREATE INDEX IX_StockPurchases_ClientRequestId ON StockPurchases(ClientRequestId);
    PRINT 'Created StockPurchases table';
END
ELSE
BEGIN
    PRINT 'StockPurchases table already exists';
END
"@
$cmd.ExecuteNonQuery()

Write-Host "=== 2. Checking ClientRequestId on StockSales ===" -ForegroundColor Cyan
$cmd.CommandText = @"
IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'StockSales' AND COLUMN_NAME = 'ClientRequestId')
BEGIN
    ALTER TABLE StockSales ADD ClientRequestId NVARCHAR(100) NULL;
    CREATE INDEX IX_StockSales_ClientRequestId ON StockSales(ClientRequestId);
    PRINT 'Added ClientRequestId to StockSales';
END
ELSE
BEGIN
    PRINT 'ClientRequestId already exists on StockSales';
END
"@
$cmd.ExecuteNonQuery()

Write-Host "=== 3. Backfilling initial purchase records for existing StockInvestments ===" -ForegroundColor Cyan
$cmd.CommandText = @"
INSERT INTO StockPurchases (UserId, StockInvestmentId, StockName, Symbol, Quantity, PurchasePrice, TotalAmount, PurchaseDate, CashAccountId, TransactionId, CreatedAt)
SELECT si.UserId, si.Id, si.StockName, si.Symbol, 
       ISNULL(CAST(si.Quantity AS INT), 1), 
       ISNULL(si.BuyPrice, si.InvestmentAmount), 
       si.InvestmentAmount, si.InvestmentDate, si.CashAccountId, si.FundingTransactionId, si.CreatedAt
FROM StockInvestments si
WHERE NOT EXISTS (SELECT 1 FROM StockPurchases sp WHERE sp.StockInvestmentId = si.Id);
"@
$rows = $cmd.ExecuteNonQuery()
Write-Host "Backfilled $rows purchase records." -ForegroundColor Green

$conn.Close()
Write-Host "Migration completed successfully!" -ForegroundColor Green
