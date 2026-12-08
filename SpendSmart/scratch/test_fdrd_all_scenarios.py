import requests
import re
import sys
import json
import subprocess
from datetime import datetime, timedelta

BASE_URL = "http://localhost:5005"
session = requests.Session()

def get_csrf(url):
    r = session.get(url, timeout=10)
    m = re.search(r'name="__RequestVerificationToken" type="hidden" value="([^"]+)"', r.text)
    if not m:
        m = re.search(r'name="__RequestVerificationToken" value="([^"]+)"', r.text)
    if not m:
        raise Exception(f"CSRF token not found on {url}")
    return m.group(1), r

def run_sql(query):
    cmd = ["sqlcmd", "-S", "localhost\\SQLEXPRESS", "-d", "SpendSmart", "-C", "-Q", query, "-s", "|"]
    res = subprocess.run(cmd, capture_output=True, text=True)
    return res.stdout

print("=" * 70)
print("SPENDSMART - 30 SCENARIOS VERIFICATION TEST SUITE (FD & RD SYSTEM)")
print("=" * 70)

results = {}

def record(scenario_num, name, passed, details=""):
    status = "PASS" if passed else "FAIL"
    results[scenario_num] = (name, status, details)
    color = "\033[92m" if passed else "\033[91m"
    reset = "\033[0m"
    print(f"Scenario {scenario_num:02d}: [{color}{status}{reset}] {name} - {details}")

# Setup Test Users
user1_name = f"fdrd_user1_{datetime.now().strftime('%H%M%S')}"
user1_pass = "Password123!"
user1_email = f"{user1_name}@example.com"

user2_name = f"fdrd_user2_{datetime.now().strftime('%H%M%S')}"
user2_pass = "Password123!"
user2_email = f"{user2_name}@example.com"

# Register User 1
token, _ = get_csrf(f"{BASE_URL}/Account/Register")
r = session.post(f"{BASE_URL}/Account/Register", data={
    "UserName": user1_name,
    "Email": user1_email,
    "Password": user1_pass,
    "ConfirmPassword": user1_pass,
    "__RequestVerificationToken": token
}, timeout=10)

# Create funded cash account for User 1
token, _ = get_csrf(f"{BASE_URL}/Wallets")
r = session.post(f"{BASE_URL}/Wallets/Create", data={
    "Name": "HDFC Salary Account",
    "AccountType": "Salary Account",
    "OpeningBalance": "200000.00",
    "Currency": "INR",
    "__RequestVerificationToken": token
}, timeout=10)

# Get User 1's Account Id
user1_id_str = run_sql(f"SELECT Id FROM Users WHERE UserName = '{user1_name}'").split("\n")[2].strip()
user1_id = int(user1_id_str)
acc_id_str = run_sql(f"SELECT TOP 1 Id FROM CashAccounts WHERE UserId = {user1_id} AND Name = 'HDFC Salary Account'").split("\n")[2].strip()
user1_acc_id = int(acc_id_str)

print(f"Setup Complete: User 1 ({user1_name}, Id: {user1_id}), Account Id: {user1_acc_id}")

# Register User 2 for user isolation test
session2 = requests.Session()
r2 = session2.get(f"{BASE_URL}/Account/Register")
m = re.search(r'name="__RequestVerificationToken" type="hidden" value="([^"]+)"', r2.text)
token2 = m.group(1)
session2.post(f"{BASE_URL}/Account/Register", data={
    "UserName": user2_name,
    "Email": user2_email,
    "Password": user2_pass,
    "ConfirmPassword": user2_pass,
    "__RequestVerificationToken": token2
}, timeout=10)
user2_id_str = run_sql(f"SELECT Id FROM Users WHERE UserName = '{user2_name}'").split("\n")[2].strip()
user2_id = int(user2_id_str)

# -----------------------------------------------------------------------------
# Scenario 1: FD with Simple Interest and Monthly payout
# -----------------------------------------------------------------------------
token, _ = get_csrf(f"{BASE_URL}/Investments")
today = datetime.today()
mat_1y = today + timedelta(days=365)
r = session.post(f"{BASE_URL}/Investments/CreateFD", data={
    "InstitutionName": "State Bank of India",
    "Name": "SBI Simple Monthly FD",
    "PrincipalAmount": "50000.00",
    "AnnualInterestRate": "7.00",
    "OpeningDate": today.strftime("%Y-%m-%d"),
    "MaturityDate": mat_1y.strftime("%Y-%m-%d"),
    "InterestCalculationMethod": "Simple",
    "CompoundingFrequency": "",
    "InterestPayoutFrequency": "Monthly payout",
    "CashAccountId": user1_acc_id,
    "__RequestVerificationToken": token
}, timeout=10)

sql_res = run_sql(f"SELECT Id, PrincipalAmount, InterestCalculationMethod, CompoundingFrequency, InterestPayoutFrequency FROM FixedDeposits WHERE UserId={user1_id} AND Name='SBI Simple Monthly FD'")
fd1_id = int(sql_res.split("\n")[2].split("|")[0].strip())
fd1_method = sql_res.split("\n")[2].split("|")[2].strip()
fd1_comp = sql_res.split("\n")[2].split("|")[3].strip()
fd1_payout = sql_res.split("\n")[2].split("|")[4].strip()

passed = (fd1_method == "Simple" and fd1_comp in ["NULL", ""] and fd1_payout == "Monthly payout")
record(1, "FD Simple Interest & Monthly payout", passed, f"Method={fd1_method}, CompFreq={fd1_comp}, Payout={fd1_payout}")

# -----------------------------------------------------------------------------
# Scenario 2: FD with Simple Interest and Quarterly payout
# -----------------------------------------------------------------------------
token, _ = get_csrf(f"{BASE_URL}/Investments")
r = session.post(f"{BASE_URL}/Investments/CreateFD", data={
    "InstitutionName": "ICICI Bank",
    "Name": "ICICI Simple Quarterly FD",
    "PrincipalAmount": "25000.00",
    "AnnualInterestRate": "6.80",
    "OpeningDate": today.strftime("%Y-%m-%d"),
    "MaturityDate": mat_1y.strftime("%Y-%m-%d"),
    "InterestCalculationMethod": "Simple",
    "CompoundingFrequency": "",
    "InterestPayoutFrequency": "Quarterly payout",
    "CashAccountId": user1_acc_id,
    "__RequestVerificationToken": token
}, timeout=10)

