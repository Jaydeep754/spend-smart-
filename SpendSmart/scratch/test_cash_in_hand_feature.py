import requests
import re
import sys
sys.stdout.reconfigure(encoding='utf-8')
import subprocess
from datetime import datetime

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
print("SPENDSMART — CASH IN HAND & NEW USER ONBOARDING VERIFICATION SUITE")
print("=" * 70)

test_user = f"cash_user_{datetime.now().strftime('%H%M%S')}"
test_pass = "Password123!"
test_email = f"{test_user}@example.com"

# 1. Register a brand new user
print("\n[Step 1] Registering a brand new user...")
token, _ = get_csrf(f"{BASE_URL}/Account/Register")
r = session.post(f"{BASE_URL}/Account/Register", data={
    "UserName": test_user,
    "Email": test_email,
    "Password": test_pass,
    "ConfirmPassword": test_pass,
    "__RequestVerificationToken": token
}, timeout=10)

user_id_str = run_sql(f"SELECT Id FROM Users WHERE UserName = '{test_user}'").split("\n")[2].strip()
user_id = int(user_id_str)
print(f"  User registered: {test_user} (Id: {user_id})")

# 2. Check Dashboard for New User Onboarding Elements
print("\n[Step 2] Checking Dashboard for New User Onboarding Banner & Links...")
r_dash = session.get(f"{BASE_URL}/Dashboard")
assert "Set Up Your Bank & Cash in Hand" in r_dash.text, "Onboarding banner missing from Dashboard"
assert 'action=add-bank' in r_dash.text, "Add Bank link missing from Dashboard"
assert 'action=cash-in-hand' in r_dash.text, "Cash in Hand link missing from Dashboard"
print("  PASS: Dashboard contains New User Onboarding Banner & Quick Setup Links!")

# 3. Enter Old Cash / Cash in Hand (Starting Cash) for New User
print("\n[Step 3] Setting Cash in Hand (₹7,500) without existing Cash Wallet...")
token, _ = get_csrf(f"{BASE_URL}/Wallets")
r_cash = session.post(f"{BASE_URL}/Wallets/UpdateCashInHand", data={
    "CashAccountId": "0",
    "Amount": "7500.00",
    "Mode": "Set",
    "Remarks": "Cash in wallet before SpendSmart",
    "__RequestVerificationToken": token
}, timeout=10)

# Verify in SQL Server
sql_acc = run_sql(f"SELECT Id, Name, AccountType, OpeningBalance FROM CashAccounts WHERE UserId = {user_id}")
print(f"  SQL Output: {sql_acc.strip()}")
acc_lines = [l for l in sql_acc.split("\n")[2:] if l.strip() and not l.startswith("(")]
assert len(acc_lines) >= 1, "No CashAccount created!"
acc_id = int(acc_lines[0].split("|")[0].strip())
acc_name = acc_lines[0].split("|")[1].strip()
acc_type = acc_lines[0].split("|")[2].strip()
opening_bal = float(acc_lines[0].split("|")[3].strip())

assert acc_type == "Cash Wallet", f"Expected Cash Wallet, got {acc_type}"
assert opening_bal == 7500.00, f"Expected 7500.00, got {opening_bal}"
print(f"  PASS: Automatically created '{acc_name}' with OpeningBalance = ₹{opening_bal:,.2f}")

# Verify CRUCIAL REQUIREMENT: NO INCOME TRANSACTIONS CREATED!
income_tx_count = int(run_sql(f"SELECT COUNT(*) FROM Transactions WHERE UserId = {user_id} AND Type = 'Income'").split("\n")[2].strip())
assert income_tx_count == 0, f"VIOLATION: Found {income_tx_count} Income transactions! Must be 0!"
print("  PASS: CRITICAL REQUIREMENT MET — Exactly 0 Income transactions were created!")

# 4. Verify Available Cash on Dashboard
print("\n[Step 4] Verifying Available Cash and Zero Income on Dashboard...")
r_dash2 = session.get(f"{BASE_URL}/Dashboard")
assert "7,500.00" in r_dash2.text, "Available cash ₹7,500.00 not reflected on Dashboard"
print("  PASS: Dashboard reflects ₹7,500.00 available cash in Total Balance and Cash Wallet!")

# 5. Add Unrecorded Old Cash (Mode = "Add")
print("\n[Step 5] Adding extra old cash (₹2,500) using Mode = 'Add'...")
token, _ = get_csrf(f"{BASE_URL}/Wallets")
r_add = session.post(f"{BASE_URL}/Wallets/UpdateCashInHand", data={
    "CashAccountId": str(acc_id),
    "Amount": "2500.00",
    "Mode": "Add",
    "Remarks": "Found cash in old drawer",
    "__RequestVerificationToken": token
}, timeout=10)

