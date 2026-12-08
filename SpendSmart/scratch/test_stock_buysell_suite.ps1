$baseUrl = "http://localhost:5005"
$session = New-Object Microsoft.PowerShell.Commands.WebRequestSession

$testUser = "stocktest_" + (Get-Random -Minimum 10000 -Maximum 99999)
$testPass = "Password123!"
$testEmail = "$testUser@example.com"

Write-Host "========================================================" -ForegroundColor Magenta
Write-Host "SpendSmart Stock Buy/Sell Test Suite" -ForegroundColor Magenta
Write-Host "User: $testUser" -ForegroundColor Magenta
Write-Host "========================================================" -ForegroundColor Magenta

# 1. Register User
Write-Host "`n[Step 1] Registering test user..." -ForegroundColor Cyan
$regPage = Invoke-WebRequest -Uri "$baseUrl/Account/Register" -WebSession $session -UseBasicParsing
if (-not ($regPage.Content -match 'name="__RequestVerificationToken" type="hidden" value="([^"]+)"')) {
    throw "CSRF token not found"
}
$token = $matches[1]

$regData = @{
    "UserName" = $testUser
    "Email" = $testEmail
    "Password" = $testPass
    "ConfirmPassword" = $testPass
    "__RequestVerificationToken" = $token
}
$regRes = Invoke-WebRequest -Uri "$baseUrl/Account/Register" -Method Post -Body $regData -WebSession $session -MaximumRedirection 5 -UseBasicParsing
Write-Host "  Registered & Logged in successfully!" -ForegroundColor Green

# 2. Setup Cash Account with ₹50,000 opening balance
$conn = New-Object System.Data.SqlClient.SqlConnection("Server=localhost\SQLEXPRESS;Database=SpendSmart;Trusted_Connection=True;TrustServerCertificate=True;")
$conn.Open()
$cmd = $conn.CreateCommand()
$cmd.CommandText = "SELECT Id FROM Users WHERE UserName = '$testUser'"
$userId = [int]$cmd.ExecuteScalar()

$cmd.CommandText = @"
INSERT INTO CashAccounts (UserId, Name, AccountType, OpeningBalance, IsActive)
VALUES ($userId, 'HDFC Salary Account', 'Savings Bank', 50000.00, 1);
SELECT SCOPE_IDENTITY();
"@
$accountId = [int]$cmd.ExecuteScalar()
Write-Host "  Created Account #$accountId with ₹50,000 opening balance for User #$userId!" -ForegroundColor Green

function Get-Token($content) {
    if ($content -match 'name="__RequestVerificationToken" type="hidden" value="([^"]+)"') {
        return $matches[1]
    }
    return $null
}

function Get-TempDataMsg($content) {
    if ($content -match 'class="alert alert-[^"]*"[^>]*>([\s\S]*?)<\/div>') {
        return ($matches[1] -replace '<[^>]+>', '').Trim()
    }
    return ""
}

# Fetch token
$invPage = Invoke-WebRequest -Uri "$baseUrl/Investments" -WebSession $session -UseBasicParsing
$token = Get-Token $invPage.Content

# ----------------------------------------------------
# Scenario 1: First Stock Purchase (40 shares @ ₹190 = ₹7,600)
# ----------------------------------------------------
Write-Host "`n[Scenario 1] First Purchase: 40 shares @ ₹190 = ₹7,600" -ForegroundColor Cyan
$p1ReqId = [System.Guid]::NewGuid().ToString()
$buy1Data = @{
    "StockName" = "Tata Motors"
    "Symbol" = "TATAMOTORS"
    "BuyPrice" = "190.00"
    "Quantity" = "40"
    "InvestmentAmount" = "7600.00"
    "InvestmentDate" = (Get-Date).ToString("yyyy-MM-dd")
    "CashAccountId" = "$accountId"
    "ClientRequestId" = $p1ReqId
    "__RequestVerificationToken" = $token
}
$buy1Res = Invoke-WebRequest -Uri "$baseUrl/Investments/CreateStock" -Method Post -Body $buy1Data -WebSession $session -MaximumRedirection 5 -UseBasicParsing
$token = Get-Token $buy1Res.Content