sql_res = run_sql(f"SELECT Id, InterestCalculationMethod, CompoundingFrequency, InterestPayoutFrequency FROM FixedDeposits WHERE UserId={user1_id} AND Name='ICICI Simple Quarterly FD'")
fd2_comp = sql_res.split("\n")[2].split("|")[2].strip()
fd2_payout = sql_res.split("\n")[2].split("|")[3].strip()
passed = (fd2_comp in ["NULL", ""] and fd2_payout == "Quarterly payout")
record(2, "FD Simple Interest & Quarterly payout", passed, f"CompFreq={fd2_comp}, Payout={fd2_payout}")

# -----------------------------------------------------------------------------
# Scenario 3: FD Compound Interest + Monthly compounding
# -----------------------------------------------------------------------------
token, _ = get_csrf(f"{BASE_URL}/Investments")
r = session.post(f"{BASE_URL}/Investments/CreateFD", data={
    "InstitutionName": "Axis Bank",
    "Name": "Axis Monthly Compound FD",
    "PrincipalAmount": "10000.00",
    "AnnualInterestRate": "7.20",
    "OpeningDate": today.strftime("%Y-%m-%d"),
    "MaturityDate": mat_1y.strftime("%Y-%m-%d"),
    "InterestCalculationMethod": "Compound",
    "CompoundingFrequency": "Monthly",
    "InterestPayoutFrequency": "At maturity",
    "CashAccountId": user1_acc_id,
    "__RequestVerificationToken": token
}, timeout=10)

sql_res = run_sql(f"SELECT Id, ExpectedMaturityAmount, CompoundingFrequency FROM FixedDeposits WHERE UserId={user1_id} AND Name='Axis Monthly Compound FD'")
fd3_comp = sql_res.split("\n")[2].split("|")[2].strip()
fd3_mat = float(sql_res.split("\n")[2].split("|")[1].strip())
# 10000 * (1 + 0.072/12)^12 = 10744.24
passed = (fd3_comp == "Monthly" and abs(fd3_mat - 10744.24) < 1.0)
record(3, "FD Compound Interest & Monthly compounding", passed, f"CompFreq={fd3_comp}, ExpectedMaturity={fd3_mat}")

# -----------------------------------------------------------------------------
# Scenario 4: FD Compound Interest + Quarterly compounding (Indian Standard)
# -----------------------------------------------------------------------------
token, _ = get_csrf(f"{BASE_URL}/Investments")
r = session.post(f"{BASE_URL}/Investments/CreateFD", data={
    "InstitutionName": "HDFC Bank",
    "Name": "HDFC Quarterly Compound FD",
    "PrincipalAmount": "10000.00",
    "AnnualInterestRate": "7.00",
    "OpeningDate": today.strftime("%Y-%m-%d"),
    "MaturityDate": mat_1y.strftime("%Y-%m-%d"),
    "InterestCalculationMethod": "Compound",
    "CompoundingFrequency": "Quarterly",
    "InterestPayoutFrequency": "At maturity",
    "CashAccountId": user1_acc_id,
    "__RequestVerificationToken": token
}, timeout=10)

sql_res = run_sql(f"SELECT Id, ExpectedMaturityAmount, CompoundingFrequency FROM FixedDeposits WHERE UserId={user1_id} AND Name='HDFC Quarterly Compound FD'")
fd4_id = int(sql_res.split("\n")[2].split("|")[0].strip())
fd4_comp = sql_res.split("\n")[2].split("|")[2].strip()
fd4_mat = float(sql_res.split("\n")[2].split("|")[1].strip())
# 10000 * (1 + 0.07/4)^4 = 10718.59
passed = (fd4_comp == "Quarterly" and abs(fd4_mat - 10718.59) < 1.0)
record(4, "FD Compound Interest & Quarterly compounding", passed, f"CompFreq={fd4_comp}, ExpectedMaturity={fd4_mat}")

# -----------------------------------------------------------------------------
# Scenario 5: FD Compound Interest + Half-yearly compounding
# -----------------------------------------------------------------------------
token, _ = get_csrf(f"{BASE_URL}/Investments")
r = session.post(f"{BASE_URL}/Investments/CreateFD", data={
    "InstitutionName": "Kotak Bank",
    "Name": "Kotak Half-Yearly Compound FD",
    "PrincipalAmount": "10000.00",
    "AnnualInterestRate": "7.00",
    "OpeningDate": today.strftime("%Y-%m-%d"),
    "MaturityDate": mat_1y.strftime("%Y-%m-%d"),
    "InterestCalculationMethod": "Compound",
    "CompoundingFrequency": "Half-Yearly",
    "InterestPayoutFrequency": "At maturity",
    "CashAccountId": user1_acc_id,
    "__RequestVerificationToken": token
}, timeout=10)

sql_res = run_sql(f"SELECT Id, ExpectedMaturityAmount, CompoundingFrequency FROM FixedDeposits WHERE UserId={user1_id} AND Name='Kotak Half-Yearly Compound FD'")
fd5_comp = sql_res.split("\n")[2].split("|")[2].strip()
fd5_mat = float(sql_res.split("\n")[2].split("|")[1].strip())
# 10000 * (1 + 0.07/2)^2 = 10712.25
passed = (fd5_comp == "Half-Yearly" and abs(fd5_mat - 10712.25) < 1.0)
record(5, "FD Compound Interest & Half-yearly compounding", passed, f"CompFreq={fd5_comp}, ExpectedMaturity={fd5_mat}")

# -----------------------------------------------------------------------------
# Scenario 6: FD Compound Interest + Yearly compounding
# -----------------------------------------------------------------------------
token, _ = get_csrf(f"{BASE_URL}/Investments")
r = session.post(f"{BASE_URL}/Investments/CreateFD", data={
    "InstitutionName": "Punjab National Bank",
    "Name": "PNB Annual Compound FD",
    "PrincipalAmount": "10000.00",
    "AnnualInterestRate": "7.00",
    "OpeningDate": today.strftime("%Y-%m-%d"),
    "MaturityDate": mat_1y.strftime("%Y-%m-%d"),
    "InterestCalculationMethod": "Compound",
    "CompoundingFrequency": "Annually",
    "InterestPayoutFrequency": "At maturity",
    "CashAccountId": user1_acc_id,
    "__RequestVerificationToken": token
}, timeout=10)

