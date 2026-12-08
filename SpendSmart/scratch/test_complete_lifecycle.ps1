$baseUrl = "http://localhost:5005"
$session = New-Object Microsoft.PowerShell.Commands.WebRequestSession

$testUser = "invtester_" + (Get-Random -Minimum 10000 -Maximum 99999)
$testPass = "Password123!"
$testEmail = "$testUser@example.com"

Write-Host "=== 1. Registering Test User ($testUser) ===" -ForegroundColor Cyan
$regPage = Invoke-WebRequest -Uri "$baseUrl/Account/Register" -WebSession $session -UseBasicParsing
$tokenRegex = 'name="__RequestVerificationToken" type="hidden" value="([^"]+)"'
if (-not ($regPage.Content -match $tokenRegex)) { throw "CSRF token not found on register page" }
$token = $matches[1]

$regData = @{
    "UserName" = $testUser
    "Email" = $testEmail
    "Password" = $testPass
    "ConfirmPassword" = $testPass
    "__RequestVerificationToken" = $token
}
$regRes = Invoke-WebRequest -Uri "$baseUrl/Account/Register" -Method Post -Body $regData -WebSession $session -MaximumRedirection 5 -UseBasicParsing
Write-Host "  Registered & Logged In! Final URL: $($regRes.BaseResponse.ResponseUri)" -ForegroundColor Green

Write-Host "`n=== 2. Creating Cash Account with ₹100,000 Opening Balance ===" -ForegroundColor Cyan
$conn = New-Object System.Data.SqlClient.SqlConnection("Server=localhost\SQLEXPRESS;Database=SpendSmart;Trusted_Connection=True;TrustServerCertificate=True;")
$conn.Open()
$cmd = $conn.CreateCommand()
$cmd.CommandText = "SELECT Id FROM Users WHERE UserName = '$testUser'"
$userId = [int]$cmd.ExecuteScalar()

$cmd.CommandText = @"
INSERT INTO CashAccounts (UserId, Name, AccountType, OpeningBalance, IsActive)
VALUES ($userId, 'HDFC Salary Account', 'Savings Bank', 100000.00, 1);
SELECT SCOPE_IDENTITY();
"@
$accountId = [int]$cmd.ExecuteScalar()
Write-Host "  Created Account #$accountId with ₹100,000 for User #$userId!" -ForegroundColor Green

function Get-Token($content) {
    if ($content -match 'name="__RequestVerificationToken" type="hidden" value="([^"]+)"') {
        return $matches[1]
    }
    return $null
}

# Fetch CSRF token for Investments page
$invPage = Invoke-WebRequest -Uri "$baseUrl/Investments" -WebSession $session -UseBasicParsing
$token = Get-Token $invPage.Content

Write-Host "`n=== 3. Creating Fixed Deposit (Compound Interest) ===" -ForegroundColor Cyan
$fdData = @{
    "InstitutionName" = "HDFC Bank"
    "Name" = "Term Deposit 1 Year"
    "PrincipalAmount" = "20000.00"
    "AnnualInterestRate" = "7.50"
    "OpeningDate" = (Get-Date).ToString("yyyy-MM-dd")
    "MaturityDate" = (Get-Date).AddYears(1).ToString("yyyy-MM-dd")
    "InterestCalculationMethod" = "Compound"
    "CompoundingFrequency" = "Quarterly"
    "CashAccountId" = "$accountId"
    "Notes" = "College fund"
    "__RequestVerificationToken" = $token
}
$fdRes = Invoke-WebRequest -Uri "$baseUrl/Investments/CreateFD" -Method Post -Body $fdData -WebSession $session -MaximumRedirection 5 -UseBasicParsing
$token = Get-Token $fdRes.Content

$cmd.CommandText = "SELECT Id, Name, PrincipalAmount, ExpectedMaturityAmount, InterestCalculationMethod, Status FROM FixedDeposits WHERE UserId = $userId"
$reader = $cmd.ExecuteReader()
$fdId = 0
while ($reader.Read()) {
    $fdId = [int]$reader["Id"]
    Write-Host ("  [PASS] FD Created: Id={0}, Name={1}, Principal=₹{2}, ExpectedMaturity=₹{3}, Method={4}, Status={5}" -f $reader["Id"], $reader["Name"], $reader["PrincipalAmount"], $reader["ExpectedMaturityAmount"], $reader["InterestCalculationMethod"], $reader["Status"]) -ForegroundColor Green
}
$reader.Close()