$cmd.CommandText = "SELECT Id, StockName, Quantity, BuyPrice, RemainingAmount, InvestmentAmount, Status FROM StockInvestments WHERE UserId = $userId AND StockName = 'Tata Motors'"
$reader = $cmd.ExecuteReader()
$holdingId = 0
if ($reader.Read()) {
    $holdingId = [int]$reader["Id"]
    $qty = [int]$reader["Quantity"]
    $price = [decimal]$reader["BuyPrice"]
    $rem = [decimal]$reader["RemainingAmount"]
    $inv = [decimal]$reader["InvestmentAmount"]
    $status = $reader["Status"].ToString()
    Write-Host ("  Holding: Qty={0}, Price=₹{1}, RemCost=₹{2}, TotalInv=₹{3}, Status={4}" -f $qty, $price, $rem, $inv, $status) -ForegroundColor Green
    if ($qty -ne 40 -or $rem -ne 7600.00 -or $status -ne "Active") {
        throw "Scenario 1 failed: holding attributes mismatch"
    }
} else {
    throw "Scenario 1 failed: holding not found"
}
$reader.Close()

# Check Cash Account balance: 50,000 - 7,600 = 42,400
$cmd.CommandText = "SELECT ISNULL(SUM(Amount), 0) FROM Transactions WHERE UserId = $userId AND CashAccountId = $accountId AND Type = 'Investment'"
$investedTx = [decimal]$cmd.ExecuteScalar()
Write-Host "  Cash Account Invested Outflow: ₹$investedTx (Expected: ₹7600.00)" -ForegroundColor Green
if ($investedTx -ne 7600.00) { throw "Balance check failed in Scenario 1" }
Write-Host "  -> SCENARIO 1 PASSED!" -ForegroundColor Green

# ----------------------------------------------------
# Scenario 2: Repeat Purchase of Same Stock (30 shares @ ₹180 = ₹5,400)
# ----------------------------------------------------
Write-Host "`n[Scenario 2] Second Purchase of Same Stock: 30 shares @ ₹180 = ₹5,400" -ForegroundColor Cyan
Start-Sleep -Seconds 1
$p2ReqId = [System.Guid]::NewGuid().ToString()
$buy2Data = @{
    "StockName" = "Tata Motors"
    "Symbol" = "TATAMOTORS"
    "BuyPrice" = "180.00"
    "Quantity" = "30"
    "InvestmentAmount" = "5400.00"
    "InvestmentDate" = (Get-Date).ToString("yyyy-MM-dd")
    "CashAccountId" = "$accountId"
    "ClientRequestId" = $p2ReqId
    "__RequestVerificationToken" = $token
}
$buy2Res = Invoke-WebRequest -Uri "$baseUrl/Investments/CreateStock" -Method Post -Body $buy2Data -WebSession $session -MaximumRedirection 5 -UseBasicParsing
$token = Get-Token $buy2Res.Content

$cmd.CommandText = "SELECT Quantity, BuyPrice, RemainingAmount, InvestmentAmount, Status FROM StockInvestments WHERE Id = $holdingId"
$reader = $cmd.ExecuteReader()
if ($reader.Read()) {
    $qty = [int]$reader["Quantity"]
    $avgPrice = [decimal]$reader["BuyPrice"]
    $rem = [decimal]$reader["RemainingAmount"]
    $inv = [decimal]$reader["InvestmentAmount"]
    Write-Host ("  Updated Holding: Total Qty={0} (Expected: 70), RemCost=₹{1} (Expected: 13000), AvgPrice=₹{2:N4} (Expected: 185.7143)" -f $qty, $rem, $avgPrice) -ForegroundColor Green
    if ($qty -ne 70 -or $rem -ne 13000.00) { throw "Scenario 2 holding values incorrect" }
}
$reader.Close()

$cmd.CommandText = "SELECT COUNT(*) FROM StockPurchases WHERE StockInvestmentId = $holdingId"
$purchasesCount = [int]$cmd.ExecuteScalar()
Write-Host "  Preserved Purchase Records in History: $purchasesCount (Expected: 2)" -ForegroundColor Green
if ($purchasesCount -ne 2) { throw "Scenario 2 purchases history count incorrect" }
Write-Host "  -> SCENARIO 2 PASSED!" -ForegroundColor Green