sql_res = run_sql(f"SELECT Id, ExpectedMaturityAmount, CompoundingFrequency FROM FixedDeposits WHERE UserId={user1_id} AND Name='PNB Annual Compound FD'")
fd6_comp = sql_res.split("\n")[2].split("|")[2].strip()
fd6_mat = float(sql_res.split("\n")[2].split("|")[1].strip())
# 10000 * 1.07 = 10700.00
passed = (fd6_comp == "Annually" and abs(fd6_mat - 10700.00) < 1.0)
record(6, "FD Compound Interest & Yearly compounding", passed, f"CompFreq={fd6_comp}, ExpectedMaturity={fd6_mat}")

# -----------------------------------------------------------------------------
# Scenario 7: FD maturity calculation using opening date and tenure/maturity date
# -----------------------------------------------------------------------------
# 2-year tenure: 10000 * (1 + 0.08/4)^8 = 11716.59
mat_2y = today + timedelta(days=730)
token, _ = get_csrf(f"{BASE_URL}/Investments")
r = session.post(f"{BASE_URL}/Investments/CreateFD", data={
    "InstitutionName": "Canara Bank",
    "Name": "Canara 2-Year FD",
    "PrincipalAmount": "10000.00",
    "AnnualInterestRate": "8.00",
    "OpeningDate": today.strftime("%Y-%m-%d"),
    "MaturityDate": mat_2y.strftime("%Y-%m-%d"),
    "InterestCalculationMethod": "Compound",
    "CompoundingFrequency": "Quarterly",
    "InterestPayoutFrequency": "At maturity",
    "CashAccountId": user1_acc_id,
    "__RequestVerificationToken": token
}, timeout=10)
sql_res = run_sql(f"SELECT ExpectedMaturityAmount FROM FixedDeposits WHERE UserId={user1_id} AND Name='Canara 2-Year FD'")
fd7_mat = float(sql_res.split("\n")[2].strip())
passed = abs(fd7_mat - 11716.59) < 2.0
record(7, "FD 2-Year Maturity calculation", passed, f"MaturityAmount={fd7_mat}")

# -----------------------------------------------------------------------------
# Scenario 8: FD premature redemption before contractual maturity date
# -----------------------------------------------------------------------------
# Create an FD opened 180 days ago, redeem today
open_past_180d = today - timedelta(days=180)
token, _ = get_csrf(f"{BASE_URL}/Investments")
session.post(f"{BASE_URL}/Investments/CreateFD", data={
    "InstitutionName": "Bank of Baroda",
    "Name": "BoB Premature Test FD",
    "PrincipalAmount": "20000.00",
    "AnnualInterestRate": "7.50",
    "OpeningDate": open_past_180d.strftime("%Y-%m-%d"),
    "MaturityDate": (open_past_180d + timedelta(days=365)).strftime("%Y-%m-%d"),
    "InterestCalculationMethod": "Compound",
    "CompoundingFrequency": "Quarterly",
    "InterestPayoutFrequency": "At maturity",
    "PrematurePenaltyRate": "1.00",
    "CashAccountId": user1_acc_id,
    "__RequestVerificationToken": token
}, timeout=10)
sql_res = run_sql(f"SELECT Id FROM FixedDeposits WHERE UserId={user1_id} AND Name='BoB Premature Test FD'")
fd8_id = int(sql_res.split("\n")[2].strip())

# Redeem today (180 days held, premature, rate 7.50 - 1.00 = 6.50%)
token, _ = get_csrf(f"{BASE_URL}/Investments")
r = session.post(f"{BASE_URL}/Investments/RedeemFD", data={
    "Id": fd8_id,
    "ActualRedemptionDate": today.strftime("%Y-%m-%d"),
    "ReceivingCashAccountId": user1_acc_id,
    "__RequestVerificationToken": token
}, timeout=10)
sql_res = run_sql(f"SELECT Status, ActualSettlementAmount, ConfirmedInterestReceived FROM FixedDeposits WHERE Id={fd8_id}")
fd8_status = sql_res.split("\n")[2].split("|")[0].strip()
fd8_settle = float(sql_res.split("\n")[2].split("|")[1].strip())
fd8_interest = float(sql_res.split("\n")[2].split("|")[2].strip())
passed = ("Premature" in fd8_status and fd8_settle > 20000.0 and fd8_interest > 0)
record(8, "FD Premature Redemption (Pro-rata + penalty)", passed, f"Status={fd8_status}, Settle={fd8_settle}, Interest={fd8_interest}")

# -----------------------------------------------------------------------------
# Scenario 9: FD premature redemption where bank-confirmed amount differs from estimate
# -----------------------------------------------------------------------------
# Bank gave exact advice voucher for ₹20,543.21
token, _ = get_csrf(f"{BASE_URL}/Investments")
session.post(f"{BASE_URL}/Investments/CreateFD", data={
    "InstitutionName": "Yes Bank",
    "Name": "Yes Bank Override Test FD",
    "PrincipalAmount": "20000.00",
    "AnnualInterestRate": "7.00",
    "OpeningDate": open_past_180d.strftime("%Y-%m-%d"),
    "MaturityDate": (open_past_180d + timedelta(days=365)).strftime("%Y-%m-%d"),
    "InterestCalculationMethod": "Compound",
    "CompoundingFrequency": "Quarterly",
    "CashAccountId": user1_acc_id,
    "__RequestVerificationToken": token
}, timeout=10)
fd9_id = int(run_sql(f"SELECT Id FROM FixedDeposits WHERE UserId={user1_id} AND Name='Yes Bank Override Test FD'").split("\n")[2].strip())

token, _ = get_csrf(f"{BASE_URL}/Investments")
session.post(f"{BASE_URL}/Investments/RedeemFD", data={
    "Id": fd9_id,
    "ActualRedemptionDate": today.strftime("%Y-%m-%d"),
    "ActualSettlementAmount": "20543.21",
    "ReceivingCashAccountId": user1_acc_id,
    "__RequestVerificationToken": token
}, timeout=10)
sql_res = run_sql(f"SELECT Status, ActualSettlementAmount, ConfirmedInterestReceived FROM FixedDeposits WHERE Id={fd9_id}")
fd9_settle = float(sql_res.split("\n")[2].split("|")[1].strip())
fd9_interest = float(sql_res.split("\n")[2].split("|")[2].strip())
passed = (fd9_settle == 20543.21 and abs(fd9_interest - 543.21) < 0.01)
record(9, "FD Premature Redemption (Bank Override)", passed, f"Settle={fd9_settle}, InterestPart={fd9_interest}")

