$connectionString = "Server=localhost\SQLEXPRESS;Database=SpendSmart;Trusted_Connection=True;TrustServerCertificate=True;"
$conn = New-Object System.Data.SqlClient.SqlConnection($connectionString)
$conn.Open()

Write-Host "=== 1. Checking / Adding Columns to FixedDeposits ==="
$cmd = $conn.CreateCommand()
$cmd.CommandText = @"
IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'FixedDeposits' AND COLUMN_NAME = 'InterestCalculationMethod')
BEGIN
    ALTER TABLE FixedDeposits ADD InterestCalculationMethod NVARCHAR(30) NOT NULL CONSTRAINT DF_FixedDeposits_Method DEFAULT 'Compound';
    PRINT 'Added InterestCalculationMethod to FixedDeposits';
END
"@
$cmd.ExecuteNonQuery()

Write-Host "=== 2. Checking / Adding Columns to StockInvestments ==="
$cmd.CommandText = @"
IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'StockInvestments' AND COLUMN_NAME = 'Symbol')
BEGIN
    ALTER TABLE StockInvestments ADD Symbol NVARCHAR(50) NULL;
END

IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'StockInvestments' AND COLUMN_NAME = 'Quantity')
BEGIN
    ALTER TABLE StockInvestments ADD Quantity DECIMAL(18, 4) NULL;
END

IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'StockInvestments' AND COLUMN_NAME = 'BuyPrice')
BEGIN
    ALTER TABLE StockInvestments ADD BuyPrice DECIMAL(18, 2) NULL;
END

IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'StockInvestments' AND COLUMN_NAME = 'RemainingAmount')
BEGIN
    ALTER TABLE StockInvestments ADD RemainingAmount DECIMAL(18, 2) NULL;
END

IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'StockInvestments' AND COLUMN_NAME = 'Status')
BEGIN
    ALTER TABLE StockInvestments ADD Status NVARCHAR(30) NOT NULL CONSTRAINT DF_StockInvestments_Status DEFAULT 'Active';
END
"@
$cmd.ExecuteNonQuery()

# Now backfill in a separate dynamic SQL command
$cmd.CommandText = "EXEC('UPDATE StockInvestments SET RemainingAmount = InvestmentAmount WHERE RemainingAmount IS NULL');"
$cmd.ExecuteNonQuery()

Write-Host "=== 3. Creating StockSales Table ==="
$cmd.CommandText = @"
IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_NAME = 'StockSales')
BEGIN
    CREATE TABLE StockSales (
        Id INT IDENTITY(1,1) PRIMARY KEY,
        UserId INT NOT NULL,
        StockInvestmentId INT NOT NULL,
        StockName NVARCHAR(100) NOT NULL,
        Symbol NVARCHAR(50) NULL,
        QuantitySold DECIMAL(18, 4) NULL,
        SalePrice DECIMAL(18, 2) NULL,
        SaleProceeds DECIMAL(18, 2) NOT NULL,
        CostBasis DECIMAL(18, 2) NOT NULL,
        RealisedGainLoss DECIMAL(18, 2) NOT NULL,
        SaleDate DATETIME2 NOT NULL,
        CashAccountId INT NOT NULL,
        TransactionId INT NULL,
        Notes NVARCHAR(1000) NULL,
        CreatedAt DATETIME2 NOT NULL DEFAULT GETUTCDATE(),
        CONSTRAINT FK_StockSales_Users FOREIGN KEY (UserId) REFERENCES Users(Id) ON DELETE CASCADE,
        CONSTRAINT FK_StockSales_StockInvestments FOREIGN KEY (StockInvestmentId) REFERENCES StockInvestments(Id) ON DELETE NO ACTION,
        CONSTRAINT FK_StockSales_CashAccounts FOREIGN KEY (CashAccountId) REFERENCES CashAccounts(Id) ON DELETE NO ACTION
    );
    PRINT 'Created StockSales table';
END
"@
$cmd.ExecuteNonQuery()

$conn.Close()
Write-Host "=== Database Migration for Investments Completed Successfully! ==="