# ----------------------------------------------------
# Scenario 3: Validation - Insufficient Balance
# Current balance = 50,000 - 13,000 = ₹37,000. Attempt to buy ₹100,000
# ----------------------------------------------------
Write-Host "`n[Scenario 3] Validation: Insufficient Balance Check" -ForegroundColor Cyan
Start-Sleep -Seconds 1
$buy3Data = @{
    "StockName" = "Reliance"
    "BuyPrice" = "1000.00"
    "Quantity" = "100"
    "InvestmentAmount" = "100000.00"
    "InvestmentDate" = (Get-Date).ToString("yyyy-MM-dd")
    "CashAccountId" = "$accountId"
    "__RequestVerificationToken" = $token
}
$buy3Res = Invoke-WebRequest -Uri "$baseUrl/Investments/CreateStock" -Method Post -Body $buy3Data -WebSession $session -MaximumRedirection 5 -UseBasicParsing
$token = Get-Token $buy3Res.Content
if ($buy3Res.Content -match 'Insufficient balance.*37,000.*required.*00,000') {
    Write-Host "  [PASS] Correct friendly error received: Insufficient balance. Available: 37,000; required: 1,00,000" -ForegroundColor Green
} else {
    Write-Host "  Response snippet: $(Get-TempDataMsg $buy3Res.Content)" -ForegroundColor Yellow
    throw "Scenario 3 failed: exact insufficient balance message not returned"
}
Write-Host "  -> SCENARIO 3 PASSED!" -ForegroundColor Green

# ----------------------------------------------------
# Scenario 4: Validation - Purchase Price <= 0
# ----------------------------------------------------
Write-Host "`n[Scenario 4] Validation: Zero or Negative Price" -ForegroundColor Cyan
$buy4Data = @{
    "StockName" = "Infosys"
    "BuyPrice" = "0"
    "Quantity" = "10"
    "CashAccountId" = "$accountId"
    "__RequestVerificationToken" = $token
}
$buy4Res = Invoke-WebRequest -Uri "$baseUrl/Investments/CreateStock" -Method Post -Body $buy4Data -WebSession $session -MaximumRedirection 5 -UseBasicParsing
$token = Get-Token $buy4Res.Content
if ($buy4Res.Content -match 'Purchase price must be greater than zero\.') {
    Write-Host "  [PASS] Error received: 'Purchase price must be greater than zero.'" -ForegroundColor Green
} else {
    throw "Scenario 4 failed: Purchase price validation message not found"
}
Write-Host "  -> SCENARIO 4 PASSED!" -ForegroundColor Green

# ----------------------------------------------------
# Scenario 5: Validation - Quantity Positive Whole Number
# ----------------------------------------------------
Write-Host "`n[Scenario 5] Validation: Non-positive Quantity" -ForegroundColor Cyan
$buy5Data = @{
    "StockName" = "Infosys"
    "BuyPrice" = "500.00"
    "Quantity" = "0"
    "CashAccountId" = "$accountId"
    "__RequestVerificationToken" = $token
}
$buy5Res = Invoke-WebRequest -Uri "$baseUrl/Investments/CreateStock" -Method Post -Body $buy5Data -WebSession $session -MaximumRedirection 5 -UseBasicParsing
$token = Get-Token $buy5Res.Content
if ($buy5Res.Content -match 'Quantity must be a positive whole number\.') {
    Write-Host "  [PASS] Error received: 'Quantity must be a positive whole number.'" -ForegroundColor Green
} else {
    throw "Scenario 5 failed: Quantity validation message not found"
}
Write-Host "  -> SCENARIO 5 PASSED!" -ForegroundColor Green