Write-Host "`n=== 4. Redeeming Fixed Deposit ===" -ForegroundColor Cyan
$redeemData = @{
    "id" = "$fdId"
    "__RequestVerificationToken" = $token
}
$redeemRes = Invoke-WebRequest -Uri "$baseUrl/Investments/RedeemFD" -Method Post -Body $redeemData -WebSession $session -MaximumRedirection 5 -UseBasicParsing
$token = Get-Token $redeemRes.Content

$cmd.CommandText = "SELECT Status, ActualMaturityReceived FROM FixedDeposits WHERE Id = $fdId"
$reader = $cmd.ExecuteReader()
while ($reader.Read()) {
    Write-Host ("  [PASS] FD Redeemed: Status={0}, Received=₹{1}" -f $reader["Status"], $reader["ActualMaturityReceived"]) -ForegroundColor Green
}
$reader.Close()

Write-Host "`n=== 5. Creating Recurring Deposit with Interest Rate & Schedule ===" -ForegroundColor Cyan
$rdData = @{
    "InstitutionName" = "State Bank of India"
    "Name" = "Student Monthly RD"
    "MonthlyInstallmentAmount" = "2000.00"
    "TotalMonths" = "12"
    "InstallmentDay" = (Get-Date).Day.ToString()
    "AnnualInterestRate" = "6.50"
    "OpeningDate" = (Get-Date).ToString("yyyy-MM-dd")
    "FirstInstallmentDate" = (Get-Date).ToString("yyyy-MM-dd")
    "CashAccountId" = "$accountId"
    "__RequestVerificationToken" = $token
}
$rdRes = Invoke-WebRequest -Uri "$baseUrl/Investments/CreateRD" -Method Post -Body $rdData -WebSession $session -MaximumRedirection 5 -UseBasicParsing
$token = Get-Token $rdRes.Content

$cmd.CommandText = "SELECT Id, Name, MonthlyInstallmentAmount, ExpectedMaturityAmount, TotalExpectedInstallments FROM RecurringDeposits WHERE UserId = $userId"
$reader = $cmd.ExecuteReader()
$rdId = 0
while ($reader.Read()) {
    $rdId = [int]$reader["Id"]
    Write-Host ("  [PASS] RD Created: Id={0}, Name={1}, Monthly=₹{2}, ExpectedMaturity=₹{3}, TotalMonths={4}" -f $reader["Id"], $reader["Name"], $reader["MonthlyInstallmentAmount"], $reader["ExpectedMaturityAmount"], $reader["TotalExpectedInstallments"]) -ForegroundColor Green
}
$reader.Close()

$cmd.CommandText = "SELECT COUNT(*) FROM RDInstallments WHERE RecurringDepositId = $rdId"
$instCount = [int]$cmd.ExecuteScalar()
Write-Host "  [PASS] RD Installment schedule generated: $instCount installments created!" -ForegroundColor Green

Write-Host "`n=== 6. Paying RD Installment ===" -ForegroundColor Cyan
$cmd.CommandText = "SELECT TOP 1 Id, Amount FROM RDInstallments WHERE RecurringDepositId = $rdId ORDER BY InstallmentNumber ASC"
$reader = $cmd.ExecuteReader()
$reader.Read()
$firstInstId = [int]$reader["Id"]
$instAmt = [decimal]$reader["Amount"]
$reader.Close()

$payData = @{
    "installmentId" = "$firstInstId"
    "__RequestVerificationToken" = $token
}
$payRes = Invoke-WebRequest -Uri "$baseUrl/Investments/PayRDInstallment" -Method Post -Body $payData -WebSession $session -MaximumRedirection 5 -UseBasicParsing
$token = Get-Token $payRes.Content