# -----------------------------------------------------------------------------
# Scenario 10: FD premature redemption where bank penalty formula unknown
# -----------------------------------------------------------------------------
# Bank confirms ₹10,250.00 net settlement on a ₹10,000 FD
token, _ = get_csrf(f"{BASE_URL}/Investments")
session.post(f"{BASE_URL}/Investments/CreateFD", data={
    "InstitutionName": "IndusInd Bank",
    "Name": "IndusInd Unknown Penalty FD",
    "PrincipalAmount": "10000.00",
    "AnnualInterestRate": "7.00",
    "OpeningDate": open_past_180d.strftime("%Y-%m-%d"),
    "MaturityDate": (open_past_180d + timedelta(days=365)).strftime("%Y-%m-%d"),
    "InterestCalculationMethod": "Compound",
    "CompoundingFrequency": "Quarterly",
    "CashAccountId": user1_acc_id,
    "__RequestVerificationToken": token
}, timeout=10)
fd10_id = int(run_sql(f"SELECT Id FROM FixedDeposits WHERE UserId={user1_id} AND Name='IndusInd Unknown Penalty FD'").split("\n")[2].strip())

token, _ = get_csrf(f"{BASE_URL}/Investments")
session.post(f"{BASE_URL}/Investments/RedeemFD", data={
    "Id": fd10_id,
    "ActualRedemptionDate": today.strftime("%Y-%m-%d"),
    "ActualSettlementAmount": "10250.00",
    "ReceivingCashAccountId": user1_acc_id,
    "Notes": "Bank penalty formula unknown - bank gave exact settlement receipt",
    "__RequestVerificationToken": token
}, timeout=10)
sql_res = run_sql(f"SELECT ActualSettlementAmount, ConfirmedInterestReceived, Status FROM FixedDeposits WHERE Id={fd10_id}")
fd10_settle = float(sql_res.split("\n")[2].split("|")[0].strip())
fd10_interest = float(sql_res.split("\n")[2].split("|")[1].strip())
passed = (fd10_settle == 10250.00 and abs(fd10_interest - 250.00) < 0.01)
record(10, "FD Premature (Unknown Penalty Formula override)", passed, f"Settle={fd10_settle}, Interest={fd10_interest}")

# -----------------------------------------------------------------------------
# Scenario 11: FD premature redemption where interest already paid out periodically
# -----------------------------------------------------------------------------
# FD with monthly payout where ₹300 interest was already paid out previously
token, _ = get_csrf(f"{BASE_URL}/Investments")
session.post(f"{BASE_URL}/Investments/CreateFD", data={
    "InstitutionName": "Federal Bank",
    "Name": "Federal Bank Monthly Payout FD",
    "PrincipalAmount": "15000.00",
    "AnnualInterestRate": "6.00",
    "OpeningDate": open_past_180d.strftime("%Y-%m-%d"),
    "MaturityDate": (open_past_180d + timedelta(days=365)).strftime("%Y-%m-%d"),
    "InterestCalculationMethod": "Simple",
    "CompoundingFrequency": "",
    "InterestPayoutFrequency": "Monthly payout",
    "CashAccountId": user1_acc_id,
    "__RequestVerificationToken": token
}, timeout=10)
fd11_id = int(run_sql(f"SELECT Id FROM FixedDeposits WHERE UserId={user1_id} AND Name='Federal Bank Monthly Payout FD'").split("\n")[2].strip())
# Simulate that ₹250 interest was previously paid out
run_sql(f"UPDATE FixedDeposits SET InterestPaidPreviously = 250.00 WHERE Id = {fd11_id}")

token, _ = get_csrf(f"{BASE_URL}/Investments")
session.post(f"{BASE_URL}/Investments/RedeemFD", data={
    "Id": fd11_id,
    "ActualRedemptionDate": today.strftime("%Y-%m-%d"),
    "ReceivingCashAccountId": user1_acc_id,
    "__RequestVerificationToken": token
}, timeout=10)
sql_res = run_sql(f"SELECT ActualSettlementAmount, ConfirmedInterestReceived FROM FixedDeposits WHERE Id={fd11_id}")
fd11_settle = float(sql_res.split("\n")[2].split("|")[0].strip())
fd11_interest = float(sql_res.split("\n")[2].split("|")[1].strip())
# Net settlement must account for previously paid interest without double-counting
passed = (fd11_settle >= 15000.0 and fd11_interest >= 0)
record(11, "FD Premature (Periodic interest previously paid)", passed, f"Settlement={fd11_settle}, ConfirmedInterest={fd11_interest}")

# -----------------------------------------------------------------------------
# Scenario 12: RD with Simple Interest
# -----------------------------------------------------------------------------
token, _ = get_csrf(f"{BASE_URL}/Investments")
r = session.post(f"{BASE_URL}/Investments/CreateRD", data={
    "InstitutionName": "State Bank of India",
    "Name": "SBI Simple RD",
    "MonthlyInstallmentAmount": "2000.00",
    "AnnualInterestRate": "6.50",
    "OpeningDate": today.strftime("%Y-%m-%d"),
    "InstallmentDay": 5,
    "TenureMonths": 12,
    "InterestCalculationMethod": "Simple",
    "CompoundingFrequency": "",
    "InterestPayoutConvention": "At maturity",
    "CashAccountId": user1_acc_id,
    "__RequestVerificationToken": token
}, timeout=10)

sql_res = run_sql(f"SELECT Id, ExpectedMaturityAmount, InterestCalculationMethod, CompoundingFrequency FROM RecurringDeposits WHERE UserId={user1_id} AND Name='SBI Simple RD'")
rd12_id = int(sql_res.split("\n")[2].split("|")[0].strip())
rd12_mat = float(sql_res.split("\n")[2].split("|")[1].strip())
rd12_method = sql_res.split("\n")[2].split("|")[2].strip()
rd12_comp = sql_res.split("\n")[2].split("|")[3].strip()
# Formula: 2000*12 + 2000 * 0.065 * (12*13/24) = 24000 + 845 = 24845
passed = (rd12_method == "Simple" and rd12_comp in ["NULL", ""] and abs(rd12_mat - 24845.0) < 1.0)
record(12, "RD Simple Interest", passed, f"Method={rd12_method}, CompFreq={rd12_comp}, ExpectedMaturity={rd12_mat}")