# ----------------------------------------------------
# Scenario 6: Partial Sale
# Current holding: 70 shares, cost = ₹13,000, avg price = ₹185.7143
# Sell 20 shares @ ₹200 = ₹4,000 sale proceeds
# Cost basis sold = Round(185.7142857 * 20, 2) = ₹3,714.29
# Realised profit = 4,000 - 3,714.29 = ₹285.71
# Remaining shares = 50, remaining cost = 13,000 - 3,714.29 = ₹9,285.71
# ----------------------------------------------------
Write-Host "`n[Scenario 6] Partial Sale: Sell 20 shares @ ₹200 = ₹4,000" -ForegroundColor Cyan
$s1ReqId = [System.Guid]::NewGuid().ToString()
$sell1Data = @{
    "StockInvestmentId" = "$holdingId"
    "StockName" = "Tata Motors"
    "SalePrice" = "200.00"
    "QuantitySold" = "20"
    "SaleDate" = (Get-Date).ToString("yyyy-MM-dd")
    "CashAccountId" = "$accountId"
    "ClientRequestId" = $s1ReqId
    "__RequestVerificationToken" = $token
}
$sell1Res = Invoke-WebRequest -Uri "$baseUrl/Investments/SellStock" -Method Post -Body $sell1Data -WebSession $session -MaximumRedirection 5 -UseBasicParsing
$token = Get-Token $sell1Res.Content

$cmd.CommandText = "SELECT QuantitySold, SalePrice, SaleProceeds, CostBasis, RealisedGainLoss FROM StockSales WHERE StockInvestmentId = $holdingId"
$reader = $cmd.ExecuteReader()
if ($reader.Read()) {
    $qSold = [decimal]$reader["QuantitySold"]
    $sPrice = [decimal]$reader["SalePrice"]
    $proceeds = [decimal]$reader["SaleProceeds"]
    $cbSold = [decimal]$reader["CostBasis"]
    $gl = [decimal]$reader["RealisedGainLoss"]
    Write-Host ("  Sale Record: QtySold={0}, SalePrice=₹{1}, Proceeds=₹{2}, CostBasis=₹{3}, RealisedGL=₹{4}" -f $qSold, $sPrice, $proceeds, $cbSold, $gl) -ForegroundColor Green
    if ($proceeds -ne 4000.00 -or $cbSold -ne 3714.29 -or $gl -ne 285.71) {
        throw "Scenario 6 calculations mismatch in StockSales table"
    }
}
$reader.Close()

$cmd.CommandText = "SELECT Quantity, RemainingAmount, Status FROM StockInvestments WHERE Id = $holdingId"
$reader = $cmd.ExecuteReader()
if ($reader.Read()) {
    $remQty = [int]$reader["Quantity"]
    $remCost = [decimal]$reader["RemainingAmount"]
    $status = $reader["Status"].ToString()
    Write-Host ("  Holding After Partial Sale: RemainingQty={0} (Expected: 50), RemainingCost=₹{1} (Expected: 9285.71), Status={2}" -f $remQty, $remCost, $status) -ForegroundColor Green
    if ($remQty -ne 50 -or $remCost -ne 9285.71 -or $status -ne "Partially Sold") {
        throw "Scenario 6 holding state mismatch"
    }
}
$reader.Close()

# Verify receiving account credited full ₹4,000 as Type='Income'
$cmd.CommandText = "SELECT ISNULL(SUM(Amount), 0) FROM Transactions WHERE UserId = $userId AND CashAccountId = $accountId AND Type = 'Income'"
$saleIncome = [decimal]$cmd.ExecuteScalar()
Write-Host "  Cash Account Credited Proceeds: ₹$saleIncome (Expected: ₹4000.00)" -ForegroundColor Green
if ($saleIncome -ne 4000.00) { throw "Account not credited full sale amount" }
Write-Host "  -> SCENARIO 6 PASSED!" -ForegroundColor Green

# ----------------------------------------------------
# Scenario 7: Validation - Overselling (Requested: 60, Available: 50)
# ----------------------------------------------------
Write-Host "`n[Scenario 7] Validation: Overselling Check (Request 60 when 50 available)" -ForegroundColor Cyan
Start-Sleep -Seconds 1
$sellOverData = @{
    "StockInvestmentId" = "$holdingId"
    "StockName" = "Tata Motors"
    "SalePrice" = "200.00"
    "QuantitySold" = "60"
    "SaleDate" = (Get-Date).ToString("yyyy-MM-dd")
    "CashAccountId" = "$accountId"
    "__RequestVerificationToken" = $token
}
$sellOverRes = Invoke-WebRequest -Uri "$baseUrl/Investments/SellStock" -Method Post -Body $sellOverData -WebSession $session -MaximumRedirection 5 -UseBasicParsing
$token = Get-Token $sellOverRes.Content
if ($sellOverRes.Content -match 'Insufficient shares\. Available: 50; requested: 60\.') {
    Write-Host "  [PASS] Exact error received: 'Insufficient shares. Available: 50; requested: 60.'" -ForegroundColor Green
} else {
    throw "Scenario 7 failed: overselling message not returned"
}
Write-Host "  -> SCENARIO 7 PASSED!" -ForegroundColor Green