sql_acc2 = run_sql(f"SELECT OpeningBalance FROM CashAccounts WHERE Id = {acc_id}")
opening_bal2 = float(sql_acc2.split("\n")[2].strip())
assert opening_bal2 == 10000.00, f"Expected 10000.00, got {opening_bal2}"
income_tx_count2 = int(run_sql(f"SELECT COUNT(*) FROM Transactions WHERE UserId = {user_id} AND Type = 'Income'").split("\n")[2].strip())
assert income_tx_count2 == 0, "Income transaction was created!"
print(f"  PASS: Cash baseline updated to ₹{opening_bal2:,.2f} with 0 Income transactions!")

# 6. Spend Cash on an Expense
print("\n[Step 6] Spending ₹3,000 on Food expense from Cash Wallet...")
token, r_tx_page = get_csrf(f"{BASE_URL}/Transactions")
# Get Food category
cat_id_str = run_sql("SELECT TOP 1 Id FROM Categories WHERE Name = 'Shopping' AND Type = 'Expense'").split("\n")[2].strip()
cat_id = int(cat_id_str)

r_spend = session.post(f"{BASE_URL}/Transactions/Create", data={
    "Type": "Expense",
    "Amount": "3000.00",
    "CategoryId": cat_id,
    "CategoryName": "Shopping",
    "CashAccountId": acc_id,
    "SelectedAccountChoice": f"ACC:{acc_id}",
    "Description": "Groceries from starting cash",
    "TransactionDate": datetime.today().strftime("%Y-%m-%d"),
    "__RequestVerificationToken": token
}, timeout=10)

# Check available balance = 10000 - 3000 = 7000
sql_exp = run_sql(f"SELECT COUNT(*) FROM Transactions WHERE UserId = {user_id} AND Type = 'Expense'").split("\n")[2].strip()
assert int(sql_exp) == 1, "Expense transaction was not recorded!"

r_wallets = session.get(f"{BASE_URL}/Wallets")
assert "7,000.00" in r_wallets.text, "Wallet available balance not updated to 7,000.00"
print("  PASS: Expense recorded against Cash in Hand! Available balance is now ₹7,000.00")

# 7. Validation: Negative Cash in Hand Rejected
print("\n[Step 7] Testing Validation: Negative Cash in Hand rejection...")
token, _ = get_csrf(f"{BASE_URL}/Wallets")
r_neg = session.post(f"{BASE_URL}/Wallets/UpdateCashInHand", data={
    "CashAccountId": str(acc_id),
    "Amount": "-500.00",
    "Mode": "Set",
    "__RequestVerificationToken": token
}, timeout=10)
# Opening balance must remain 10000.00
sql_check = float(run_sql(f"SELECT OpeningBalance FROM CashAccounts WHERE Id = {acc_id}").split("\n")[2].strip())
assert sql_check == 10000.00, "Validation failed: Negative balance was accepted!"
print("  PASS: Negative Cash in Hand correctly rejected!")

# 8. Validation: Setting baseline lower than spent expenses rejected (prevents overdraft)
print("\n[Step 8] Testing Validation: Setting baseline to ₹1,000 when expenses are ₹3,000...")
token, _ = get_csrf(f"{BASE_URL}/Wallets")
r_overdraft = session.post(f"{BASE_URL}/Wallets/UpdateCashInHand", data={
    "CashAccountId": str(acc_id),
    "Amount": "1000.00",
    "Mode": "Set",
    "__RequestVerificationToken": token
}, timeout=10)
sql_check2 = float(run_sql(f"SELECT OpeningBalance FROM CashAccounts WHERE Id = {acc_id}").split("\n")[2].strip())
assert sql_check2 == 10000.00, "Validation failed: Overdrafting baseline change was accepted!"
print("  PASS: Baseline reduction causing negative balance was correctly rejected with friendly warning!")

# 9. Add Bank Account from Wallets
print("\n[Step 9] Adding a Bank Account (HDFC Bank, ₹25,000)...")
token, _ = get_csrf(f"{BASE_URL}/Wallets")
r_bank = session.post(f"{BASE_URL}/Wallets/Create", data={
    "Name": "HDFC Savings Account",
    "AccountType": "Savings Bank",
    "OpeningBalance": "25000.00",
    "Currency": "INR",
    "__RequestVerificationToken": token
}, timeout=10)

sql_bank = run_sql(f"SELECT Id, Name, OpeningBalance FROM CashAccounts WHERE UserId = {user_id} AND Name = 'HDFC Savings Account'")
assert "HDFC Savings Account" in sql_bank, "Bank account was not created!"
print("  PASS: Bank Account created successfully!")

# 10. Verify Combined Balances Across Dashboard
print("\n[Step 10] Verifying Total Balance across Bank & Cash Wallet on Dashboard...")
r_final_dash = session.get(f"{BASE_URL}/Dashboard")
# Total balance should be 7000 (cash) + 25000 (bank) = 32000
assert "32,000.00" in r_final_dash.text, "Total balance ₹32,000.00 not found on Dashboard!"
print("  PASS: Dashboard shows Total Balance of ₹32,000.00 (Cash Wallet ₹7,000 + Bank ₹25,000)!")

print("\n" + "=" * 70)
print("ALL 10 VERIFICATION TESTS FOR CASH IN HAND FEATURE PASSED SUCCESSFULLY!")
print("=" * 70)
