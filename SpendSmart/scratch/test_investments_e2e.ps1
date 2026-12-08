$baseUrl = "http://localhost:5005"
$session = New-Object Microsoft.PowerShell.Commands.WebRequestSession

Write-Host "=== TEST 1: Anonymous Access to /Investments (Visitor Mode) ===" -ForegroundColor Cyan
$res = Invoke-WebRequest -Uri "$baseUrl/Investments" -WebSession $session -UseBasicParsing
if ($res.StatusCode -eq 200) {
    Write-Host "  [PASS] /Investments loaded with HTTP 200 OK" -ForegroundColor Green
} else {
    Write-Host "  [FAIL] /Investments status: $($res.StatusCode)" -ForegroundColor Red
}

$html = $res.Content
$mustContain = @(
    "Fixed Deposits (FD)",
    "Recurring Deposits (RD)",
    "Stocks Portfolio",
    "Stock Name & Symbol",
    "Total Purchased",
    "Current Valuation",
    "Realised P/L",
    "Unrealised P/L",
    "Holdings Status",
    "Valuation not updated"
)

foreach ($str in $mustContain) {
    if ($html.Contains($str)) {
        Write-Host "  [PASS] Found '$str'" -ForegroundColor Green
    } else {
        Write-Host "  [FAIL] Missing '$str'" -ForegroundColor Red
    }
}

Write-Host "`n=== TEST 2: User Login & Modals Presence ===" -ForegroundColor Cyan
# Login as paresh
$loginPage = Invoke-WebRequest -Uri "$baseUrl/Account/Login" -WebSession $session -UseBasicParsing
$tokenRegex = 'name="__RequestVerificationToken" type="hidden" value="([^"]+)"'
if ($loginPage.Content -match $tokenRegex) {
    $token = $matches[1]
    $loginData = @{
        "Username" = "paresh"
        "Password" = "Password123!"
        "__RequestVerificationToken" = $token
    }
    
    $loginRes = Invoke-WebRequest -Uri "$baseUrl/Account/Login" -Method Post -Body $loginData -WebSession $session -MaximumRedirection 5 -UseBasicParsing
    Write-Host "  Login attempted, final URL: $($loginRes.BaseResponse.ResponseUri)" -ForegroundColor Yellow
}

# Load authenticated /Investments page
$authRes = Invoke-WebRequest -Uri "$baseUrl/Investments" -WebSession $session -UseBasicParsing
$authHtml = $authRes.Content

$authChecks = @(
    "New Fixed Deposit (FD)",
    "New Recurring Deposit (RD)",
    "Invest in Stock",
    "Interest Calculation Method",
    "Expected Maturity Amount (Manual Override",
    "Quantity of Shares (Optional)",
    "Buy Price Per Share"
)

foreach ($str in $authChecks) {
    if ($authHtml.Contains($str)) {
        Write-Host "  [PASS] Authenticated view contains '$str'" -ForegroundColor Green
    } else {
        Write-Host "  [FAIL] Authenticated view missing '$str'" -ForegroundColor Red
    }
}

Write-Host "`nAll verification checks executed!" -ForegroundColor Cyan