# ----------------------------------------------------
# Scenario 8: Validation - Selling price <= 0
# ----------------------------------------------------
Write-Host "`n[Scenario 8] Validation: Selling price <= 0" -ForegroundColor Cyan
$sellZeroData = @{
    "StockInvestmentId" = "$holdingId"
    "StockName" = "Tata Motors"
    "SalePrice" = "0"
    "QuantitySold" = "10"
    "CashAccountId" = "$accountId"
    "__RequestVerificationToken" = $token
}
$sellZeroRes = Invoke-WebRequest -Uri "$baseUrl/Investments/SellStock" -Method Post -Body $sellZeroData -WebSession $session -MaximumRedirection 5 -UseBasicParsing
$token = Get-Token $sellZeroRes.Content
if ($sellZeroRes.Content -match 'Selling price must be greater than zero\.') {
    Write-Host "  [PASS] Error received: 'Selling price must be greater than zero.'" -ForegroundColor Green
} else {
    throw "Scenario 8 failed: Selling price validation not returned"
}
Write-Host "  -> SCENARIO 8 PASSED!" -ForegroundColor Green

# ----------------------------------------------------
# Scenario 9: Duplicate submission rejection
# Re-submitting sale with $s1ReqId
# ----------------------------------------------------
Write-Host "`n[Scenario 9] Duplicate Submission Rejection (ClientRequestId reuse)" -ForegroundColor Cyan
$dupSellData = @{
    "StockInvestmentId" = "$holdingId"
    "StockName" = "Tata Motors"
    "SalePrice" = "200.00"
    "QuantitySold" = "10"
    "SaleDate" = (Get-Date).ToString("yyyy-MM-dd")
    "CashAccountId" = "$accountId"
    "ClientRequestId" = $s1ReqId
    "__RequestVerificationToken" = $token
}
$dupRes = Invoke-WebRequest -Uri "$baseUrl/Investments/SellStock" -Method Post -Body $dupSellData -WebSession $session -MaximumRedirection 5 -UseBasicParsing
$token = Get-Token $dupRes.Content
if ($dupRes.Content -match 'This transaction has already been processed\.') {
    Write-Host "  [PASS] Exact duplicate guard received: 'This transaction has already been processed.'" -ForegroundColor Green
} else {
    throw "Scenario 9 failed: Duplicate submission guard not triggered"
}
Write-Host "  -> SCENARIO 9 PASSED!" -ForegroundColor Green

# ----------------------------------------------------
# Scenario 10: Complete Sale of Remaining Shares (50 shares @ ₹210 = ₹10,500)
# Cost basis sold = remaining cost = ₹9,285.71
# Realised profit = 10,500 - 9,285.71 = ₹1,214.29
# Remaining shares = 0, Remaining cost = ₹0.00
# Status = "Fully Sold"
# ----------------------------------------------------
Write-Host "`n[Scenario 10] Complete Sale: Exit Remaining 50 shares @ ₹210 = ₹10,500" -ForegroundColor Cyan
Start-Sleep -Seconds 1
$s2ReqId = [System.Guid]::NewGuid().ToString()
$sell2Data = @{
    "StockInvestmentId" = "$holdingId"
    "StockName" = "Tata Motors"
    "SalePrice" = "210.00"
    "QuantitySold" = "50"
    "SaleDate" = (Get-Date).ToString("yyyy-MM-dd")
    "CashAccountId" = "$accountId"
    "ClientRequestId" = $s2ReqId
    "__RequestVerificationToken" = $token
}
$sell2Res = Invoke-WebRequest -Uri "$baseUrl/Investments/SellStock" -Method Post -Body $sell2Data -WebSession $session -MaximumRedirection 5 -UseBasicParsing
$token = Get-Token $sell2Res.Content