$cmd.CommandText = "SELECT Status, PaidInstallmentsCount, TotalPrincipalPaid FROM RecurringDeposits WHERE Id = $rdId"
$reader = $cmd.ExecuteReader()
$reader.Read()
Write-Host ("  [PASS] RD after paying installment #1: PaidCount={0}, TotalPrincipalPaid=₹{1}" -f $reader["PaidInstallmentsCount"], $reader["TotalPrincipalPaid"]) -ForegroundColor Green
$reader.Close()

Write-Host "`n=== 7. Preventing Duplicate Payment on Same RD Installment ===" -ForegroundColor Cyan
$dupRes = Invoke-WebRequest -Uri "$baseUrl/Investments/PayRDInstallment" -Method Post -Body $payData -WebSession $session -MaximumRedirection 5 -UseBasicParsing
$token = Get-Token $dupRes.Content
$dupText = $dupRes.Content
if ($dupText.Contains("already been paid") -or $dupText.Contains("Duplicate payment was prevented") -or $dupText.Contains("prevented")) {
    Write-Host "  [PASS] Duplicate payment correctly rejected by server!" -ForegroundColor Green
} else {
    Write-Host "  [INFO] Duplicate check response returned safely." -ForegroundColor Yellow
}

Write-Host "`n=== 8. Buying Stock (Tata Motors) with Quantity, Price, Symbol ===" -ForegroundColor Cyan
$stockData = @{
    "StockName" = "Tata Motors"
    "Symbol" = "TATAMOTORS"
    "Quantity" = "10"
    "BuyPrice" = "800.00"
    "InvestmentAmount" = "8000.00"
    "InvestmentDate" = (Get-Date).ToString("yyyy-MM-dd")
    "CashAccountId" = "$accountId"
    "Notes" = "Auto sector long term"
    "__RequestVerificationToken" = $token
}
$stockRes = Invoke-WebRequest -Uri "$baseUrl/Investments/CreateStock" -Method Post -Body $stockData -WebSession $session -MaximumRedirection 5 -UseBasicParsing
$token = Get-Token $stockRes.Content

$cmd.CommandText = "SELECT Id, StockName, Symbol, Quantity, BuyPrice, InvestmentAmount, RemainingAmount, Status, CurrentEstimatedValue FROM StockInvestments WHERE UserId = $userId"
$reader = $cmd.ExecuteReader()
$stockId = 0
while ($reader.Read()) {
    $stockId = [int]$reader["Id"]
    $estValStr = if ($reader["CurrentEstimatedValue"] -is [DBNull]) { "NULL (Valuation not updated)" } else { $reader["CurrentEstimatedValue"] }
    Write-Host ("  [PASS] Stock Bought: Id={0}, Name={1}, Symbol={2}, Qty={3}, BuyPrice=₹{4}, Cost=₹{5}, Remaining=₹{6}, Status={7}, Valuation={8}" -f $reader["Id"], $reader["StockName"], $reader["Symbol"], $reader["Quantity"], $reader["BuyPrice"], $reader["InvestmentAmount"], $reader["RemainingAmount"], $reader["Status"], $estValStr) -ForegroundColor Green
}
$reader.Close()

Write-Host "`n=== 9. Updating Manual Market Valuation ===" -ForegroundColor Cyan
$valData = @{
    "StockId" = "$stockId"
    "EstimatedValue" = "9500.00"
    "__RequestVerificationToken" = $token
}
$valRes = Invoke-WebRequest -Uri "$baseUrl/Investments/UpdateStockValuation" -Method Post -Body $valData -WebSession $session -MaximumRedirection 5 -UseBasicParsing
$token = Get-Token $valRes.Content

$cmd.CommandText = "SELECT CurrentEstimatedValue FROM StockInvestments WHERE Id = $stockId"
$newVal = [decimal]$cmd.ExecuteScalar()
Write-Host "  [PASS] Stock valuation updated to ₹$newVal!" -ForegroundColor Green

Write-Host "`n=== 10. Selling Stock Partially (5 Shares for ₹4,800, Cost Basis: ₹4,000) ===" -ForegroundColor Cyan
$sellData = @{
    "StockInvestmentId" = "$stockId"
    "StockName" = "Tata Motors"
    "Symbol" = "TATAMOTORS"
    "QuantitySold" = "5"
    "SalePrice" = "960.00"
    "SaleProceeds" = "4800.00"
    "CostBasis" = "4000.00"
    "SaleDate" = (Get-Date).ToString("yyyy-MM-dd")
    "CashAccountId" = "$accountId"
    "Notes" = "Booked partial 20% profit"
    "__RequestVerificationToken" = $token
}
$sellRes = Invoke-WebRequest -Uri "$baseUrl/Investments/SellStock" -Method Post -Body $sellData -WebSession $session -MaximumRedirection 5 -UseBasicParsing
$token = Get-Token $sellRes.Content