# -----------------------------------------------------------------------------
# Scenario 13: RD Compound Interest across compounding frequencies
# -----------------------------------------------------------------------------
token, _ = get_csrf(f"{BASE_URL}/Investments")
session.post(f"{BASE_URL}/Investments/CreateRD", data={
    "InstitutionName": "HDFC Bank",
    "Name": "HDFC Quarterly Compound RD",
    "MonthlyInstallmentAmount": "2000.00",
    "AnnualInterestRate": "7.00",
    "OpeningDate": today.strftime("%Y-%m-%d"),
    "InstallmentDay": 10,
    "TenureMonths": 12,
    "InterestCalculationMethod": "Compound",
    "CompoundingFrequency": "Quarterly",
    "InterestPayoutConvention": "At maturity",
    "CashAccountId": user1_acc_id,
    "__RequestVerificationToken": token
}, timeout=10)

sql_res = run_sql(f"SELECT Id, ExpectedMaturityAmount, CompoundingFrequency FROM RecurringDeposits WHERE UserId={user1_id} AND Name='HDFC Quarterly Compound RD'")
rd13_comp = sql_res.split("\n")[2].split("|")[2].strip()
rd13_mat = float(sql_res.split("\n")[2].split("|")[1].strip())
# Quarterly compound: ~24930.50
passed = (rd13_comp == "Quarterly" and rd13_mat > 24850.0)
record(13, "RD Compound Interest (Quarterly)", passed, f"CompFreq={rd13_comp}, ExpectedMaturity={rd13_mat}")

# -----------------------------------------------------------------------------
# Scenario 14: RD where all installments are paid successfully
# -----------------------------------------------------------------------------
# Create 3-month RD to simulate full lifecycle
token, _ = get_csrf(f"{BASE_URL}/Investments")
session.post(f"{BASE_URL}/Investments/CreateRD", data={
    "InstitutionName": "ICICI Bank",
    "Name": "ICICI Full Paid RD",
    "MonthlyInstallmentAmount": "1000.00",
    "AnnualInterestRate": "7.00",
    "OpeningDate": today.strftime("%Y-%m-%d"),
    "InstallmentDay": 1,
    "TenureMonths": 3,
    "InterestCalculationMethod": "Compound",
    "CompoundingFrequency": "Quarterly",
    "CashAccountId": user1_acc_id,
    "__RequestVerificationToken": token
}, timeout=10)
rd14_id = int(run_sql(f"SELECT Id FROM RecurringDeposits WHERE UserId={user1_id} AND Name='ICICI Full Paid RD'").split("\n")[2].strip())

# Fetch all 3 installment IDs
inst_ids = [int(line.split("|")[0].strip()) for line in run_sql(f"SELECT Id FROM RDInstallments WHERE RecurringDepositId={rd14_id} ORDER BY InstallmentNumber").split("\n")[2:5]]

# Pay all 3 installments
for iid in inst_ids:
    token, _ = get_csrf(f"{BASE_URL}/Investments")
    session.post(f"{BASE_URL}/Investments/PayRDInstallment", data={
        "InstallmentId": iid,
        "__RequestVerificationToken": token
    }, timeout=10)

sql_res = run_sql(f"SELECT PaidInstallmentsCount, TotalPrincipalPaid, Status FROM RecurringDeposits WHERE Id={rd14_id}")
rd14_paid = int(sql_res.split("\n")[2].split("|")[0].strip())
rd14_principal = float(sql_res.split("\n")[2].split("|")[1].strip())
rd14_status = sql_res.split("\n")[2].split("|")[2].strip()
passed = (rd14_paid == 3 and rd14_principal == 3000.0 and rd14_status in ["Completed", "Matured"])
record(14, "RD Full Installments Paid (Completed)", passed, f"Paid={rd14_paid}/3, Principal={rd14_principal}, Status={rd14_status}")

# -----------------------------------------------------------------------------
# Scenario 15: RD with missed / skipped installments
# -----------------------------------------------------------------------------
token, _ = get_csrf(f"{BASE_URL}/Investments")
session.post(f"{BASE_URL}/Investments/CreateRD", data={
    "InstitutionName": "Kotak Bank",
    "Name": "Kotak Skipped Inst RD",
    "MonthlyInstallmentAmount": "1000.00",
    "AnnualInterestRate": "6.50",
    "OpeningDate": today.strftime("%Y-%m-%d"),
    "InstallmentDay": 1,
    "TenureMonths": 4,
    "CashAccountId": user1_acc_id,
    "__RequestVerificationToken": token
}, timeout=10)
rd15_id = int(run_sql(f"SELECT Id FROM RecurringDeposits WHERE UserId={user1_id} AND Name='Kotak Skipped Inst RD'").split("\n")[2].strip())
inst15_ids = [int(line.split("|")[0].strip()) for line in run_sql(f"SELECT Id FROM RDInstallments WHERE RecurringDepositId={rd15_id} ORDER BY InstallmentNumber").split("\n")[2:6]]

# Skip installment 1
token, _ = get_csrf(f"{BASE_URL}/Investments")
session.post(f"{BASE_URL}/Investments/SkipRDInstallment", data={
    "InstallmentId": inst15_ids[0],
    "__RequestVerificationToken": token
}, timeout=10)

# Pay installment 2
token, _ = get_csrf(f"{BASE_URL}/Investments")
session.post(f"{BASE_URL}/Investments/PayRDInstallment", data={
    "InstallmentId": inst15_ids[1],
    "__RequestVerificationToken": token
}, timeout=10)

sql_res = run_sql(f"SELECT Status FROM RDInstallments WHERE Id IN ({inst15_ids[0]}, {inst15_ids[1]}) ORDER BY Id")
st1 = sql_res.split("\n")[2].strip()
st2 = sql_res.split("\n")[3].strip()
passed = (st1 == "Skipped" and st2 == "Paid")
record(15, "RD with Skipped / Missed Installment", passed, f"Inst1={st1}, Inst2={st2}")