$cmd.CommandText = "SELECT Quantity, RemainingAmount, Status FROM StockInvestments WHERE Id = $holdingId"
$reader = $cmd.ExecuteReader()
if ($reader.Read()) {
    $finalQty = [int]$reader["Quantity"]
    $finalCost = [decimal]$reader["RemainingAmount"]
    $finalStatus = $reader["Status"].ToString()
    Write-Host ("  Holding After Complete Sale: RemainingQty={0} (Expected: 0), RemainingCost=₹{1} (Expected: 0.00), Status={2}" -f $finalQty, $finalCost, $finalStatus) -ForegroundColor Green
    if ($finalQty -ne 0 -or $finalCost -ne 0.00 -or $finalStatus -ne "Fully Sold") {
        throw "Scenario 10 final holding state mismatch"
    }
}
$reader.Close()

# Check Total Realised Gain/Loss across both sales
$cmd.CommandText = "SELECT SUM(RealisedGainLoss) FROM StockSales WHERE StockInvestmentId = $holdingId"
$totalRealised = [decimal]$cmd.ExecuteScalar()
Write-Host "  Total Realised Gain/Loss Across All Sales: ₹$totalRealised (Expected: ₹1500.00)" -ForegroundColor Green
if ($totalRealised -ne 1500.00) { throw "Total realised profit/loss does not equal ₹1500.00" }

# Check History is fully preserved
$cmd.CommandText = "SELECT COUNT(*) FROM StockPurchases WHERE StockInvestmentId = $holdingId"
$pCount = [int]$cmd.ExecuteScalar()
$cmd.CommandText = "SELECT COUNT(*) FROM StockSales WHERE StockInvestmentId = $holdingId"
$sCount = [int]$cmd.ExecuteScalar()
Write-Host "  Preserved Transaction History: Purchases=$pCount, Sales=$sCount (Expected: 2 and 2)" -ForegroundColor Green
if ($pCount -ne 2 -or $sCount -ne 2) { throw "Transaction history missing records" }

Write-Host "  -> SCENARIO 10 PASSED!" -ForegroundColor Green

# ----------------------------------------------------
# Scenario 11: Cleanup & Holding Deletion
# ----------------------------------------------------
Write-Host "`n[Scenario 11] Delete Stock Holding and Reverse Transactions" -ForegroundColor Cyan
$delData = @{
    "id" = "$holdingId"
    "__RequestVerificationToken" = $token
}
$delRes = Invoke-WebRequest -Uri "$baseUrl/Investments/DeleteStock" -Method Post -Body $delData -WebSession $session -MaximumRedirection 5 -UseBasicParsing
$token = Get-Token $delRes.Content

$cmd.CommandText = "SELECT COUNT(*) FROM StockInvestments WHERE Id = $holdingId"
$cntHolding = [int]$cmd.ExecuteScalar()
$cmd.CommandText = "SELECT COUNT(*) FROM StockPurchases WHERE StockInvestmentId = $holdingId"
$cntPurchases = [int]$cmd.ExecuteScalar()
$cmd.CommandText = "SELECT COUNT(*) FROM StockSales WHERE StockInvestmentId = $holdingId"
$cntSales = [int]$cmd.ExecuteScalar()
Write-Host ("  Holding Count={0}, Purchases Count={1}, Sales Count={2}" -f $cntHolding, $cntPurchases, $cntSales) -ForegroundColor Green
if ($cntHolding -ne 0 -or $cntPurchases -ne 0 -or $cntSales -ne 0) {
    throw "Scenario 11 delete cleanup failed"
}
Write-Host "  -> SCENARIO 11 PASSED!" -ForegroundColor Green

# Clean up test user
$cmd.CommandText = "DELETE FROM CashAccounts WHERE UserId = $userId; DELETE FROM Users WHERE Id = $userId;"
$cmd.ExecuteNonQuery() | Out-Null
$conn.Close()

Write-Host "`n========================================================" -ForegroundColor Magenta
Write-Host "ALL 11 TEST SCENARIOS PASSED WITH 100% SUCCESS!" -ForegroundColor Magenta
Write-Host "========================================================" -ForegroundColor Magenta
