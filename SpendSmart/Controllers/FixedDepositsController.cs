using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpendSmart.Data;
using SpendSmart.Infrastructure;
using SpendSmart.Models;
using SpendSmart.Services;

namespace SpendSmart.Controllers;

/// <summary>Fixed deposit actions. Posts keep their old /Investments/... URLs; every action redirects back to the Investments page.</summary>
[Route("Investments/[action]/{id?}")]
public sealed class FixedDepositsController : InvestmentsControllerBase
{
    public FixedDepositsController(SpendSmartDbContext db, ILogger<FixedDepositsController> logger, IBalanceService balance)
        : base(db, logger, balance) { }

    // POST: /Investments/CreateFD
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateFD(CreateFixedDepositViewModel newFD)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue)
        {
            TempData["Error"] = "Visitors cannot create investments. Please log in first.";
            return RedirectToInvestments();
        }

        var userId = currentUserId.Value;

        if (string.IsNullOrWhiteSpace(newFD.InstitutionName))
            ModelState.AddModelError(nameof(newFD.InstitutionName), "Bank / Financial Institution name is required.");

        if (string.IsNullOrWhiteSpace(newFD.Name))
            ModelState.AddModelError(nameof(newFD.Name), "FD display name is required.");

        if (newFD.PrincipalAmount <= 0)
            ModelState.AddModelError(nameof(newFD.PrincipalAmount), "Principal amount must be greater than ₹0.00.");

        if (newFD.AnnualInterestRate < 0 || newFD.AnnualInterestRate > 100)
            ModelState.AddModelError(nameof(newFD.AnnualInterestRate), "Interest rate must be between 0% and 100%.");

        if (newFD.MaturityDate <= newFD.OpeningDate)
            ModelState.AddModelError(nameof(newFD.MaturityDate), "Maturity date must be later than opening date.");

        // Interest Method and Compounding Frequency Conditional Validation (Section 1 & 12)
        var cleanMethod = newFD.InterestCalculationMethod?.Trim() ?? "Compound";
        if (string.Equals(cleanMethod, "Compound", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(newFD.CompoundingFrequency))
            {
                ModelState.AddModelError(nameof(newFD.CompoundingFrequency), "Compounding frequency is required when Compound Interest is selected.");
            }
            else
            {
                newFD.CompoundingFrequency = DepositCalculationService.NormalizeCompoundingFrequency("Compound", newFD.CompoundingFrequency);
            }
        }
        else if (string.Equals(cleanMethod, "Simple", StringComparison.OrdinalIgnoreCase))
        {
            // Simple Interest: compounding frequency MUST be NULL. Stale values must be cleared.
            newFD.CompoundingFrequency = null;
        }
        else
        {
            ModelState.AddModelError(nameof(newFD.InterestCalculationMethod), "Invalid interest calculation method. Choose Simple or Compound.");
        }

        var cleanPayout = string.IsNullOrWhiteSpace(newFD.InterestPayoutFrequency) ? "At maturity" : newFD.InterestPayoutFrequency.Trim();

        var account = await _db.CashAccounts
            .SingleOrDefaultAsync(a => a.Id == newFD.CashAccountId && a.UserId == userId && a.IsActive);
        if (account is null)
            ModelState.AddModelError(nameof(newFD.CashAccountId), "Please select a valid cash/bank account.");

        if (account is not null)
        {
            // Authoritative cash balance check
            var availableCash = await GetAvailableBalanceAsync(userId, account.Id, account.OpeningBalance);
            if (availableCash < newFD.PrincipalAmount)
            {
                ModelState.AddModelError(nameof(newFD.PrincipalAmount),
                    $"Insufficient funds in '{account.Name}'. Available cash: ₹{availableCash:N2}, required for FD principal: ₹{newFD.PrincipalAmount:N2}.");
            }
        }

        if (!ModelState.IsValid)
        {
            TempData["Error"] = ModelState.Values.SelectMany(v => v.Errors).FirstOrDefault()?.ErrorMessage ?? "Please verify the FD form fields.";
            return RedirectToInvestments();
        }

        // Calculate expected maturity using authoritative service
        var estimate = DepositCalculationService.CalculateFdEstimate(
            newFD.PrincipalAmount,
            newFD.AnnualInterestRate,
            newFD.OpeningDate,
            newFD.MaturityDate,
            cleanMethod,
            newFD.CompoundingFrequency,
            cleanPayout);

        decimal maturityAmount = (newFD.ManualMaturityAmount.HasValue && newFD.ManualMaturityAmount.Value > 0)
            ? Math.Round(newFD.ManualMaturityAmount.Value, 2)
            : estimate.EstimatedMaturityAmount;

        var investmentCategory = await GetOrCreateInvestmentCategoryAsync();

        await using var dbTx = await _db.Database.BeginTransactionAsync();
        try
        {
            // 1. Create Transaction for funding the FD (Type = "Investment", NOT ordinary expense)
            var fundingTx = new Transaction
            {
                UserId = userId,
                CashAccountId = account!.Id,
                CategoryId = investmentCategory.Id,
                Type = "Investment",
                Amount = newFD.PrincipalAmount,
                Description = $"FD Funding: {newFD.Name.Trim()} ({newFD.InstitutionName.Trim()})",
                Remarks = $"Fixed Deposit funding. Method: {cleanMethod}, Compounding: {newFD.CompoundingFrequency ?? "None (Simple)"}, Payout: {cleanPayout}, Tenure: {estimate.TenureYears:N2} years @ {newFD.AnnualInterestRate:N2}% p.a. {newFD.Notes?.Trim()}",
                TransactionDate = newFD.OpeningDate
            };
            _db.Transactions.Add(fundingTx);
            await _db.SaveChangesAsync();

            // 2. Create Fixed Deposit record
            var fd = new FixedDeposit
            {
                UserId = userId,
                InstitutionName = newFD.InstitutionName.Trim(),
                Name = newFD.Name.Trim(),
                BankReferenceNumber = newFD.BankReferenceNumber?.Trim(),
                PrincipalAmount = newFD.PrincipalAmount,
                AnnualInterestRate = newFD.AnnualInterestRate,
                OpeningDate = newFD.OpeningDate,
                MaturityDate = newFD.MaturityDate,
                ExpectedMaturityAmount = maturityAmount,
                InterestCalculationMethod = cleanMethod,
                CompoundingFrequency = newFD.CompoundingFrequency,
                InterestPayoutFrequency = cleanPayout,
                PrematurePenaltyRate = newFD.PrematurePenaltyRate ?? 1.0m,
                CashAccountId = account.Id,
                Status = DepositStatuses.Active,
                Notes = newFD.Notes?.Trim(),
                CreatedAt = DateTime.UtcNow,
                FundingTransactionId = fundingTx.Id
            };
            _db.FixedDeposits.Add(fd);
            await _db.SaveChangesAsync();

            await dbTx.CommitAsync();
            TempData["Success"] = $"Fixed Deposit '{fd.Name}' of ₹{fd.PrincipalAmount:N2} opened successfully. Expected maturity: ₹{fd.ExpectedMaturityAmount:N2}.";
        }
        catch (Exception ex)
        {
            await dbTx.RollbackAsync();
            _logger.LogError(ex, "Failed to open Fixed Deposit for user {UserId}", userId);
            TempData["Error"] = "Failed to create Fixed Deposit due to an unexpected error. No funds were debited.";
        }

        return RedirectToInvestments();
    }

    // POST: /Investments/RedeemFD
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> RedeemFD(RedeemFixedDepositViewModel model, int? id)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue) return Forbid();

        var userId = currentUserId.Value;
        var fdId = model.Id > 0 ? model.Id : (id ?? 0);

        var fd = await _db.FixedDeposits
            .Include(f => f.CashAccount)
            .SingleOrDefaultAsync(f => f.Id == fdId && f.UserId == userId);

        if (fd is null) return NotFound();

        // Prevent duplicate redemption / settlement
        if (fd.Status != DepositStatuses.Active)
        {
            TempData["Error"] = "This Fixed Deposit has already been redeemed or closed.";
            return RedirectToInvestments();
        }

        var redemptionDate = model.ActualRedemptionDate == default ? DateTime.Today : model.ActualRedemptionDate;
        if (redemptionDate < fd.OpeningDate)
        {
            TempData["Error"] = "Actual redemption date cannot precede deposit opening date.";
            return RedirectToInvestments();
        }

        var receivingAccountId = model.ReceivingCashAccountId > 0 ? model.ReceivingCashAccountId : fd.CashAccountId;
        var receivingAccount = await _db.CashAccounts
            .SingleOrDefaultAsync(a => a.Id == receivingAccountId && a.UserId == userId && a.IsActive);
        if (receivingAccount is null)
        {
            TempData["Error"] = "Please select a valid cash/bank account to receive proceeds.";
            return RedirectToInvestments();
        }

        // Calculate settlement via DepositCalculationService
        var result = DepositCalculationService.CalculateFdPrematureRedemption(
            fd.PrincipalAmount,
            fd.AnnualInterestRate,
            fd.OpeningDate,
            fd.MaturityDate,
            redemptionDate,
            fd.InterestCalculationMethod,
            fd.CompoundingFrequency,
            fd.InterestPayoutFrequency,
            fd.PrematurePenaltyRate,
            fd.InterestPaidPreviously,
            model.ManualPenalty,
            model.ManualTds,
            model.ActualSettlementAmount);

        var investmentCategory = await GetOrCreateInvestmentCategoryAsync();

        await using var dbTx = await _db.Database.BeginTransactionAsync();
        try
        {
            // Credit proceeds to receiving account (Type = "Income" to restore cash ledger balance)
            var maturityTx = new Transaction
            {
                UserId = userId,
                CashAccountId = receivingAccount.Id,
                CategoryId = investmentCategory.Id,
                Type = "Income",
                Amount = result.NetSettlementAmount,
                Description = $"FD Redemption: {fd.Name} ({fd.InstitutionName})",
                Remarks = $"Fixed Deposit redemption payout. Principal Returned: ₹{result.ReturnedPrincipal:N2}, Confirmed Interest: ₹{result.ConfirmedInterestReceived:N2}, Penalty: ₹{result.PenaltyAmount:N2}, TDS: ₹{result.TaxDeducted:N2}. {result.Remarks} {model.Notes?.Trim()}",
                TransactionDate = redemptionDate
            };
            _db.Transactions.Add(maturityTx);
            await _db.SaveChangesAsync();

            fd.Status = result.IsPremature ? DepositStatuses.RedeemedPremature : DepositStatuses.Redeemed;
            fd.MaturedAt = DateTime.UtcNow;
            fd.ActualRedemptionDate = redemptionDate;
            fd.ActualSettlementAmount = result.NetSettlementAmount;
            fd.ActualMaturityReceived = result.NetSettlementAmount;
            fd.ConfirmedInterestReceived = result.ConfirmedInterestReceived;
            fd.PenaltyAmount = result.PenaltyAmount;
            fd.TaxDeducted = result.TaxDeducted;
            fd.ReceivingCashAccountId = receivingAccount.Id;
            fd.MaturityTransactionId = maturityTx.Id;

            await _db.SaveChangesAsync();
            await dbTx.CommitAsync();

            TempData["Success"] = $"Redemption proceeds of ₹{result.NetSettlementAmount:N2} (Principal: ₹{result.ReturnedPrincipal:N2}, Confirmed Interest: ₹{result.ConfirmedInterestReceived:N2}) credited to '{receivingAccount.Name}'.";
        }
        catch (Exception ex)
        {
            await dbTx.RollbackAsync();
            _logger.LogError(ex, "Failed to redeem FD {FDId}", fdId);
            TempData["Error"] = "Error processing FD settlement receipt.";
        }

        return RedirectToInvestments();
    }

    // AJAX API Endpoint: Real-time FD calculation preview
    [HttpPost]
    [IgnoreAntiforgeryToken]
    public IActionResult CalculateFdEstimate([FromBody] FdEstimateApiRequest req)
    {
        if (req is null) return BadRequest(new { error = "Invalid request payload." });
        var result = DepositCalculationService.CalculateFdEstimate(
            req.Principal, req.AnnualInterestRate, req.OpeningDate, req.MaturityDate,
            req.Method, req.CompoundingFrequency, req.PayoutFrequency);
        return Json(result);
    }

    // POST: /Investments/EditFD
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> EditFD(EditFixedDepositViewModel model)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue) return Forbid();

        var userId = currentUserId.Value;

        if (string.IsNullOrWhiteSpace(model.InstitutionName))
            ModelState.AddModelError(nameof(model.InstitutionName), "Bank / Financial Institution name is required.");

        if (string.IsNullOrWhiteSpace(model.Name))
            ModelState.AddModelError(nameof(model.Name), "FD display name is required.");

        if (model.PrincipalAmount <= 0)
            ModelState.AddModelError(nameof(model.PrincipalAmount), "Principal amount must be greater than ₹0.00.");

        if (model.AnnualInterestRate < 0 || model.AnnualInterestRate > 100)
            ModelState.AddModelError(nameof(model.AnnualInterestRate), "Interest rate must be between 0% and 100%.");

        if (model.MaturityDate <= model.OpeningDate)
            ModelState.AddModelError(nameof(model.MaturityDate), "Maturity date must be later than opening date.");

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

        var cleanPayout = string.IsNullOrWhiteSpace(model.InterestPayoutFrequency) ? "At maturity" : model.InterestPayoutFrequency.Trim();

        var account = await _db.CashAccounts
            .SingleOrDefaultAsync(a => a.Id == model.CashAccountId && a.UserId == userId && a.IsActive);
        if (account is null)
            ModelState.AddModelError(nameof(model.CashAccountId), "Please select a valid cash/bank account.");

        var fd = await _db.FixedDeposits
            .Include(f => f.CashAccount)
            .SingleOrDefaultAsync(f => f.Id == model.Id && f.UserId == userId);

        if (fd is null) return NotFound();

        if (fd.Status != DepositStatuses.Active)
        {
            TempData["Error"] = "Cannot modify a matured or closed Fixed Deposit.";
            return RedirectToInvestments();
        }

        if (account is not null)
        {
            var currentBalance = await GetAvailableBalanceAsync(userId, account.Id, account.OpeningBalance);
            var effectiveAvailable = (model.CashAccountId == fd.CashAccountId)
                ? currentBalance + fd.PrincipalAmount
                : currentBalance;

            if (effectiveAvailable < model.PrincipalAmount)
            {
                ModelState.AddModelError(nameof(model.PrincipalAmount),
                    $"Insufficient funds in '{account.Name}'. Available cash: ₹{effectiveAvailable:N2}, required: ₹{model.PrincipalAmount:N2}.");
            }
        }

        if (!ModelState.IsValid)
        {
            TempData["Error"] = ModelState.Values.SelectMany(v => v.Errors).FirstOrDefault()?.ErrorMessage ?? "Please verify the FD form fields.";
            return RedirectToInvestments();
        }

        var estimate = DepositCalculationService.CalculateFdEstimate(
            model.PrincipalAmount,
            model.AnnualInterestRate,
            model.OpeningDate,
            model.MaturityDate,
            cleanMethod,
            model.CompoundingFrequency,
            cleanPayout);

        decimal maturityAmount = (model.ManualMaturityAmount.HasValue && model.ManualMaturityAmount.Value > 0)
            ? Math.Round(model.ManualMaturityAmount.Value, 2)
            : estimate.EstimatedMaturityAmount;

        await using var dbTx = await _db.Database.BeginTransactionAsync();
        try
        {
            if (fd.FundingTransactionId.HasValue)
            {
                var fundingTx = await _db.Transactions.FindAsync(fd.FundingTransactionId.Value);
                if (fundingTx is not null)
                {
                    fundingTx.CashAccountId = model.CashAccountId;
                    fundingTx.Amount = model.PrincipalAmount;
                    fundingTx.Description = $"FD Funding: {model.Name.Trim()} ({model.InstitutionName.Trim()})";
                    fundingTx.Remarks = $"Fixed Deposit funding (Modified). Method: {cleanMethod}, Compounding: {model.CompoundingFrequency ?? "None"}, Payout: {cleanPayout}, Tenure: {estimate.TenureYears:N2} years @ {model.AnnualInterestRate:N2}% p.a. {model.Notes?.Trim()}";
                    fundingTx.TransactionDate = model.OpeningDate;
                }
            }

            fd.InstitutionName = model.InstitutionName.Trim();
            fd.Name = model.Name.Trim();
            fd.BankReferenceNumber = model.BankReferenceNumber?.Trim();
            fd.PrincipalAmount = model.PrincipalAmount;
            fd.AnnualInterestRate = model.AnnualInterestRate;
            fd.OpeningDate = model.OpeningDate;
            fd.MaturityDate = model.MaturityDate;
            fd.InterestCalculationMethod = cleanMethod;
            fd.CompoundingFrequency = model.CompoundingFrequency;
            fd.InterestPayoutFrequency = cleanPayout;
            fd.PrematurePenaltyRate = model.PrematurePenaltyRate;
            fd.CashAccountId = model.CashAccountId;
            fd.ExpectedMaturityAmount = maturityAmount;
            fd.Notes = model.Notes?.Trim();

            await _db.SaveChangesAsync();
            await dbTx.CommitAsync();

            TempData["Success"] = $"Fixed Deposit '{fd.Name}' updated successfully. Expected maturity: ₹{fd.ExpectedMaturityAmount:N2}.";
        }
        catch (Exception ex)
        {
            await dbTx.RollbackAsync();
            _logger.LogError(ex, "Failed to update FD {FDId} for user {UserId}", model.Id, userId);
            TempData["Error"] = "Failed to update Fixed Deposit due to an unexpected server error.";
        }

        return RedirectToInvestments();
    }

    // POST: /Investments/DeleteFD
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteFD(int id)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue) return Forbid();

        var userId = currentUserId.Value;
        var fd = await _db.FixedDeposits
            .Include(f => f.CashAccount)
            .SingleOrDefaultAsync(f => f.Id == id && f.UserId == userId);

        if (fd is null) return NotFound();

        await using var dbTx = await _db.Database.BeginTransactionAsync();
        try
        {
            if (fd.FundingTransactionId.HasValue)
            {
                var tx = await _db.Transactions.FindAsync(fd.FundingTransactionId.Value);
                if (tx is not null) _db.Transactions.Remove(tx);
            }

            if (fd.MaturityTransactionId.HasValue)
            {
                var matTx = await _db.Transactions.FindAsync(fd.MaturityTransactionId.Value);
                if (matTx is not null) _db.Transactions.Remove(matTx);
            }

            var fdName = fd.Name;
            var principal = fd.PrincipalAmount;
            var accName = fd.CashAccount?.Name ?? "Cash Account";

            _db.FixedDeposits.Remove(fd);
            await _db.SaveChangesAsync();
            await dbTx.CommitAsync();

            TempData["Success"] = $"Fixed Deposit '{fdName}' was deleted. ₹{principal:N2} was restored to your '{accName}'.";
        }
        catch (Exception ex)
        {
            await dbTx.RollbackAsync();
            _logger.LogError(ex, "Failed to delete FD {FDId} for user {UserId}", id, userId);
            TempData["Error"] = "Failed to delete Fixed Deposit due to an unexpected error.";
        }

        return RedirectToInvestments();
    }
}

public sealed class FdEstimateApiRequest
{
    public decimal Principal { get; set; }
    public decimal AnnualInterestRate { get; set; }
    public DateTime OpeningDate { get; set; }
    public DateTime MaturityDate { get; set; }
    public string? Method { get; set; }
    public string? CompoundingFrequency { get; set; }
    public string? PayoutFrequency { get; set; }
}
