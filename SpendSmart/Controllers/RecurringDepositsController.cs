using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpendSmart.Data;
using SpendSmart.Infrastructure;
using SpendSmart.Models;
using SpendSmart.Services;

namespace SpendSmart.Controllers;

/// <summary>Recurring deposit actions. Posts keep their old /Investments/... URLs; every action redirects back to the Investments page.</summary>
[Route("Investments/[action]/{id?}")]
public sealed class RecurringDepositsController : InvestmentsControllerBase
{
    public RecurringDepositsController(SpendSmartDbContext db, ILogger<RecurringDepositsController> logger, IBalanceService balance)
        : base(db, logger, balance) { }

    // POST: /Investments/CreateRD
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateRD(CreateRecurringDepositViewModel newRD)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue)
        {
            TempData["Error"] = "Visitors cannot create investments. Please log in first.";
            return RedirectToInvestments();
        }

        var userId = currentUserId.Value;

        if (string.IsNullOrWhiteSpace(newRD.InstitutionName))
            ModelState.AddModelError(nameof(newRD.InstitutionName), "Bank / Financial Institution name is required.");

        if (string.IsNullOrWhiteSpace(newRD.Name))
            ModelState.AddModelError(nameof(newRD.Name), "RD display name is required.");

        if (newRD.MonthlyInstallmentAmount <= 0)
            ModelState.AddModelError(nameof(newRD.MonthlyInstallmentAmount), "Installment amount must be greater than ₹0.00.");

        if (newRD.TotalMonths is < 1 or > 120)
            ModelState.AddModelError(nameof(newRD.TotalMonths), "Tenure must be between 1 and 120 months.");

        if (newRD.InstallmentDay is < 1 or > 31)
            ModelState.AddModelError(nameof(newRD.InstallmentDay), "Installment day must be between 1 and 31.");

        if (newRD.FirstInstallmentDate < newRD.OpeningDate)
            ModelState.AddModelError(nameof(newRD.FirstInstallmentDate), "First installment date cannot precede opening date.");

        // Method and frequency validation
        var cleanMethod = newRD.InterestCalculationMethod?.Trim() ?? "Compound";
        if (string.Equals(cleanMethod, "Compound", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(newRD.CompoundingFrequency))
            {
                ModelState.AddModelError(nameof(newRD.CompoundingFrequency), "Compounding frequency is required when Compound Interest is selected.");
            }
            else
            {
                newRD.CompoundingFrequency = DepositCalculationService.NormalizeCompoundingFrequency("Compound", newRD.CompoundingFrequency);
            }
        }
        else if (string.Equals(cleanMethod, "Simple", StringComparison.OrdinalIgnoreCase))
        {
            newRD.CompoundingFrequency = null;
        }
        else
        {
            ModelState.AddModelError(nameof(newRD.InterestCalculationMethod), "Invalid interest calculation method. Choose Simple or Compound.");
        }

        var cleanPayout = string.IsNullOrWhiteSpace(newRD.InterestPayoutConvention) ? "At maturity" : newRD.InterestPayoutConvention.Trim();

        var account = await _db.CashAccounts
            .SingleOrDefaultAsync(a => a.Id == newRD.CashAccountId && a.UserId == userId && a.IsActive);
        if (account is null)
            ModelState.AddModelError(nameof(newRD.CashAccountId), "Please select a valid cash/bank account.");

        if (!ModelState.IsValid)
        {
            TempData["Error"] = ModelState.Values.SelectMany(v => v.Errors).FirstOrDefault()?.ErrorMessage ?? "Please verify the RD form fields.";
            return RedirectToInvestments();
        }

        var maturityDate = newRD.OpeningDate.AddMonths(newRD.TotalMonths);

        // Authoritative RD calculation
        var estimate = DepositCalculationService.CalculateRdEstimate(
            newRD.MonthlyInstallmentAmount,
            newRD.AnnualInterestRate,
            newRD.TotalMonths,
            cleanMethod,
            newRD.CompoundingFrequency,
            cleanPayout);

        decimal? expectedMaturity = (newRD.ManualMaturityAmount.HasValue && newRD.ManualMaturityAmount.Value > 0)
            ? Math.Round(newRD.ManualMaturityAmount.Value, 2)
            : estimate.EstimatedMaturityAmount;

        var investmentCategory = await GetOrCreateInvestmentCategoryAsync();

        await using var dbTx = await _db.Database.BeginTransactionAsync();
        try
        {
            // 1. Automatically create a linked Recurring Transaction rule
            var recurringRule = new RecurringTransaction
            {
                UserId = userId,
                CategoryId = investmentCategory.Id,
                CashAccountId = account!.Id,
                Name = $"RD: {newRD.Name.Trim()} ({newRD.InstitutionName.Trim()})",
                Amount = newRD.MonthlyInstallmentAmount,
                Frequency = "Monthly",
                NextDueDate = newRD.FirstInstallmentDate,
                IsActive = true
            };
            _db.RecurringTransactions.Add(recurringRule);
            await _db.SaveChangesAsync();

            // 2. Create Recurring Deposit entity
            var rd = new RecurringDeposit
            {
                UserId = userId,
                InstitutionName = newRD.InstitutionName.Trim(),
                Name = newRD.Name.Trim(),
                BankReferenceNumber = newRD.BankReferenceNumber?.Trim(),
                MonthlyInstallmentAmount = newRD.MonthlyInstallmentAmount,
                OpeningDate = newRD.OpeningDate,
                FirstInstallmentDate = newRD.FirstInstallmentDate,
                InstallmentDay = newRD.InstallmentDay,
                MaturityDate = maturityDate,
                AnnualInterestRate = newRD.AnnualInterestRate,
                InterestCalculationMethod = cleanMethod,
                CompoundingFrequency = newRD.CompoundingFrequency,
                InterestPayoutConvention = cleanPayout,
                PrematurePenaltyRate = newRD.PrematurePenaltyRate ?? 1.0m,
                TotalExpectedInstallments = newRD.TotalMonths,
                PaidInstallmentsCount = 0,
                TotalPrincipalPaid = 0m,
                ExpectedMaturityAmount = expectedMaturity,
                CashAccountId = account.Id,
                RecurringTransactionId = recurringRule.Id,
                Status = DepositStatuses.Active,
                Notes = newRD.Notes?.Trim(),
                CreatedAt = DateTime.UtcNow
            };
            _db.RecurringDeposits.Add(rd);
            await _db.SaveChangesAsync();

            // 3. Generate deterministic installment schedule
            var today = DateTime.Today;
            for (int i = 1; i <= newRD.TotalMonths; i++)
            {
                var targetMonthDate = newRD.FirstInstallmentDate.AddMonths(i - 1);
                var daysInMonth = DateTime.DaysInMonth(targetMonthDate.Year, targetMonthDate.Month);
                var actualDay = Math.Min(newRD.InstallmentDay, daysInMonth);
                var dueDate = new DateTime(targetMonthDate.Year, targetMonthDate.Month, actualDay);

                var status = (i == 1 && dueDate <= today) ? InstallmentStatuses.Due : InstallmentStatuses.Scheduled;

                rd.Installments.Add(new RDInstallment
                {
                    InstallmentNumber = i,
                    DueDate = dueDate,
                    Amount = newRD.MonthlyInstallmentAmount,
                    FundingCashAccountId = account.Id,
                    Status = status
                });
            }

            await _db.SaveChangesAsync();
            await dbTx.CommitAsync();

            TempData["Success"] = $"Recurring Deposit '{rd.Name}' created for {rd.TotalExpectedInstallments} months. Method: {cleanMethod}. Linked to Recurring Transactions!";
        }
        catch (Exception ex)
        {
            await dbTx.RollbackAsync();
            _logger.LogError(ex, "Failed to create Recurring Deposit for user {UserId}", userId);
            TempData["Error"] = "Failed to create Recurring Deposit due to a server error.";
        }

        return RedirectToInvestments();
    }

    // POST: /Investments/PayRDInstallment
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> PayRDInstallment(PayRDInstallmentViewModel? model, int? installmentId)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue) return Forbid();

        var userId = currentUserId.Value;
        var targetId = (model != null && model.InstallmentId > 0) ? model.InstallmentId : (installmentId ?? 0);

        var installment = await _db.RDInstallments
            .Include(i => i.RecurringDeposit)
            .ThenInclude(r => r.CashAccount)
            .SingleOrDefaultAsync(i => i.Id == targetId && i.RecurringDeposit.UserId == userId);

        if (installment is null) return NotFound();

        // Duplicate payment prevention
        if (installment.Status == InstallmentStatuses.Paid)
        {
            TempData["Error"] = $"Installment #{installment.InstallmentNumber} has already been paid on {installment.PaidAt:dd MMM yyyy}. Duplicate payment was prevented.";
            return RedirectToInvestments();
        }

        var rd = installment.RecurringDeposit;
        if (rd.Status != DepositStatuses.Active)
        {
            TempData["Error"] = "Cannot pay installment for an inactive, closed, or matured Recurring Deposit.";
            return RedirectToInvestments();
        }

        var accountId = (model?.FundingCashAccountId.HasValue == true && model.FundingCashAccountId.Value > 0)
            ? model.FundingCashAccountId.Value
            : rd.CashAccountId;

        var account = await _db.CashAccounts
            .SingleOrDefaultAsync(a => a.Id == accountId && a.UserId == userId && a.IsActive);
        if (account is null)
        {
            TempData["Error"] = "Please select a valid active cash or bank account.";
            return RedirectToInvestments();
        }

        // Authoritative balance check
        var availableCash = await GetAvailableBalanceAsync(userId, account.Id, account.OpeningBalance);
        if (availableCash < installment.Amount)
        {
            TempData["Error"] = $"Insufficient funds in '{account.Name}'. Available: ₹{availableCash:N2}, Required installment: ₹{installment.Amount:N2}.";
            return RedirectToInvestments();
        }

        var investmentCategory = await GetOrCreateInvestmentCategoryAsync();

        await using var dbTx = await _db.Database.BeginTransactionAsync();
        try
        {
            // 1. Create Transaction for investment contribution
            var tx = new Transaction
            {
                UserId = userId,
                CashAccountId = account.Id,
                CategoryId = investmentCategory.Id,
                Type = "Investment",
                Amount = installment.Amount,
                Description = $"RD Installment #{installment.InstallmentNumber} - {rd.Name}",
                Remarks = $"Monthly RD contribution to {rd.InstitutionName}. Paid from {account.Name}. {model?.Notes?.Trim()}",
                TransactionDate = DateTime.Today
            };
            _db.Transactions.Add(tx);
            await _db.SaveChangesAsync();

            // 2. Update installment state atomically
            installment.Status = InstallmentStatuses.Paid;
            installment.PaidAt = DateTime.UtcNow;
            installment.AmountPaid = installment.Amount;
            installment.FundingCashAccountId = account.Id;
            installment.PaymentTransactionId = tx.Id;
            if (!string.IsNullOrWhiteSpace(model?.Notes)) installment.Notes = model.Notes.Trim();

            // 3. Update RD aggregate principal and paid count
            rd.PaidInstallmentsCount += 1;
            rd.TotalPrincipalPaid += installment.Amount;

            if (rd.PaidInstallmentsCount >= rd.TotalExpectedInstallments)
            {
                rd.Status = DepositStatuses.Completed;
            }

            // 4. Update linked recurring rule NextDueDate
            var nextInstallment = await _db.RDInstallments
                .Where(i => i.RecurringDepositId == rd.Id && i.Status != InstallmentStatuses.Paid && i.Id != installment.Id)
                .OrderBy(i => i.DueDate)
                .FirstOrDefaultAsync();

            if (rd.RecurringTransactionId.HasValue)
            {
                var rule = await _db.RecurringTransactions.FindAsync(rd.RecurringTransactionId.Value);
                if (rule is not null)
                {
                    if (nextInstallment is not null)
                    {
                        rule.NextDueDate = nextInstallment.DueDate;
                    }
                    else
                    {
                        rule.IsActive = false; // All installments paid!
                    }
                }
            }

            // 5. In-app notification alert
            _db.Alerts.Add(new Alert
            {
                UserId = userId,
                Type = "Investment",
                Title = $"RD Installment Paid: {rd.Name}",
                Message = $"₹{installment.Amount:N2} paid for installment #{installment.InstallmentNumber}. Total principal invested: ₹{rd.TotalPrincipalPaid:N2}.",
                CreatedAt = DateTime.UtcNow,
                RelatedTransactionId = tx.Id
            });

            await _db.SaveChangesAsync();
            await dbTx.CommitAsync();

            TempData["Success"] = $"Installment #{installment.InstallmentNumber} of ₹{installment.Amount:N2} paid successfully! Total invested: ₹{rd.TotalPrincipalPaid:N2}.";
        }
        catch (Exception ex)
        {
            await dbTx.RollbackAsync();
            _logger.LogError(ex, "Failed to pay RD installment #{InstallmentId}", targetId);
            TempData["Error"] = "Payment processing failed. No money was debited from your account.";
        }

        return RedirectToInvestments();
    }

    // POST: /Investments/CloseRDEarly
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CloseRDEarly(CloseRecurringDepositViewModel model, int? id)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue) return Forbid();

        var userId = currentUserId.Value;
        var rdId = model.Id > 0 ? model.Id : (id ?? 0);

        var rd = await _db.RecurringDeposits
            .Include(r => r.CashAccount)
            .Include(r => r.Installments)
            .SingleOrDefaultAsync(r => r.Id == rdId && r.UserId == userId);

        if (rd is null) return NotFound();

        // Prevent duplicate closure
        if (rd.Status != DepositStatuses.Active && rd.Status != DepositStatuses.Matured)
        {
            TempData["Error"] = "This Recurring Deposit has already been closed or cancelled.";
            return RedirectToInvestments();
        }

        var closureDate = model.ActualClosureDate == default ? DateTime.Today : model.ActualClosureDate;
        if (closureDate < rd.OpeningDate)
        {
            TempData["Error"] = "Actual closure date cannot precede deposit opening date.";
            return RedirectToInvestments();
        }

        var receivingAccountId = model.ReceivingCashAccountId > 0 ? model.ReceivingCashAccountId : rd.CashAccountId;
        var receivingAccount = await _db.CashAccounts
            .SingleOrDefaultAsync(a => a.Id == receivingAccountId && a.UserId == userId && a.IsActive);
        if (receivingAccount is null)
        {
            TempData["Error"] = "Please select a valid cash/bank account to receive proceeds.";
            return RedirectToInvestments();
        }

        // Only paid installments count
        var paidInstallments = rd.Installments
            .Where(i => i.Status == InstallmentStatuses.Paid)
            .Select(i => (i.AmountPaid ?? i.Amount, i.PaidAt ?? i.DueDate))
            .ToList();

        var result = DepositCalculationService.CalculateRdEarlyClosure(
            paidInstallments,
            rd.TotalExpectedInstallments,
            rd.AnnualInterestRate,
            rd.OpeningDate,
            rd.MaturityDate,
            closureDate,
            rd.InterestCalculationMethod,
            rd.CompoundingFrequency,
            rd.PrematurePenaltyRate,
            rd.InterestPaidPreviously,
            model.ManualPenalty,
            model.ManualTds,
            model.ActualSettlementAmount);

        var investmentCategory = await GetOrCreateInvestmentCategoryAsync();

        await using var dbTx = await _db.Database.BeginTransactionAsync();
        try
        {
            // Credit net settlement proceeds to receiving account
            var settlementTx = new Transaction
            {
                UserId = userId,
                CashAccountId = receivingAccount.Id,
                CategoryId = investmentCategory.Id,
                Type = "Income",
                Amount = result.NetSettlementAmount,
                Description = $"RD Settlement: {rd.Name} ({rd.InstitutionName})",
                Remarks = $"Recurring Deposit closure payout. Principal Returned: ₹{result.ReturnedPrincipal:N2}, Confirmed Interest: ₹{result.ConfirmedInterestReceived:N2}, Penalty: ₹{result.PenaltyAmount:N2}, TDS: ₹{result.TaxDeducted:N2}. {result.Remarks} {model.Notes?.Trim()}",
                TransactionDate = closureDate
            };
            _db.Transactions.Add(settlementTx);
            await _db.SaveChangesAsync();

            rd.Status = result.IsPremature ? DepositStatuses.ClosedPremature : DepositStatuses.Closed;
            rd.ActualClosureDate = closureDate;
            rd.ActualSettlementAmount = result.NetSettlementAmount;
            rd.ConfirmedInterestReceived = result.ConfirmedInterestReceived;
            rd.PenaltyAmount = result.PenaltyAmount;
            rd.TaxDeducted = result.TaxDeducted;
            rd.ReceivingCashAccountId = receivingAccount.Id;
            rd.SettlementTransactionId = settlementTx.Id;

            // Cancel any remaining unpaid future installments
            foreach (var inst in rd.Installments.Where(i => i.Status != InstallmentStatuses.Paid))
            {
                inst.Status = InstallmentStatuses.Cancelled;
            }

            // Deactivate linked recurring transaction rule
            if (rd.RecurringTransactionId.HasValue)
            {
                var rule = await _db.RecurringTransactions.FindAsync(rd.RecurringTransactionId.Value);
                if (rule is not null)
                {
                    rule.IsActive = false;
                }
            }

            await _db.SaveChangesAsync();
            await dbTx.CommitAsync();

            TempData["Success"] = $"RD '{rd.Name}' closed successfully. Net settlement proceeds of ₹{result.NetSettlementAmount:N2} (Principal: ₹{result.ReturnedPrincipal:N2}, Confirmed Interest: ₹{result.ConfirmedInterestReceived:N2}) credited to '{receivingAccount.Name}'.";
        }
        catch (Exception ex)
        {
            await dbTx.RollbackAsync();
            _logger.LogError(ex, "Failed to close RD {RDId}", rdId);
            TempData["Error"] = "Error processing RD early closure settlement.";
        }

        return RedirectToInvestments();
    }

    // POST: /Investments/SkipRDInstallment
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SkipRDInstallment(int installmentId)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue) return Forbid();

        var userId = currentUserId.Value;
        var installment = await _db.RDInstallments
            .Include(i => i.RecurringDeposit)
            .SingleOrDefaultAsync(i => i.Id == installmentId && i.RecurringDeposit.UserId == userId);

        if (installment is null) return NotFound();

        if (installment.Status == InstallmentStatuses.Paid)
        {
            TempData["Error"] = "Cannot skip an already paid installment.";
            return RedirectToInvestments();
        }

        installment.Status = InstallmentStatuses.Skipped;

        // Update linked recurring rule NextDueDate
        var nextInstallment = await _db.RDInstallments
            .Where(i => i.RecurringDepositId == installment.RecurringDepositId && i.Status != InstallmentStatuses.Paid && i.Status != InstallmentStatuses.Skipped && i.Id != installment.Id)
            .OrderBy(i => i.DueDate)
            .FirstOrDefaultAsync();

        if (installment.RecurringDeposit.RecurringTransactionId.HasValue)
        {
            var rule = await _db.RecurringTransactions.FindAsync(installment.RecurringDeposit.RecurringTransactionId.Value);
            if (rule is not null)
            {
                if (nextInstallment is not null)
                    rule.NextDueDate = nextInstallment.DueDate;
                else
                    rule.IsActive = false;
            }
        }

        await _db.SaveChangesAsync();
        TempData["Success"] = $"Installment #{installment.InstallmentNumber} marked as Skipped.";
        return RedirectToInvestments();
    }

    // AJAX API Endpoint: Real-time RD calculation preview
    [HttpPost]
    [IgnoreAntiforgeryToken]
    public IActionResult CalculateRdEstimate([FromBody] RdEstimateApiRequest req)
    {
        if (req is null) return BadRequest(new { error = "Invalid request payload." });
        var result = DepositCalculationService.CalculateRdEstimate(
            req.MonthlyInstallment, req.AnnualInterestRate, req.TotalMonths,
            req.Method, req.CompoundingFrequency, req.PayoutConvention);
        return Json(result);
    }

    // POST: /Investments/EditRD
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> EditRD(EditRecurringDepositViewModel model)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue) return Forbid();

        var userId = currentUserId.Value;

        if (string.IsNullOrWhiteSpace(model.InstitutionName))
            ModelState.AddModelError(nameof(model.InstitutionName), "Bank / Financial Institution name is required.");

        if (string.IsNullOrWhiteSpace(model.Name))
            ModelState.AddModelError(nameof(model.Name), "RD display name is required.");

        if (model.MonthlyInstallmentAmount <= 0)
            ModelState.AddModelError(nameof(model.MonthlyInstallmentAmount), "Installment amount must be greater than ₹0.00.");

        if (model.InstallmentDay is < 1 or > 31)
            ModelState.AddModelError(nameof(model.InstallmentDay), "Installment day must be between 1 and 31.");

        if (model.AnnualInterestRate is < 0 or > 100)
            ModelState.AddModelError(nameof(model.AnnualInterestRate), "Interest rate must be between 0% and 100%.");

        var cleanMethod = model.InterestCalculationMethod?.Trim() ?? "Compound";
        if (string.Equals(cleanMethod, "Compound", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(model.CompoundingFrequency))
            {
                ModelState.AddModelError(nameof(model.CompoundingFrequency), "Compounding frequency is required when Compound Interest is selected.");
            }
            else
            {
                model.CompoundingFrequency = DepositCalculationService.NormalizeCompoundingFrequency("Compound", model.CompoundingFrequency);
            }
        }
        else if (string.Equals(cleanMethod, "Simple", StringComparison.OrdinalIgnoreCase))
        {
            model.CompoundingFrequency = null;
        }

        var cleanPayout = string.IsNullOrWhiteSpace(model.InterestPayoutConvention) ? "At maturity" : model.InterestPayoutConvention.Trim();

        var account = await _db.CashAccounts
            .SingleOrDefaultAsync(a => a.Id == model.CashAccountId && a.UserId == userId && a.IsActive);
        if (account is null)
            ModelState.AddModelError(nameof(model.CashAccountId), "Please select a valid cash/bank account.");

        var rd = await _db.RecurringDeposits
            .Include(r => r.Installments)
            .Include(r => r.CashAccount)
            .SingleOrDefaultAsync(r => r.Id == model.Id && r.UserId == userId);

        if (rd is null) return NotFound();

        if (rd.Status != DepositStatuses.Active)
        {
            TempData["Error"] = "Cannot modify a matured or cancelled Recurring Deposit.";
            return RedirectToInvestments();
        }

        if (!ModelState.IsValid)
        {
            TempData["Error"] = ModelState.Values.SelectMany(v => v.Errors).FirstOrDefault()?.ErrorMessage ?? "Please verify the RD form fields.";
            return RedirectToInvestments();
        }

        await using var dbTx = await _db.Database.BeginTransactionAsync();
        try
        {
            rd.InstitutionName = model.InstitutionName.Trim();
            rd.Name = model.Name.Trim();
            rd.BankReferenceNumber = model.BankReferenceNumber?.Trim();
            rd.InstallmentDay = model.InstallmentDay;
            rd.AnnualInterestRate = model.AnnualInterestRate;
            rd.InterestCalculationMethod = cleanMethod;
            rd.CompoundingFrequency = model.CompoundingFrequency;
            rd.InterestPayoutConvention = cleanPayout;
            rd.PrematurePenaltyRate = model.PrematurePenaltyRate;
            rd.CashAccountId = model.CashAccountId;
            rd.Notes = model.Notes?.Trim();

            if (model.MonthlyInstallmentAmount != rd.MonthlyInstallmentAmount)
            {
                rd.MonthlyInstallmentAmount = model.MonthlyInstallmentAmount;
                foreach (var inst in rd.Installments.Where(i => i.Status != InstallmentStatuses.Paid))
                {
                    inst.Amount = model.MonthlyInstallmentAmount;
                }
            }

            foreach (var inst in rd.Installments.Where(i => i.Status != InstallmentStatuses.Paid))
            {
                var daysInMonth = DateTime.DaysInMonth(inst.DueDate.Year, inst.DueDate.Month);
                var newDay = Math.Min(model.InstallmentDay, daysInMonth);
                inst.DueDate = new DateTime(inst.DueDate.Year, inst.DueDate.Month, newDay);
            }

            if (rd.RecurringTransactionId.HasValue)
            {
                var rule = await _db.RecurringTransactions.FindAsync(rd.RecurringTransactionId.Value);
                if (rule is not null)
                {
                    rule.Name = $"RD: {rd.Name} ({rd.InstitutionName})";
                    rule.Amount = rd.MonthlyInstallmentAmount;
                    rule.CashAccountId = rd.CashAccountId;
                }
            }

            var estimate = DepositCalculationService.CalculateRdEstimate(
                rd.MonthlyInstallmentAmount,
                rd.AnnualInterestRate,
                rd.TotalExpectedInstallments,
                cleanMethod,
                rd.CompoundingFrequency,
                cleanPayout);
            rd.ExpectedMaturityAmount = estimate.EstimatedMaturityAmount;

            await _db.SaveChangesAsync();
            await dbTx.CommitAsync();

            TempData["Success"] = $"Recurring Deposit '{rd.Name}' updated successfully.";
        }
        catch (Exception ex)
        {
            await dbTx.RollbackAsync();
            _logger.LogError(ex, "Failed to update RD {RDId} for user {UserId}", model.Id, userId);
            TempData["Error"] = "Failed to update Recurring Deposit due to a server error.";
        }

        return RedirectToInvestments();
    }

    // POST: /Investments/DeleteRD
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteRD(int id)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue) return Forbid();

        var userId = currentUserId.Value;
        var rd = await _db.RecurringDeposits
            .Include(r => r.Installments)
            .Include(r => r.CashAccount)
            .SingleOrDefaultAsync(r => r.Id == id && r.UserId == userId);

        if (rd is null) return NotFound();

        await using var dbTx = await _db.Database.BeginTransactionAsync();
        try
        {
            var paidTxIds = rd.Installments
                .Where(i => i.PaymentTransactionId.HasValue)
                .Select(i => i.PaymentTransactionId!.Value)
                .ToList();

            if (paidTxIds.Count > 0)
            {
                var paidTxs = await _db.Transactions
                    .Where(t => paidTxIds.Contains(t.Id))
                    .ToListAsync();
                _db.Transactions.RemoveRange(paidTxs);
            }

            if (rd.SettlementTransactionId.HasValue)
            {
                var setTx = await _db.Transactions.FindAsync(rd.SettlementTransactionId.Value);
                if (setTx is not null) _db.Transactions.Remove(setTx);
            }

            if (rd.RecurringTransactionId.HasValue)
            {
                var rule = await _db.RecurringTransactions.FindAsync(rd.RecurringTransactionId.Value);
                if (rule is not null)
                {
                    _db.RecurringTransactions.Remove(rule);
                }
            }

            var alerts = await _db.Alerts
                .Where(a => a.UserId == userId && a.Title.Contains(rd.Name))
                .ToListAsync();
            if (alerts.Count > 0)
            {
                _db.Alerts.RemoveRange(alerts);
            }

            _db.RDInstallments.RemoveRange(rd.Installments);

            var rdName = rd.Name;
            var refunded = rd.TotalPrincipalPaid;
            var accName = rd.CashAccount?.Name ?? "Cash Account";

            _db.RecurringDeposits.Remove(rd);
            await _db.SaveChangesAsync();
            await dbTx.CommitAsync();

            TempData["Success"] = $"Recurring Deposit '{rdName}' deleted. All scheduled installments and recurring rules were removed, and ₹{refunded:N2} in paid contributions was restored to your '{accName}'.";
        }
        catch (Exception ex)
        {
            await dbTx.RollbackAsync();
            _logger.LogError(ex, "Failed to delete Recurring Deposit {RDId} for user {UserId}", id, userId);
            TempData["Error"] = "Failed to delete Recurring Deposit due to a server error.";
        }

        return RedirectToInvestments();
    }
}

public sealed class RdEstimateApiRequest
{
    public decimal MonthlyInstallment { get; set; }
    public decimal? AnnualInterestRate { get; set; }
    public int TotalMonths { get; set; }
    public string? Method { get; set; }
    public string? CompoundingFrequency { get; set; }
    public string? PayoutConvention { get; set; }
}