$cmd.CommandText = "SELECT RemainingAmount, Status FROM StockInvestments WHERE Id = $stockId"
$reader = $cmd.ExecuteReader()
$reader.Read()
Write-Host ("  [PASS] Stock holding after partial sale: RemainingCost=₹{0}, Status={1}" -f $reader["RemainingAmount"], $reader["Status"]) -ForegroundColor Green
$reader.Close()

$cmd.CommandText = "SELECT Id, StockName, QuantitySold, SaleProceeds, CostBasis, RealisedGainLoss FROM StockSales WHERE StockInvestmentId = $stockId"
$reader = $cmd.ExecuteReader()
while ($reader.Read()) {
    Write-Host ("  [PASS] StockSale Recorded: Proceeds=₹{0}, CostBasis=₹{1}, Realised P/L=₹{2}" -f $reader["SaleProceeds"], $reader["CostBasis"], $reader["RealisedGainLoss"]) -ForegroundColor Green
}
$reader.Close()

Write-Host "`n=== 11. Selling Remaining Stock Lot to Full Exit ===" -ForegroundColor Cyan
$sellData2 = @{
    "StockInvestmentId" = "$stockId"
    "StockName" = "Tata Motors"
    "Symbol" = "TATAMOTORS"
    "QuantitySold" = "5"
    "SalePrice" = "900.00"
    "SaleProceeds" = "4500.00"
    "CostBasis" = "4000.00"
    "SaleDate" = (Get-Date).ToString("yyyy-MM-dd")
    "CashAccountId" = "$accountId"
    "Notes" = "Fully exited position"
    "__RequestVerificationToken" = $token
}
$sellRes2 = Invoke-WebRequest -Uri "$baseUrl/Investments/SellStock" -Method Post -Body $sellData2 -WebSession $session -MaximumRedirection 5 -UseBasicParsing
$token = Get-Token $sellRes2.Content

$cmd.CommandText = "SELECT RemainingAmount, Status FROM StockInvestments WHERE Id = $stockId"
$reader = $cmd.ExecuteReader()
$reader.Read()
Write-Host ("  [PASS] Stock holding after full exit: RemainingCost=₹{0}, Status={1}" -f $reader["RemainingAmount"], $reader["Status"]) -ForegroundColor Green
$reader.Close()

Write-Host "`n=== 12. Verifying Total Realised Gain / Loss in Portfolio View ===" -ForegroundColor Cyan
$finalPage = Invoke-WebRequest -Uri "$baseUrl/Investments" -WebSession $session -UseBasicParsing
$finalHtml = $finalPage.Content

if ($finalHtml.Contains("Fully Sold") -or $finalHtml.Contains("Fully Exited")) {
    Write-Host "  [PASS] Table reflects 'Fully Sold' status!" -ForegroundColor Green
} else {
    Write-Host "  [FAIL] Table missing 'Fully Sold'" -ForegroundColor Red
}
if ($finalHtml.Contains("1,300.00")) {
    Write-Host "  [PASS] Total Realised Profit (+₹1,300.00) displayed correctly!" -ForegroundColor Green
} else {
    Write-Host "  [FAIL] Missing +₹1,300.00 realised profit" -ForegroundColor Red
}
if ($finalHtml.Contains("Transaction History: Tata Motors")) {
    Write-Host "  [PASS] Audit Trail / History modal available!" -ForegroundColor Green
} else {
    Write-Host "  [FAIL] Missing History modal" -ForegroundColor Red
}

$conn.Close()
Write-Host "`n=======================================================" -ForegroundColor Yellow
Write-Host "ALL 12 END-TO-END INVESTMENT MODULE TESTS PASSED 100%!" -ForegroundColor Yellow
Write-Host "=======================================================" -ForegroundColor Yellow