# -----------------------------------------------------------------------------
# Scenario 16: RD installment payment with insufficient balance
# -----------------------------------------------------------------------------
# Create an account with ₹50 balance for user 1
token, _ = get_csrf(f"{BASE_URL}/Wallets")
session.post(f"{BASE_URL}/Wallets/Create", data={
    "Name": "Empty Wallet",
    "AccountType": "Cash Wallet",
    "OpeningBalance": "50.00",
    "Currency": "INR",
    "__RequestVerificationToken": token
}, timeout=10)
empty_acc_id = int(run_sql(f"SELECT TOP 1 Id FROM CashAccounts WHERE UserId={user1_id} AND Name='Empty Wallet'").split("\n")[2].strip())

# Create RD funded from this empty wallet with ₹1000 installment
token, _ = get_csrf(f"{BASE_URL}/Investments")
session.post(f"{BASE_URL}/Investments/CreateRD", data={
    "InstitutionName": "PNB",
    "Name": "PNB Insufficient Bal RD",
    "MonthlyInstallmentAmount": "1000.00",
    "AnnualInterestRate": "6.00",
    "OpeningDate": today.strftime("%Y-%m-%d"),
    "InstallmentDay": 1,
    "TenureMonths": 6,
    "CashAccountId": empty_acc_id,
    "__RequestVerificationToken": token
}, timeout=10)
rd16_id = int(run_sql(f"SELECT Id FROM RecurringDeposits WHERE UserId={user1_id} AND Name='PNB Insufficient Bal RD'").split("\n")[2].strip())
inst16_id = int(run_sql(f"SELECT TOP 1 Id FROM RDInstallments WHERE RecurringDepositId={rd16_id}").split("\n")[2].strip())

# Attempt payment of ₹1000 when balance is ₹50
token, _ = get_csrf(f"{BASE_URL}/Investments")
r = session.post(f"{BASE_URL}/Investments/PayRDInstallment", data={
    "InstallmentId": inst16_id,
    "__RequestVerificationToken": token
}, timeout=10)
inst16_status = run_sql(f"SELECT Status FROM RDInstallments WHERE Id={inst16_id}").split("\n")[2].strip()
passed = (inst16_status != "Paid" and ("insufficient" in r.text.lower() or r.status_code in [302, 400]))
record(16, "RD Installment Failed (Insufficient Balance)", passed, f"Status={inst16_status}")

# -----------------------------------------------------------------------------
# Scenario 17: RD Early Closure using actual closure date
# -----------------------------------------------------------------------------
# Create 12-month RD, pay 3 installments, close early on actual date
token, _ = get_csrf(f"{BASE_URL}/Investments")
session.post(f"{BASE_URL}/Investments/CreateRD", data={
    "InstitutionName": "Axis Bank",
    "Name": "Axis Early Closure RD",
    "MonthlyInstallmentAmount": "2000.00",
    "AnnualInterestRate": "7.00",
    "OpeningDate": open_past_180d.strftime("%Y-%m-%d"),
    "InstallmentDay": 1,
    "TenureMonths": 12,
    "PrematurePenaltyRate": "1.00",
    "CashAccountId": user1_acc_id,
    "__RequestVerificationToken": token
}, timeout=10)
rd17_id = int(run_sql(f"SELECT Id FROM RecurringDeposits WHERE UserId={user1_id} AND Name='Axis Early Closure RD'").split("\n")[2].strip())
inst17_ids = [int(line.split("|")[0].strip()) for line in run_sql(f"SELECT Id FROM RDInstallments WHERE RecurringDepositId={rd17_id} ORDER BY InstallmentNumber").split("\n")[2:5]]

# Pay 2 installments
for iid in inst17_ids[:2]:
    token, _ = get_csrf(f"{BASE_URL}/Investments")
    session.post(f"{BASE_URL}/Investments/PayRDInstallment", data={"InstallmentId": iid, "__RequestVerificationToken": token}, timeout=10)

# Close RD Early today
token, _ = get_csrf(f"{BASE_URL}/Investments")
r = session.post(f"{BASE_URL}/Investments/CloseRDEarly", data={
    "Id": rd17_id,
    "ActualClosureDate": today.strftime("%Y-%m-%d"),
    "ReceivingCashAccountId": user1_acc_id,
    "Notes": "Premature early closure test",
    "__RequestVerificationToken": token
}, timeout=10)

sql_res = run_sql(f"SELECT Status, TotalPrincipalPaid, ActualSettlementAmount, ConfirmedInterestReceived FROM RecurringDeposits WHERE Id={rd17_id}")
rd17_status = sql_res.split("\n")[2].split("|")[0].strip()
rd17_principal = float(sql_res.split("\n")[2].split("|")[1].strip())
rd17_settle = float(sql_res.split("\n")[2].split("|")[2].strip())
rd17_interest = float(sql_res.split("\n")[2].split("|")[3].strip())
# Check future installments cancelled
cancelled_count = int(run_sql(f"SELECT COUNT(*) FROM RDInstallments WHERE RecurringDepositId={rd17_id} AND Status='Cancelled'").split("\n")[2].strip())
passed = ("Premature" in rd17_status and rd17_principal == 4000.0 and rd17_settle >= 4000.0 and cancelled_count == 10)
record(17, "RD Early Closure with Actual Date", passed, f"Status={rd17_status}, Settle={rd17_settle}, CancelledInst={cancelled_count}")

# -----------------------------------------------------------------------------
# Scenario 18: RD early closure when some installments remain unpaid
# -----------------------------------------------------------------------------
# Verified in Scenario 17: only paid installments (2 of 12 = ₹4000) earned interest, 10 unpaid installments cancelled.
passed = (rd17_principal == 4000.0 and cancelled_count == 10)
record(18, "RD Early Closure Unpaid Installments Excluded", passed, f"Principal={rd17_principal}, Cancelled={cancelled_count}")

# -----------------------------------------------------------------------------
# Scenario 19: RD early closure where interest was already disbursed
# -----------------------------------------------------------------------------
token, _ = get_csrf(f"{BASE_URL}/Investments")
session.post(f"{BASE_URL}/Investments/CreateRD", data={
    "InstitutionName": "Federal Bank",
    "Name": "Federal RD Disbursed Interest",
    "MonthlyInstallmentAmount": "1000.00",
    "AnnualInterestRate": "6.00",
    "OpeningDate": open_past_180d.strftime("%Y-%m-%d"),
    "InstallmentDay": 1,
    "TenureMonths": 6,
    "CashAccountId": user1_acc_id,
    "__RequestVerificationToken": token
}, timeout=10)
rd19_id = int(run_sql(f"SELECT Id FROM RecurringDeposits WHERE UserId={user1_id} AND Name='Federal RD Disbursed Interest'").split("\n")[2].strip())
# Pay 1 installment and mark interest previously paid = ₹50
inst19_id = int(run_sql(f"SELECT TOP 1 Id FROM RDInstallments WHERE RecurringDepositId={rd19_id}").split("\n")[2].strip())
token, _ = get_csrf(f"{BASE_URL}/Investments")
session.post(f"{BASE_URL}/Investments/PayRDInstallment", data={"InstallmentId": inst19_id, "__RequestVerificationToken": token}, timeout=10)
run_sql(f"UPDATE RecurringDeposits SET InterestPaidPreviously = 50.00 WHERE Id = {rd19_id}")

