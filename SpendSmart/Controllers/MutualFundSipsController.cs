using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpendSmart.Data;
using SpendSmart.Infrastructure;
using SpendSmart.Models;
using SpendSmart.Services;

namespace SpendSmart.Controllers;

/// <summary>Mutual fund SIP actions. Posts keep their old /Investments/... URLs; every action redirects back to the Investments page.</summary>
[Route("Investments/[action]/{id?}")]
public sealed class MutualFundSipsController : InvestmentsControllerBase
{
    public MutualFundSipsController(SpendSmartDbContext db, ILogger<MutualFundSipsController> logger, IBalanceService balance)
        : base(db, logger, balance) { }

    /// <summary>Monthly installment date for the given month, clamped to the month's length (e.g. day 31 → 30 Jun).</summary>
    private static DateTime InstallmentDateIn(int year, int month, int paymentDay)
        => new(year, month, Math.Min(paymentDay, DateTime.DaysInMonth(year, month)));

    /// <summary>First installment date on or after <paramref name="startDate"/>.</summary>
    private static DateTime FirstInstallmentOnOrAfter(DateTime startDate, int paymentDay)
    {
        var first = InstallmentDateIn(startDate.Year, startDate.Month, paymentDay);
        if (first < startDate)
        {
            var next = startDate.AddMonths(1);
            first = InstallmentDateIn(next.Year, next.Month, paymentDay);
        }
        return first;
    }

    /// <summary>Installment dates from the SIP start up to (but excluding) today — the months a backdated SIP already ran.</summary>
    private static List<DateTime> PastInstallmentDates(DateTime startDate, int paymentDay, DateTime today)
    {
        var dates = new List<DateTime>();
        var d = FirstInstallmentOnOrAfter(startDate, paymentDay);
        while (d < today)
        {
            dates.Add(d);
            var next = d.AddMonths(1);
            d = InstallmentDateIn(next.Year, next.Month, paymentDay);
        }
        return dates;
    }