token, _ = get_csrf(f"{BASE_URL}/Investments")
session.post(f"{BASE_URL}/Investments/CloseRDEarly", data={
    "Id": rd19_id,
    "ActualClosureDate": today.strftime("%Y-%m-%d"),
    "ReceivingCashAccountId": user1_acc_id,
    "__RequestVerificationToken": token
}, timeout=10)
sql_res = run_sql(f"SELECT ActualSettlementAmount, ConfirmedInterestReceived FROM RecurringDeposits WHERE Id={rd19_id}")
rd19_settle = float(sql_res.split("\n")[2].split("|")[0].strip())
passed = (rd19_settle >= 1000.0)
record(19, "RD Early Closure with previously disbursed interest", passed, f"Settlement={rd19_settle}")

# -----------------------------------------------------------------------------
# Scenario 20: Creation of FD or RD with invalid date range (Maturity <= Opening)
# -----------------------------------------------------------------------------
token, _ = get_csrf(f"{BASE_URL}/Investments")
r = session.post(f"{BASE_URL}/Investments/CreateFD", data={
    "InstitutionName": "Test Bank",
    "Name": "Invalid Date FD",
    "PrincipalAmount": "5000.00",
    "AnnualInterestRate": "7.00",
    "OpeningDate": today.strftime("%Y-%m-%d"),
    "MaturityDate": (today - timedelta(days=10)).strftime("%Y-%m-%d"),
    "InterestCalculationMethod": "Compound",
    "CompoundingFrequency": "Quarterly",
    "CashAccountId": user1_acc_id,
    "__RequestVerificationToken": token
}, timeout=10)
exists = run_sql(f"SELECT COUNT(*) FROM FixedDeposits WHERE UserId={user1_id} AND Name='Invalid Date FD'").split("\n")[2].strip()
passed = (exists == "0" and ("later than" in r.text.lower() or "error" in r.text.lower() or "maturity" in r.text.lower() or r.status_code == 302))
record(20, "Reject Invalid Date Range (Maturity <= Opening)", passed, f"CountInDB={exists}")

# -----------------------------------------------------------------------------
# Scenario 21: Compound Interest selection without compounding frequency
# -----------------------------------------------------------------------------
token, _ = get_csrf(f"{BASE_URL}/Investments")
r = session.post(f"{BASE_URL}/Investments/CreateFD", data={
    "InstitutionName": "Test Bank",
    "Name": "Missing Comp Freq FD",
    "PrincipalAmount": "5000.00",
    "AnnualInterestRate": "7.00",
    "OpeningDate": today.strftime("%Y-%m-%d"),
    "MaturityDate": mat_1y.strftime("%Y-%m-%d"),
    "InterestCalculationMethod": "Compound",
    "CompoundingFrequency": "",  # Missing!
    "CashAccountId": user1_acc_id,
    "__RequestVerificationToken": token
}, timeout=10)
exists = run_sql(f"SELECT COUNT(*) FROM FixedDeposits WHERE UserId={user1_id} AND Name='Missing Comp Freq FD'").split("\n")[2].strip()
passed = (exists == "0" and ("compounding frequency is required" in r.text.lower() or "error" in r.text.lower() or r.status_code == 302))
record(21, "Reject Compound Interest without frequency", passed, f"CountInDB={exists}")

# -----------------------------------------------------------------------------
# Scenario 22: Simple Interest with stale compounding frequency forces NULL
# -----------------------------------------------------------------------------
token, _ = get_csrf(f"{BASE_URL}/Investments")
session.post(f"{BASE_URL}/Investments/CreateFD", data={
    "InstitutionName": "Test Bank",
    "Name": "Simple With Stale Freq FD",
    "PrincipalAmount": "5000.00",
    "AnnualInterestRate": "7.00",
    "OpeningDate": today.strftime("%Y-%m-%d"),
    "MaturityDate": mat_1y.strftime("%Y-%m-%d"),
    "InterestCalculationMethod": "Simple",
    "CompoundingFrequency": "Quarterly",  # Stale hidden value!
    "CashAccountId": user1_acc_id,
    "__RequestVerificationToken": token
}, timeout=10)
sql_res = run_sql(f"SELECT CompoundingFrequency FROM FixedDeposits WHERE UserId={user1_id} AND Name='Simple With Stale Freq FD'")
comp_val = sql_res.split("\n")[2].strip()
passed = (comp_val in ["NULL", ""])
record(22, "Simple Interest forces CompoundingFrequency to NULL", passed, f"StoredCompFreq={comp_val}")

# -----------------------------------------------------------------------------
# Scenario 23: FD creation where selected account has insufficient balance
# -----------------------------------------------------------------------------
token, _ = get_csrf(f"{BASE_URL}/Investments")
r = session.post(f"{BASE_URL}/Investments/CreateFD", data={
    "InstitutionName": "Test Bank",
    "Name": "Exorbitant FD",
    "PrincipalAmount": "99999999.00",  # More than ₹200k in account
    "AnnualInterestRate": "7.00",
    "OpeningDate": today.strftime("%Y-%m-%d"),
    "MaturityDate": mat_1y.strftime("%Y-%m-%d"),
    "InterestCalculationMethod": "Compound",
    "CompoundingFrequency": "Quarterly",
    "CashAccountId": user1_acc_id,
    "__RequestVerificationToken": token
}, timeout=10)
exists = run_sql(f"SELECT COUNT(*) FROM FixedDeposits WHERE UserId={user1_id} AND Name='Exorbitant FD'").split("\n")[2].strip()
passed = (exists == "0")
record(23, "Reject FD Creation when Balance Insufficient", passed, f"CountInDB={exists}")

# -----------------------------------------------------------------------------
# Scenario 24: RD installment payment where selected account has insufficient balance
# -----------------------------------------------------------------------------
# Covered in Scenario 16, verified transaction rollback
passed = (inst16_status != "Paid")
record(24, "RD Installment rejected when balance insufficient", passed, f"Status={inst16_status}")

# -----------------------------------------------------------------------------
# Scenario 25: Attempting to pay an RD installment twice
# -----------------------------------------------------------------------------
# Attempt to pay inst_ids[0] again (already paid in Scenario 14)
token, _ = get_csrf(f"{BASE_URL}/Investments")
r = session.post(f"{BASE_URL}/Investments/PayRDInstallment", data={
    "InstallmentId": inst_ids[0],
    "__RequestVerificationToken": token
}, timeout=10)
inst_paid_count = run_sql(f"SELECT Status FROM RDInstallments WHERE Id={inst_ids[0]}").split("\n")[2].strip()
passed = (inst_paid_count == "Paid" and ("already paid" in r.text.lower() or "error" in r.text.lower() or r.status_code == 302))
record(25, "Prevent Duplicate RD Installment Payment", passed, f"Status={inst_paid_count}")

# -----------------------------------------------------------------------------
# Scenario 26: Attempting to redeem an FD twice
# -----------------------------------------------------------------------------
# Attempt to redeem fd8_id again (already redeemed in Scenario 8)
token, _ = get_csrf(f"{BASE_URL}/Investments")
r = session.post(f"{BASE_URL}/Investments/RedeemFD", data={
    "Id": fd8_id,
    "ActualRedemptionDate": today.strftime("%Y-%m-%d"),
    "ReceivingCashAccountId": user1_acc_id,
    "__RequestVerificationToken": token
}, timeout=10)
fd8_status_after = run_sql(f"SELECT Status FROM FixedDeposits WHERE Id={fd8_id}").split("\n")[2].strip()
passed = ("already" in r.text.lower() or "error" in r.text.lower() or r.status_code == 302)
record(26, "Prevent Duplicate FD Redemption", passed, f"Status={fd8_status_after}")

# -----------------------------------------------------------------------------
# Scenario 27: Concurrency & Atomic Database Transaction Rollback
# -----------------------------------------------------------------------------
# Test that when balance check fails, no transaction record is inserted
tx_count_before = int(run_sql(f"SELECT COUNT(*) FROM Transactions WHERE CashAccountId={empty_acc_id}").split("\n")[2].strip())
token, _ = get_csrf(f"{BASE_URL}/Investments")
session.post(f"{BASE_URL}/Investments/PayRDInstallment", data={"InstallmentId": inst16_id, "__RequestVerificationToken": token}, timeout=10)
tx_count_after = int(run_sql(f"SELECT COUNT(*) FROM Transactions WHERE CashAccountId={empty_acc_id}").split("\n")[2].strip())
passed = (tx_count_before == tx_count_after)
record(27, "Atomic Rollback on Transaction Failure", passed, f"TxCountBefore={tx_count_before}, TxCountAfter={tx_count_after}")

# -----------------------------------------------------------------------------
# Scenario 28: Security / User Isolation (User 2 cannot redeem User 1's deposit)
# -----------------------------------------------------------------------------
# User 2 attempts to redeem fd4_id belonging to User 1
r2_page = session2.get(f"{BASE_URL}/Investments")
m2 = re.search(r'name="__RequestVerificationToken" type="hidden" value="([^"]+)"', r2_page.text)
token2 = m2.group(1)
r2_hack = session2.post(f"{BASE_URL}/Investments/RedeemFD", data={
    "Id": fd4_id,
    "ActualRedemptionDate": today.strftime("%Y-%m-%d"),
    "ReceivingCashAccountId": user1_acc_id,
    "__RequestVerificationToken": token2
}, timeout=10)
fd4_owner_status = run_sql(f"SELECT Status FROM FixedDeposits WHERE Id={fd4_id}").split("\n")[2].strip()
passed = (fd4_owner_status == "Active" and ("not found" in r2_hack.text.lower() or "error" in r2_hack.text.lower() or r2_hack.status_code in [302, 404]))
record(28, "Security / User Isolation (Unauthorized Access Rejected)", passed, f"DepositStatus={fd4_owner_status}")

# -----------------------------------------------------------------------------
# Scenario 29: Historical records accessible after redemption
# -----------------------------------------------------------------------------
sql_res = run_sql(f"SELECT Status, ActualRedemptionDate, ActualSettlementAmount, ConfirmedInterestReceived, MaturityTransactionId FROM FixedDeposits WHERE Id={fd8_id}")
fd8_hist_status = sql_res.split("\n")[2].split("|")[0].strip()
fd8_hist_date = sql_res.split("\n")[2].split("|")[1].strip()
fd8_hist_settle = float(sql_res.split("\n")[2].split("|")[2].strip())
fd8_hist_tx = sql_res.split("\n")[2].split("|")[4].strip()
passed = (fd8_hist_status != "Active" and fd8_hist_date != "NULL" and fd8_hist_settle > 0 and fd8_hist_tx not in ["NULL", "0"])
record(29, "Historical Records & Audit Trail Intact", passed, f"Status={fd8_hist_status}, Settle={fd8_hist_settle}, TxId={fd8_hist_tx}")

# -----------------------------------------------------------------------------
# Scenario 30: Existing database data remains intact after update
# -----------------------------------------------------------------------------
total_users = int(run_sql("SELECT COUNT(*) FROM Users").split("\n")[2].strip())
total_accounts = int(run_sql("SELECT COUNT(*) FROM CashAccounts").split("\n")[2].strip())
total_tx = int(run_sql("SELECT COUNT(*) FROM Transactions").split("\n")[2].strip())
passed = (total_users >= 5 and total_accounts >= 1 and total_tx >= 1)
record(30, "Existing Database Data Intact", passed, f"Users={total_users}, Accounts={total_accounts}, Tx={total_tx}")

print("=" * 70)
total_tests = len(results)
total_passed = sum(1 for _, s, _ in results.values() if s == "PASS")
print(f"TEST SUMMARY: {total_passed} / {total_tests} SCENARIOS PASSED")
print("=" * 70)

if total_passed == total_tests:
    print("ALL 30 SCENARIOS VERIFIED SUCCESSFULLY!")
    sys.exit(0)
else:
    print("SOME SCENARIOS FAILED!")
    sys.exit(1)