    // POST: /Investments/CreateSip
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateSip(CreateMutualFundSipViewModel newSip)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue) return Forbid();
        var userId = currentUserId.Value;
        var today = DateTime.Today;

        if (string.IsNullOrWhiteSpace(newSip.FundName))
            ModelState.AddModelError(nameof(newSip.FundName), "Mutual fund name is required.");
        if (string.IsNullOrWhiteSpace(newSip.SchemeName))
            ModelState.AddModelError(nameof(newSip.SchemeName), "Scheme name is required.");
        if (newSip.MonthlyInstallmentAmount <= 0)
            ModelState.AddModelError(nameof(newSip.MonthlyInstallmentAmount), "Monthly SIP amount must be greater than zero.");
        if (newSip.PaymentDay < 1 || newSip.PaymentDay > 31)
            ModelState.AddModelError(nameof(newSip.PaymentDay), "Monthly payment day must be between 1 and 31.");

        var startDate = newSip.StartDate == default ? today : newSip.StartDate.Date;
        if (startDate < today.AddYears(-10))
            ModelState.AddModelError(nameof(newSip.StartDate), "SIP start date cannot be more than 10 years in the past.");

        // Backdated SIP: every installment date that already passed gets its own row with its own NAV.
        var pastDates = ModelState.IsValid ? PastInstallmentDates(startDate, newSip.PaymentDay, today) : new List<DateTime>();
        var isBackdated = pastDates.Count > 0;

        var navByDate = new Dictionary<DateTime, decimal>();
        foreach (var row in newSip.PastInstallments ?? new())
        {
            if (row.ApplicableNAV is null) continue;
            if (row.ApplicableNAV <= 0)
            {
                ModelState.AddModelError(nameof(newSip.PastInstallments), $"NAV for the {row.ScheduledDate:dd MMM yyyy} installment must be greater than zero.");
                continue;
            }
            navByDate[row.ScheduledDate.Date] = row.ApplicableNAV.Value;
        }
        var paidPast = pastDates.Where(navByDate.ContainsKey).ToList();

        if (!isBackdated && newSip.ApplicableNAV <= 0)
            ModelState.AddModelError(nameof(newSip.ApplicableNAV), "Applicable NAV must be greater than zero.");

        var account = await _db.CashAccounts.SingleOrDefaultAsync(a => a.Id == newSip.CashAccountId && a.UserId == userId && a.IsActive);
        if (account is null)
            ModelState.AddModelError(nameof(newSip.CashAccountId), "Please select a valid funding account.");

        decimal requiredNow = 0m;
        if (isBackdated && newSip.DeductPastInstallments) requiredNow = paidPast.Count * newSip.MonthlyInstallmentAmount;
        else if (!isBackdated && newSip.PayFirstInstallmentNow) requiredNow = newSip.MonthlyInstallmentAmount;

        if (requiredNow > 0 && account is not null)
        {
            var availBal = await GetAvailableBalanceAsync(userId, account.Id, account.OpeningBalance);
            if (availBal < requiredNow)
            {
                ModelState.AddModelError("", $"Insufficient balance to pay {(isBackdated ? $"{paidPast.Count} past installment(s)" : "this installment")}. Required: ₹{requiredNow:N2}, Available: ₹{availBal:N2}.");
            }
        }

        if (!ModelState.IsValid)
        {
            TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
            return RedirectToInvestments();
        }

        using var dbTx = await _db.Database.BeginTransactionAsync();
        try
        {
            var investmentCategory = await GetOrCreateInvestmentCategoryAsync();

            var firstScheduledDate = InstallmentDateIn(startDate.Year, startDate.Month, newSip.PaymentDay);
            if (firstScheduledDate < startDate && (isBackdated || !newSip.PayFirstInstallmentNow))
                firstScheduledDate = FirstInstallmentOnOrAfter(startDate, newSip.PaymentDay);

            var recTx = new RecurringTransaction
            {
                UserId = userId,
                Name = $"SIP - {newSip.FundName.Trim()} ({newSip.SchemeName.Trim()})",
                Amount = newSip.MonthlyInstallmentAmount,
                Frequency = "Monthly",
                NextDueDate = firstScheduledDate,
                CategoryId = investmentCategory.Id,
                CashAccountId = account!.Id,
                IsActive = true
            };
            _db.RecurringTransactions.Add(recTx);
            await _db.SaveChangesAsync();

            var sip = new MutualFundSip
            {
                UserId = userId,
                FundName = newSip.FundName.Trim(),
                SchemeName = newSip.SchemeName.Trim(),
                SchemeType = newSip.SchemeType?.Trim(),
                SchemeCode = newSip.SchemeCode?.Trim(),
                MonthlyInstallmentAmount = newSip.MonthlyInstallmentAmount,
                StartDate = startDate,
                PaymentDay = newSip.PaymentDay,
                CashAccountId = account.Id,
                LatestNAV = isBackdated ? null : newSip.ApplicableNAV,
                LatestNAVDate = isBackdated ? null : (newSip.NAVDate == default ? today : newSip.NAVDate),
                TotalInvestedAmount = 0m,
                RemainingCostBasis = 0m,
                TotalUnitsHeld = 0m,
                AverageCostPerUnit = 0m,
                Status = SipStatuses.Active,
                Notes = newSip.Notes?.Trim(),
                NextDueDate = firstScheduledDate,
                RecurringTransactionId = recTx.Id,
                CreatedAt = DateTime.UtcNow
            };
            _db.MutualFundSips.Add(sip);
            await _db.SaveChangesAsync();

            if (isBackdated)
            {
                // One row per past month: Paid (with its own NAV) when the user entered a NAV, otherwise left Due.
                var number = 0;
                foreach (var date in pastDates)
                {
                    number++;
                    var inst = new SipInstallment
                    {
                        MutualFundSipId = sip.Id,
                        InstallmentNumber = number,
                        ScheduledDate = date,
                        InvestmentAmount = sip.MonthlyInstallmentAmount,
                        CashAccountId = account.Id,
                        PaymentStatus = InstallmentStatuses.Due,
                        CreatedAt = DateTime.UtcNow
                    };

                    if (navByDate.TryGetValue(date, out var nav))
                    {
                        var units = Math.Round(sip.MonthlyInstallmentAmount / nav, 4);
                        inst.PaymentStatus = InstallmentStatuses.Paid;
                        inst.PaymentDate = date;
                        inst.ApplicableNAV = nav;
                        inst.NAVDate = date;
                        inst.UnitsPurchased = units;

                        if (newSip.DeductPastInstallments)
                        {
                            var tx = new Transaction
                            {
                                UserId = userId,
                                CashAccountId = account.Id,
                                CategoryId = investmentCategory.Id,
                                Type = "Investment",
                                Amount = sip.MonthlyInstallmentAmount,
                                Description = $"SIP Installment #{number} - {sip.FundName} ({sip.SchemeName})",
                                Remarks = $"Backdated installment. Purchased {units:N4} units @ ₹{nav:N4}/unit from {account.Name}.",
                                TransactionDate = date
                            };
                            _db.Transactions.Add(tx);
                            await _db.SaveChangesAsync();
                            inst.PaymentTransactionId = tx.Id;
                        }
                        else
                        {
                            inst.Notes = "Recorded as already paid outside SpendSmart (no account debit).";
                        }

                        sip.TotalInvestedAmount += sip.MonthlyInstallmentAmount;
                        sip.RemainingCostBasis += sip.MonthlyInstallmentAmount;
                        sip.TotalUnitsHeld += units;
                        sip.LatestNAV = nav;
                        sip.LatestNAVDate = date;
                    }
                    _db.SipInstallments.Add(inst);
                }

                sip.AverageCostPerUnit = sip.TotalUnitsHeld > 0 ? Math.Round(sip.RemainingCostBasis / sip.TotalUnitsHeld, 4) : 0m;

                var after = pastDates[^1].AddMonths(1);
                var nextDate = InstallmentDateIn(after.Year, after.Month, sip.PaymentDay);
                _db.SipInstallments.Add(new SipInstallment
                {
                    MutualFundSipId = sip.Id,
                    InstallmentNumber = number + 1,
                    ScheduledDate = nextDate,
                    InvestmentAmount = sip.MonthlyInstallmentAmount,
                    CashAccountId = account.Id,
                    PaymentStatus = nextDate <= today ? InstallmentStatuses.Due : InstallmentStatuses.Scheduled,
                    CreatedAt = DateTime.UtcNow
                });

                // Next due = earliest unpaid past month if any were left blank, otherwise the upcoming one.
                var firstUnpaid = pastDates.FirstOrDefault(d => !navByDate.ContainsKey(d));
                sip.NextDueDate = firstUnpaid != default ? firstUnpaid : nextDate;
                recTx.NextDueDate = nextDate;
            }
            else if (newSip.PayFirstInstallmentNow)
            {
                var unitsPurchased = Math.Round(newSip.MonthlyInstallmentAmount / newSip.ApplicableNAV, 4);
                var paymentTx = new Transaction
                {
                    UserId = userId,
                    CashAccountId = account.Id,
                    CategoryId = investmentCategory.Id,
                    Type = "Investment",
                    Amount = newSip.MonthlyInstallmentAmount,
                    Description = $"SIP Installment #1 - {sip.FundName} ({sip.SchemeName})",
                    Remarks = $"Purchased {unitsPurchased:N4} units @ ₹{newSip.ApplicableNAV:N4}/unit from {account.Name}.",
                    TransactionDate = today
                };
                _db.Transactions.Add(paymentTx);
                await _db.SaveChangesAsync();

                _db.SipInstallments.Add(new SipInstallment
                {
                    MutualFundSipId = sip.Id,
                    InstallmentNumber = 1,
                    ScheduledDate = firstScheduledDate,
                    PaymentDate = today,
                    InvestmentAmount = newSip.MonthlyInstallmentAmount,
                    ApplicableNAV = newSip.ApplicableNAV,
                    NAVDate = newSip.NAVDate == default ? today : newSip.NAVDate,
                    UnitsPurchased = unitsPurchased,
                    CashAccountId = account.Id,
                    PaymentStatus = InstallmentStatuses.Paid,
                    PaymentTransactionId = paymentTx.Id,
                    CreatedAt = DateTime.UtcNow
                });

                sip.TotalInvestedAmount = newSip.MonthlyInstallmentAmount;
                sip.RemainingCostBasis = newSip.MonthlyInstallmentAmount;
                sip.TotalUnitsHeld = unitsPurchased;
                sip.AverageCostPerUnit = Math.Round(sip.RemainingCostBasis / sip.TotalUnitsHeld, 4);

                var nextMonth = firstScheduledDate.AddMonths(1);
                var nextDate = InstallmentDateIn(nextMonth.Year, nextMonth.Month, sip.PaymentDay);
                _db.SipInstallments.Add(new SipInstallment
                {
                    MutualFundSipId = sip.Id,
                    InstallmentNumber = 2,
                    ScheduledDate = nextDate,
                    InvestmentAmount = sip.MonthlyInstallmentAmount,
                    CashAccountId = account.Id,
                    PaymentStatus = nextDate <= today ? InstallmentStatuses.Due : InstallmentStatuses.Scheduled,
                    CreatedAt = DateTime.UtcNow
                });
                sip.NextDueDate = nextDate;
                recTx.NextDueDate = nextDate;
            }
            else
            {
                _db.SipInstallments.Add(new SipInstallment
                {
                    MutualFundSipId = sip.Id,
                    InstallmentNumber = 1,
                    ScheduledDate = firstScheduledDate,
                    InvestmentAmount = newSip.MonthlyInstallmentAmount,
                    CashAccountId = account.Id,
                    PaymentStatus = firstScheduledDate <= today ? InstallmentStatuses.Due : InstallmentStatuses.Scheduled,
                    CreatedAt = DateTime.UtcNow
                });
            }

            await _db.SaveChangesAsync();
            await dbTx.CommitAsync();

            TempData["Success"] = isBackdated
                ? $"Backdated SIP '{sip.FundName} - {sip.SchemeName}' created: {paidPast.Count} of {pastDates.Count} past installment(s) recorded ({sip.TotalUnitsHeld:N4} units)."
                  + (paidPast.Count < pastDates.Count ? $" {pastDates.Count - paidPast.Count} left as Due — pay them from the SIP card." : "")
                : $"Open-ended SIP '{sip.FundName} - {sip.SchemeName}' created successfully with monthly installment ₹{sip.MonthlyInstallmentAmount:N2}.";
        }
        catch (Exception ex)
        {
            await dbTx.RollbackAsync();
            _logger.LogError(ex, "Failed to create SIP for user {UserId}", userId);
            TempData["Error"] = "Failed to create SIP. Please try again.";
        }

        return RedirectToInvestments();
    }

    // POST: /Investments/PaySipInstallment
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> PaySipInstallment(PaySipInstallmentViewModel model)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue) return Forbid();
        var userId = currentUserId.Value;

        var installment = await _db.SipInstallments
            .Include(i => i.MutualFundSip)
            .SingleOrDefaultAsync(i => i.Id == model.InstallmentId && i.MutualFundSip.UserId == userId);

        if (installment is null) return NotFound();

        if (installment.PaymentStatus == InstallmentStatuses.Paid)
        {
            TempData["Error"] = "This installment has already been paid.";
            return RedirectToInvestments();
        }

        if (model.ApplicableNAV <= 0)
        {
            TempData["Error"] = "Applicable NAV must be greater than zero.";
            return RedirectToInvestments();
        }

        var account = await _db.CashAccounts
            .SingleOrDefaultAsync(a => a.Id == model.CashAccountId && a.UserId == userId && a.IsActive);
        if (account is null)
        {
            TempData["Error"] = "Please select a valid funding account.";
            return RedirectToInvestments();
        }

        var availableBalance = await GetAvailableBalanceAsync(userId, account.Id, account.OpeningBalance);
        if (availableBalance < installment.InvestmentAmount)
        {
            TempData["Error"] = $"Insufficient balance to pay this installment. Required: ₹{installment.InvestmentAmount:N2}, Available: ₹{availableBalance:N2}.";
            return RedirectToInvestments();
        }

        using var dbTx = await _db.Database.BeginTransactionAsync();
        try
        {
            var sip = installment.MutualFundSip;
            var investmentCategory = await GetOrCreateInvestmentCategoryAsync();

            var unitsPurchased = Math.Round(installment.InvestmentAmount / model.ApplicableNAV, 4);
            var navDate = model.NAVDate == default ? DateTime.Today : model.NAVDate;

            var tx = new Transaction
            {
                UserId = userId,
                CashAccountId = account.Id,
                CategoryId = investmentCategory.Id,
                Type = "Investment",
                Amount = installment.InvestmentAmount,
                Description = $"SIP Installment #{installment.InstallmentNumber} - {sip.FundName} ({sip.SchemeName})",
                Remarks = $"Paid installment #{installment.InstallmentNumber} from {account.Name}. Bought {unitsPurchased:N4} units @ ₹{model.ApplicableNAV:N4}/unit. {model.Notes?.Trim()}",
                TransactionDate = DateTime.Today
            };
            _db.Transactions.Add(tx);
            await _db.SaveChangesAsync();

            installment.PaymentStatus = InstallmentStatuses.Paid;
            installment.PaymentDate = DateTime.Today;
            installment.ApplicableNAV = model.ApplicableNAV;
            installment.NAVDate = navDate;
            installment.UnitsPurchased = unitsPurchased;
            installment.CashAccountId = account.Id;
            installment.PaymentTransactionId = tx.Id;
            installment.ClientRequestId = model.ClientRequestId?.Trim();
            installment.Notes = model.Notes?.Trim();

            sip.TotalInvestedAmount += installment.InvestmentAmount;
            sip.RemainingCostBasis += installment.InvestmentAmount;
            sip.TotalUnitsHeld += unitsPurchased;
            sip.AverageCostPerUnit = sip.TotalUnitsHeld > 0 ? Math.Round(sip.RemainingCostBasis / sip.TotalUnitsHeld, 4) : 0m;
            // A late-paid past installment carries an older NAV; don't let it overwrite a more recent one.
            if (sip.LatestNAVDate is null || navDate >= sip.LatestNAVDate.Value)
            {
                sip.LatestNAV = model.ApplicableNAV;
                sip.LatestNAVDate = navDate;
            }
            sip.UpdatedAt = DateTime.UtcNow;

            if (sip.Status != SipStatuses.Stopped)
            {
                var nextMonth = installment.ScheduledDate.AddMonths(1);
                var daysInNext = DateTime.DaysInMonth(nextMonth.Year, nextMonth.Month);
                var nextDate = new DateTime(nextMonth.Year, nextMonth.Month, Math.Min(sip.PaymentDay, daysInNext));

                var existingNext = await _db.SipInstallments
                    .AnyAsync(i => i.MutualFundSipId == sip.Id && i.InstallmentNumber == installment.InstallmentNumber + 1);

                if (!existingNext)
                {
                    var nextInst = new SipInstallment
                    {
                        MutualFundSipId = sip.Id,
                        InstallmentNumber = installment.InstallmentNumber + 1,
                        ScheduledDate = nextDate,
                        InvestmentAmount = sip.MonthlyInstallmentAmount,
                        CashAccountId = sip.CashAccountId,
                        PaymentStatus = nextDate <= DateTime.Today ? InstallmentStatuses.Due : InstallmentStatuses.Scheduled,
                        CreatedAt = DateTime.UtcNow
                    };
                    _db.SipInstallments.Add(nextInst);
                    sip.NextDueDate = nextDate;

                    if (sip.RecurringTransactionId.HasValue)
                    {
                        var recTx = await _db.RecurringTransactions.FindAsync(sip.RecurringTransactionId.Value);
                        if (recTx is not null) recTx.NextDueDate = nextDate;
                    }
                }
            }

            await _db.SaveChangesAsync();
            await dbTx.CommitAsync();

            TempData["Success"] = $"Paid SIP installment #{installment.InstallmentNumber} (₹{installment.InvestmentAmount:N2}) for '{sip.FundName}'. Allocated {unitsPurchased:N4} units @ ₹{model.ApplicableNAV:N4}.";
        }
        catch (Exception ex)
        {
            await dbTx.RollbackAsync();
            _logger.LogError(ex, "Failed to pay SIP installment {InstallmentId} for user {UserId}", model.InstallmentId, userId);
            TempData["Error"] = "Failed to process installment payment. Please try again.";
        }

        return RedirectToInvestments();
    }

    // POST: /Investments/ModifySip
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ModifySip(ModifySipViewModel model)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue) return Forbid();
        var userId = currentUserId.Value;

        var sip = await _db.MutualFundSips
            .Include(s => s.Installments)
            .SingleOrDefaultAsync(s => s.Id == model.MutualFundSipId && s.UserId == userId);

        if (sip is null) return NotFound();

        if (model.NewAmount <= 0)
        {
            TempData["Error"] = "New monthly installment amount must be greater than zero.";
            return RedirectToInvestments();
        }

        var account = await _db.CashAccounts
            .SingleOrDefaultAsync(a => a.Id == model.CashAccountId && a.UserId == userId && a.IsActive);
        if (account is null)
        {
            TempData["Error"] = "Please select a valid funding account.";
            return RedirectToInvestments();
        }

        using var dbTx = await _db.Database.BeginTransactionAsync();
        try
        {
            var prevAmount = sip.MonthlyInstallmentAmount;
            var prevAccount = sip.CashAccountId;
            var effectiveDate = model.EffectiveDate == default ? DateTime.Today : model.EffectiveDate;

            var history = new SipModificationHistory
            {
                MutualFundSipId = sip.Id,
                PreviousAmount = prevAmount,
                NewAmount = model.NewAmount,
                ModificationDate = DateTime.UtcNow,
                EffectiveDate = effectiveDate,
                PreviousCashAccountId = prevAccount,
                NewCashAccountId = account.Id,
                Notes = model.Notes?.Trim(),
                CreatedAt = DateTime.UtcNow
            };
            _db.SipModificationHistories.Add(history);

            sip.MonthlyInstallmentAmount = model.NewAmount;
            sip.CashAccountId = account.Id;
            sip.UpdatedAt = DateTime.UtcNow;

            var futureInstallments = sip.Installments
                .Where(i => i.PaymentStatus != InstallmentStatuses.Paid && i.ScheduledDate >= effectiveDate)
                .ToList();

            foreach (var inst in futureInstallments)
            {
                inst.InvestmentAmount = model.NewAmount;
                inst.CashAccountId = account.Id;
            }

            if (sip.RecurringTransactionId.HasValue)
            {
                var recTx = await _db.RecurringTransactions.FindAsync(sip.RecurringTransactionId.Value);
                if (recTx is not null)
                {
                    recTx.Amount = model.NewAmount;
                    recTx.CashAccountId = account.Id;
                }
            }

            await _db.SaveChangesAsync();
            await dbTx.CommitAsync();

            TempData["Success"] = $"SIP '{sip.FundName} - {sip.SchemeName}' installment amount modified from ₹{prevAmount:N2} to ₹{model.NewAmount:N2} effective from {effectiveDate:dd MMM yyyy}.";
        }
        catch (Exception ex)
        {
            await dbTx.RollbackAsync();
            _logger.LogError(ex, "Failed to modify SIP {SipId} for user {UserId}", model.MutualFundSipId, userId);
            TempData["Error"] = "Failed to modify SIP.";
        }

        return RedirectToInvestments();
    }

    // POST: /Investments/RedeemSip
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> RedeemSip(RedeemSipViewModel model)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue) return Forbid();
        var userId = currentUserId.Value;

        var sip = await _db.MutualFundSips
            .SingleOrDefaultAsync(s => s.Id == model.MutualFundSipId && s.UserId == userId);

        if (sip is null) return NotFound();

        if (sip.TotalUnitsHeld <= 0)
        {
            TempData["Error"] = "No units available to redeem.";
            return RedirectToInvestments();
        }

        if (model.RedemptionNAV <= 0)
        {
            TempData["Error"] = "Redemption NAV must be greater than zero.";
            return RedirectToInvestments();
        }

        var account = await _db.CashAccounts
            .SingleOrDefaultAsync(a => a.Id == model.CashAccountId && a.UserId == userId && a.IsActive);
        if (account is null)
        {
            TempData["Error"] = "Please select a valid receiving account.";
            return RedirectToInvestments();
        }

        decimal unitsToRedeem = 0m;
        decimal grossProceeds = 0m;
        decimal costBasisSold = 0m;

        if (model.RedemptionType == RedemptionTypes.Full)
        {
            unitsToRedeem = sip.TotalUnitsHeld;
            grossProceeds = Math.Round(unitsToRedeem * model.RedemptionNAV, 2);
            costBasisSold = sip.RemainingCostBasis;
        }
        else
        {
            if (model.RedeemBy == "Amount")
            {
                if (!model.GrossAmountToRedeem.HasValue || model.GrossAmountToRedeem.Value <= 0)
                {
                    TempData["Error"] = "Gross redemption amount must be greater than zero.";
                    return RedirectToInvestments();
                }
                unitsToRedeem = Math.Round(model.GrossAmountToRedeem.Value / model.RedemptionNAV, 4);
                if (unitsToRedeem > sip.TotalUnitsHeld)
                {
                    TempData["Error"] = $"Requested redemption amount exceeds total available units balance ({sip.TotalUnitsHeld:N4} units available).";
                    return RedirectToInvestments();
                }
                grossProceeds = Math.Round(unitsToRedeem * model.RedemptionNAV, 2);
            }
            else
            {
                if (!model.UnitsToRedeem.HasValue || model.UnitsToRedeem.Value <= 0)
                {
                    TempData["Error"] = "Units to redeem must be greater than zero.";
                    return RedirectToInvestments();
                }
                if (model.UnitsToRedeem.Value > sip.TotalUnitsHeld)
                {
                    TempData["Error"] = $"Requested units exceed total available units balance ({sip.TotalUnitsHeld:N4} units available).";
                    return RedirectToInvestments();
                }
                unitsToRedeem = model.UnitsToRedeem.Value;
                grossProceeds = Math.Round(unitsToRedeem * model.RedemptionNAV, 2);
            }

            costBasisSold = Math.Round(sip.AverageCostPerUnit * unitsToRedeem, 2);
            if (unitsToRedeem >= sip.TotalUnitsHeld)
            {
                costBasisSold = sip.RemainingCostBasis;
            }
        }

        var realisedProfitLoss = grossProceeds - costBasisSold;

        using var dbTx = await _db.Database.BeginTransactionAsync();
        try
        {
            var investmentCategory = await GetOrCreateInvestmentCategoryAsync();
            var navDate = model.NAVDate == default ? DateTime.Today : model.NAVDate;

            var tx = new Transaction
            {
                UserId = userId,
                CashAccountId = account.Id,
                CategoryId = investmentCategory.Id,
                Type = "Income",
                Amount = grossProceeds,
                Description = $"Mutual Fund SIP Redemption - {sip.FundName} ({sip.SchemeName})",
                Remarks = $"Redeemed {unitsToRedeem:N4} units @ ₹{model.RedemptionNAV:N4}/unit. Gross Proceeds: ₹{grossProceeds:N2}, Cost Basis: ₹{costBasisSold:N2}, Realised P/L: {(realisedProfitLoss >= 0 ? "+" : "")}₹{realisedProfitLoss:N2}. Credited to {account.Name}. {model.Notes?.Trim()}",
                TransactionDate = DateTime.Today
            };
            _db.Transactions.Add(tx);
            await _db.SaveChangesAsync();

            var redemption = new SipRedemption
            {
                UserId = userId,
                MutualFundSipId = sip.Id,
                RedemptionType = model.RedemptionType,
                UnitsRedeemed = unitsToRedeem,
                RedemptionNAV = model.RedemptionNAV,
                NAVDate = navDate,
                GrossProceeds = grossProceeds,
                CostBasis = costBasisSold,
                RealisedProfitLoss = realisedProfitLoss,
                RedemptionDate = DateTime.Today,
                CashAccountId = account.Id,
                TransactionId = tx.Id,
                ClientRequestId = model.ClientRequestId?.Trim(),
                Notes = model.Notes?.Trim(),
                CreatedAt = DateTime.UtcNow
            };
            _db.SipRedemptions.Add(redemption);

            sip.TotalUnitsHeld = Math.Max(0m, sip.TotalUnitsHeld - unitsToRedeem);
            sip.RemainingCostBasis = Math.Max(0m, sip.RemainingCostBasis - costBasisSold);
            sip.AverageCostPerUnit = sip.TotalUnitsHeld > 0 ? Math.Round(sip.RemainingCostBasis / sip.TotalUnitsHeld, 4) : 0m;
            sip.LatestNAV = model.RedemptionNAV;
            sip.LatestNAVDate = navDate;
            sip.UpdatedAt = DateTime.UtcNow;

            if (sip.TotalUnitsHeld <= 0)
            {
                sip.Status = SipStatuses.FullyRedeemed;
            }

            await _db.SaveChangesAsync();
            await dbTx.CommitAsync();

            TempData["Success"] = $"Successfully redeemed {unitsToRedeem:N4} units of '{sip.FundName}' for ₹{grossProceeds:N2}. Realised P/L: {(realisedProfitLoss >= 0 ? "+" : "")}₹{realisedProfitLoss:N2}. Credited to {account.Name}.";
        }
        catch (Exception ex)
        {
            await dbTx.RollbackAsync();
            _logger.LogError(ex, "Failed to redeem SIP {SipId} for user {UserId}", model.MutualFundSipId, userId);
            TempData["Error"] = "Failed to process redemption. Please try again.";
        }

        return RedirectToInvestments();
    }

    // POST: /Investments/PauseSip/5
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> PauseSip(int id)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue) return Forbid();
        var userId = currentUserId.Value;

        var sip = await _db.MutualFundSips.SingleOrDefaultAsync(s => s.Id == id && s.UserId == userId);
        if (sip is null) return NotFound();

        sip.Status = SipStatuses.Paused;
        sip.UpdatedAt = DateTime.UtcNow;

        if (sip.RecurringTransactionId.HasValue)
        {
            var recTx = await _db.RecurringTransactions.FindAsync(sip.RecurringTransactionId.Value);
            if (recTx is not null) recTx.IsActive = false;
        }

        await _db.SaveChangesAsync();
        TempData["Success"] = $"SIP '{sip.FundName} - {sip.SchemeName}' has been paused. Your existing units ({sip.TotalUnitsHeld:N4}) remain safe.";
        return RedirectToInvestments();
    }

    // POST: /Investments/ResumeSip/5
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ResumeSip(int id)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue) return Forbid();
        var userId = currentUserId.Value;

        var sip = await _db.MutualFundSips.SingleOrDefaultAsync(s => s.Id == id && s.UserId == userId);
        if (sip is null) return NotFound();

        sip.Status = SipStatuses.Active;
        sip.UpdatedAt = DateTime.UtcNow;

        if (sip.RecurringTransactionId.HasValue)
        {
            var recTx = await _db.RecurringTransactions.FindAsync(sip.RecurringTransactionId.Value);
            if (recTx is not null) recTx.IsActive = true;
        }

        await _db.SaveChangesAsync();
        TempData["Success"] = $"SIP '{sip.FundName} - {sip.SchemeName}' has been resumed.";
        return RedirectToInvestments();
    }

    // POST: /Investments/StopSip/5
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> StopSip(int id)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue) return Forbid();
        var userId = currentUserId.Value;

        var sip = await _db.MutualFundSips
            .Include(s => s.Installments)
            .SingleOrDefaultAsync(s => s.Id == id && s.UserId == userId);
        if (sip is null) return NotFound();

        sip.Status = SipStatuses.Stopped;
        sip.UpdatedAt = DateTime.UtcNow;

        foreach (var inst in sip.Installments.Where(i => i.PaymentStatus != InstallmentStatuses.Paid))
        {
            inst.PaymentStatus = InstallmentStatuses.Cancelled;
        }

        if (sip.RecurringTransactionId.HasValue)
        {
            var recTx = await _db.RecurringTransactions.FindAsync(sip.RecurringTransactionId.Value);
            if (recTx is not null) recTx.IsActive = false;
        }

        await _db.SaveChangesAsync();
        TempData["Success"] = $"Future installments for SIP '{sip.FundName}' stopped. Existing units ({sip.TotalUnitsHeld:N4}) and purchase history remain intact.";
        return RedirectToInvestments();
    }

    // POST: /Investments/DeleteSip/5
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteSip(int id)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue) return Forbid();
        var userId = currentUserId.Value;

        var sip = await _db.MutualFundSips
            .Include(s => s.Installments)
            .Include(s => s.Redemptions)
            .Include(s => s.Modifications)
            .SingleOrDefaultAsync(s => s.Id == id && s.UserId == userId);

        if (sip is null) return NotFound();

        using var dbTx = await _db.Database.BeginTransactionAsync();
        try
        {
            if (sip.RecurringTransactionId.HasValue)
            {
                var rec = await _db.RecurringTransactions.FindAsync(sip.RecurringTransactionId.Value);
                if (rec is not null) _db.RecurringTransactions.Remove(rec);
            }

            _db.SipModificationHistories.RemoveRange(sip.Modifications);
            _db.SipRedemptions.RemoveRange(sip.Redemptions);
            _db.SipInstallments.RemoveRange(sip.Installments);
            _db.MutualFundSips.Remove(sip);

            await _db.SaveChangesAsync();
            await dbTx.CommitAsync();

            TempData["Success"] = $"Mutual Fund SIP '{sip.FundName} - {sip.SchemeName}' deleted.";
        }
        catch (Exception ex)
        {
            await dbTx.RollbackAsync();
            _logger.LogError(ex, "Failed to delete SIP {SipId}", id);
            TempData["Error"] = "Failed to delete SIP.";
        }

        return RedirectToInvestments();
    }
}
