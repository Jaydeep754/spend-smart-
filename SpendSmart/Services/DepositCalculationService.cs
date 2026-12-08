using System;
using System.Collections.Generic;
using System.Linq;

namespace SpendSmart.Services;

public sealed class FdCalculationResult
{
    public decimal Principal { get; set; }
    public decimal AnnualInterestRate { get; set; }
    public decimal TenureYears { get; set; }
    public int TenureDays { get; set; }
    public string Method { get; set; } = "Compound"; // "Simple" or "Compound"
    public string? CompoundingFrequency { get; set; } // "Monthly", "Quarterly", "Half-Yearly", "Annually", or null
    public string PayoutFrequency { get; set; } = "At maturity"; // "At maturity", "Monthly payout", "Quarterly payout", etc.
    public decimal EstimatedGrossInterest { get; set; }
    public decimal EstimatedMaturityAmount { get; set; }
    public decimal PeriodicInterestPayout { get; set; }
    public int TotalPayoutsCount { get; set; }
    public string PayoutLabel { get; set; } = "";
    public bool IsEstimate { get; set; } = true;
}

public sealed class FdRedemptionResult
{
    public decimal OriginalPrincipal { get; set; }
    public decimal AnnualInterestRate { get; set; }
    public DateTime OpeningDate { get; set; }
    public DateTime ContractualMaturityDate { get; set; }
    public DateTime ActualRedemptionDate { get; set; }
    public int DaysHeld { get; set; }
    public decimal YearsHeld { get; set; }
    public bool IsPremature { get; set; }
    public decimal EstimatedInterestEarned { get; set; }
    public decimal InterestPreviouslyPaid { get; set; }
    public decimal PenaltyAmount { get; set; }
    public decimal TaxDeducted { get; set; }
    public decimal NetSettlementAmount { get; set; }
    public decimal ReturnedPrincipal { get; set; }
    public decimal ConfirmedInterestReceived { get; set; }
    public bool IsBankConfirmed { get; set; }
    public string Remarks { get; set; } = "";
}

public sealed class RdCalculationResult
{
    public decimal MonthlyInstallment { get; set; }
    public decimal? AnnualInterestRate { get; set; }
    public int TotalMonths { get; set; }
    public decimal TotalPrincipalExpected { get; set; }
    public string Method { get; set; } = "Compound"; // "Simple" or "Compound"
    public string? CompoundingFrequency { get; set; } // "Monthly", "Quarterly", etc.
    public string PayoutConvention { get; set; } = "At maturity";
    public decimal EstimatedGrossInterest { get; set; }
    public decimal EstimatedMaturityAmount { get; set; }
    public bool IsEstimate { get; set; } = true;
}

public sealed class RdEarlyClosureResult
{
    public decimal TotalPrincipalDeposited { get; set; }
    public int PaidInstallmentsCount { get; set; }
    public int UnpaidInstallmentsCount { get; set; }
    public DateTime OpeningDate { get; set; }
    public DateTime ContractualMaturityDate { get; set; }
    public DateTime ActualClosureDate { get; set; }
    public bool IsPremature { get; set; }
    public decimal EstimatedInterestEarned { get; set; }
    public decimal InterestPreviouslyPaid { get; set; }
    public decimal PenaltyAmount { get; set; }
    public decimal TaxDeducted { get; set; }
    public decimal NetSettlementAmount { get; set; }
    public decimal ReturnedPrincipal { get; set; }
    public decimal ConfirmedInterestReceived { get; set; }
    public bool IsBankConfirmed { get; set; }
    public string Remarks { get; set; } = "";
}

public static class DepositCalculationService
{
    /// <summary>
    /// Normalizes and validates the compounding frequency based on the chosen interest method.
    /// If Simple Interest is chosen, compounding frequency MUST be null.
    /// If Compound Interest is chosen, compounding frequency MUST be a supported period.
    /// </summary>
    public static string? NormalizeCompoundingFrequency(string? method, string? frequency)
    {
        if (string.Equals(method, "Simple", StringComparison.OrdinalIgnoreCase))
        {
            return null; // Simple interest has no compounding frequency
        }

        var freq = frequency?.Trim();
        if (string.IsNullOrWhiteSpace(freq)) return "Quarterly"; // Standard banking default

        if (freq.StartsWith("Month", StringComparison.OrdinalIgnoreCase)) return "Monthly";
        if (freq.StartsWith("Quart", StringComparison.OrdinalIgnoreCase)) return "Quarterly";
        if (freq.StartsWith("Half", StringComparison.OrdinalIgnoreCase)) return "Half-Yearly";
        if (freq.StartsWith("Year", StringComparison.OrdinalIgnoreCase) || freq.StartsWith("Annual", StringComparison.OrdinalIgnoreCase)) return "Annually";

        return "Quarterly";
    }

    public static int GetPeriodsPerYear(string? frequency)
    {
        return frequency?.Trim().ToLowerInvariant() switch
        {
            "monthly" => 12,
            "quarterly" => 4,
            "half-yearly" or "half-year" or "halfyearly" => 2,
            "annually" or "yearly" => 1,
            _ => 4
        };
    }

    public static int GetPayoutPeriodsPerYear(string? payoutFrequency)
    {
        var pf = payoutFrequency?.Trim().ToLowerInvariant() ?? "at maturity";
        if (pf.Contains("month")) return 12;
        if (pf.Contains("quart")) return 4;
        if (pf.Contains("half")) return 2;
        if (pf.Contains("year") || pf.Contains("annual")) return 1;
        return 0; // At maturity
    }

    /// <summary>
    /// Calculates contractual or estimated FD maturity amount, interest, and periodic payouts.
    /// </summary>
    public static FdCalculationResult CalculateFdEstimate(
        decimal principal,
        decimal annualRate,
        DateTime openingDate,
        DateTime maturityDate,
        string? method,
        string? compoundingFrequency,
        string? payoutFrequency)
    {
        var cleanMethod = string.Equals(method, "Simple", StringComparison.OrdinalIgnoreCase) ? "Simple" : "Compound";
        var cleanCompFreq = NormalizeCompoundingFrequency(cleanMethod, compoundingFrequency);
        var cleanPayout = string.IsNullOrWhiteSpace(payoutFrequency) ? "At maturity" : payoutFrequency.Trim();

        var days = (int)Math.Max(0, (maturityDate.Date - openingDate.Date).TotalDays);
        var tenureYears = (decimal)days / 365.25m;

        var result = new FdCalculationResult
        {
            Principal = principal,
            AnnualInterestRate = annualRate,
            TenureYears = Math.Round(tenureYears, 4),
            TenureDays = days,
            Method = cleanMethod,
            CompoundingFrequency = cleanCompFreq,
            PayoutFrequency = cleanPayout,
            IsEstimate = true
        };

        if (principal <= 0 || annualRate < 0 || days <= 0)
        {
            result.EstimatedMaturityAmount = principal;
            result.EstimatedGrossInterest = 0m;
            return result;
        }

        var payoutPerYear = GetPayoutPeriodsPerYear(cleanPayout);

        if (cleanMethod == "Simple")
        {
            // Simple interest: I = P * (r/100) * t
            var rateDec = annualRate / 100m;
            var grossInterest = Math.Round(principal * rateDec * tenureYears, 2);
            result.EstimatedGrossInterest = grossInterest;

            if (payoutPerYear == 0) // At maturity
            {
                result.EstimatedMaturityAmount = principal + grossInterest;
                result.PeriodicInterestPayout = 0m;
                result.TotalPayoutsCount = 0;
                result.PayoutLabel = "Lump sum payout at contractual maturity";
            }
            else // Periodic payout
            {
                result.PeriodicInterestPayout = Math.Round(principal * (rateDec / payoutPerYear), 2);
                result.TotalPayoutsCount = (int)Math.Max(1, Math.Round(tenureYears * payoutPerYear));
                result.EstimatedMaturityAmount = principal; // Principal returned at maturity, interest paid periodically
                result.PayoutLabel = $"₹{result.PeriodicInterestPayout:N2} paid {cleanPayout.ToLowerInvariant()}";
            }
        }
        else // Compound Interest
        {
            var n = (double)GetPeriodsPerYear(cleanCompFreq);
            var r = (double)(annualRate / 100m);
            var t = (double)tenureYears;

            if (payoutPerYear == 0) // Cumulative compounding: interest reinvested into principal
            {
                // A = P * (1 + r/n)^(n*t)
                var maturityDouble = (double)principal * Math.Pow(1.0 + (r / n), n * t);
                var maturityAmount = Math.Round((decimal)maturityDouble, 2);
                result.EstimatedMaturityAmount = maturityAmount;
                result.EstimatedGrossInterest = Math.Max(0m, maturityAmount - principal);
                result.PeriodicInterestPayout = 0m;
                result.TotalPayoutsCount = 0;
                result.PayoutLabel = $"Compounded {cleanCompFreq?.ToLowerInvariant()} and paid at maturity";
            }
            else // Periodic payout: interest paid out and NOT added to principal
            {
                // In non-cumulative deposits, periodic payout is based on annual rate divided by payout frequency
                var rateDec = annualRate / 100m;
                result.PeriodicInterestPayout = Math.Round(principal * (rateDec / payoutPerYear), 2);
                result.TotalPayoutsCount = (int)Math.Max(1, Math.Round(tenureYears * payoutPerYear));
                result.EstimatedGrossInterest = result.PeriodicInterestPayout * result.TotalPayoutsCount;
                result.EstimatedMaturityAmount = principal; // Principal returned at maturity
                result.PayoutLabel = $"₹{result.PeriodicInterestPayout:N2} paid {cleanPayout.ToLowerInvariant()} (interest not compounded/reinvested)";
            }
        }

        return result;
    }

    /// <summary>
    /// Calculates actual or premature redemption settlement for a Fixed Deposit.
    /// Distinguishes returned principal, confirmed interest, penalties, and tax.
    /// </summary>
    public static FdRedemptionResult CalculateFdPrematureRedemption(
        decimal principal,
        decimal annualRate,
        DateTime openingDate,
        DateTime contractualMaturityDate,
        DateTime actualRedemptionDate,
        string? method,
        string? compoundingFrequency,
        string? payoutFrequency,
        decimal? prematurePenaltyRate,
        decimal interestPreviouslyPaid,
        decimal? manualPenalty,
        decimal? manualTds,
        decimal? bankConfirmedSettlement)
    {
        var daysHeld = (int)Math.Max(0, (actualRedemptionDate.Date - openingDate.Date).TotalDays);
        var yearsHeld = (decimal)daysHeld / 365.25m;
        var isPremature = actualRedemptionDate.Date < contractualMaturityDate.Date;

        var cleanMethod = string.Equals(method, "Simple", StringComparison.OrdinalIgnoreCase) ? "Simple" : "Compound";
        var cleanCompFreq = NormalizeCompoundingFrequency(cleanMethod, compoundingFrequency);
        var cleanPayout = string.IsNullOrWhiteSpace(payoutFrequency) ? "At maturity" : payoutFrequency.Trim();

        var result = new FdRedemptionResult
        {
            OriginalPrincipal = principal,
            AnnualInterestRate = annualRate,
            OpeningDate = openingDate,
            ContractualMaturityDate = contractualMaturityDate,
            ActualRedemptionDate = actualRedemptionDate,
            DaysHeld = daysHeld,
            YearsHeld = Math.Round(yearsHeld, 4),
            IsPremature = isPremature,
            InterestPreviouslyPaid = Math.Max(0m, interestPreviouslyPaid),
            PenaltyAmount = manualPenalty ?? 0m,
            TaxDeducted = manualTds ?? 0m,
            IsBankConfirmed = bankConfirmedSettlement.HasValue
        };

        if (bankConfirmedSettlement.HasValue)
        {
            // Bank confirmed settlement takes precedence as actual settlement
            var netAmount = Math.Max(0m, bankConfirmedSettlement.Value);
            result.NetSettlementAmount = netAmount;
            result.ReturnedPrincipal = Math.Min(principal, netAmount);
            result.ConfirmedInterestReceived = Math.Max(0m, netAmount - result.ReturnedPrincipal);
            result.EstimatedInterestEarned = result.ConfirmedInterestReceived + result.InterestPreviouslyPaid;
            result.Remarks = $"Settled with bank-confirmed settlement amount of ₹{netAmount:N2}.";
            return result;
        }

        // Calculate holding period interest
        var penaltyRate = (isPremature && prematurePenaltyRate.HasValue) ? prematurePenaltyRate.Value : 0m;
        var effectiveRate = Math.Max(0m, annualRate - penaltyRate);

        decimal grossInterestEarned;
        if (cleanMethod == "Simple")
        {
            grossInterestEarned = Math.Round(principal * (effectiveRate / 100m) * yearsHeld, 2);
        }
        else // Compound
        {
            var payoutPerYear = GetPayoutPeriodsPerYear(cleanPayout);
            if (payoutPerYear == 0) // Reinvested compounding
            {
                var n = (double)GetPeriodsPerYear(cleanCompFreq);
                var r = (double)(effectiveRate / 100m);
                var t = (double)yearsHeld;
                var maturityDouble = (double)principal * Math.Pow(1.0 + (r / n), n * t);
                grossInterestEarned = Math.Round(Math.Max(0m, (decimal)maturityDouble - principal), 2);
            }
            else // Periodic payout
            {
                grossInterestEarned = Math.Round(principal * (effectiveRate / 100m) * yearsHeld, 2);
            }
        }

        result.EstimatedInterestEarned = grossInterestEarned;
        var unpaidInterest = Math.Max(0m, grossInterestEarned - result.InterestPreviouslyPaid);

        // Net settlement = Principal + Unpaid Interest - Penalty - TDS
        var netCalculated = principal + unpaidInterest - result.PenaltyAmount - result.TaxDeducted;
        result.NetSettlementAmount = Math.Max(0m, Math.Round(netCalculated, 2));

        result.ReturnedPrincipal = Math.Min(principal, result.NetSettlementAmount);
        result.ConfirmedInterestReceived = Math.Max(0m, result.NetSettlementAmount - result.ReturnedPrincipal);

        result.Remarks = isPremature
            ? $"Premature redemption after {daysHeld} days ({yearsHeld:N2} years). Holding rate applied: {effectiveRate:N2}% p.a."
            : $"Contractual maturity settlement after full tenure of {daysHeld} days.";

        return result;
    }

    /// <summary>
    /// Calculates estimated maturity amount and interest for a Recurring Deposit across its scheduled tenure.
    /// Accounts for the distinct deposit timing of each installment.
    /// </summary>
    public static RdCalculationResult CalculateRdEstimate(
        decimal monthlyInstallment,
        decimal? annualRate,
        int totalMonths,
        string? method,
        string? compoundingFrequency,
        string? payoutConvention)
    {
        var cleanMethod = string.Equals(method, "Simple", StringComparison.OrdinalIgnoreCase) ? "Simple" : "Compound";
        var cleanCompFreq = NormalizeCompoundingFrequency(cleanMethod, compoundingFrequency);
        var cleanPayout = string.IsNullOrWhiteSpace(payoutConvention) ? "At maturity" : payoutConvention.Trim();

        var totalPrincipalExpected = monthlyInstallment * totalMonths;

        var result = new RdCalculationResult
        {
            MonthlyInstallment = monthlyInstallment,
            AnnualInterestRate = annualRate,
            TotalMonths = totalMonths,
            TotalPrincipalExpected = totalPrincipalExpected,
            Method = cleanMethod,
            CompoundingFrequency = cleanCompFreq,
            PayoutConvention = cleanPayout,
            IsEstimate = true
        };

        if (monthlyInstallment <= 0 || !annualRate.HasValue || annualRate.Value <= 0 || totalMonths <= 0)
        {
            result.EstimatedMaturityAmount = totalPrincipalExpected;
            result.EstimatedGrossInterest = 0m;
            return result;
        }

        var rate = annualRate.Value;

        if (cleanMethod == "Simple")
        {
            // Simple Interest RD: Each monthly installment i stays for (totalMonths - i + 1) months
            // Total Interest = sum_{i=1}^M [ P * (r/100) * (M - i + 1) / 12 ]
            // Sum formula: P * (r/100) * M*(M + 1) / 24
            var rDec = rate / 100m;
            var sumQuartersOrMonths = (decimal)totalMonths * (totalMonths + 1) / 24m;
            var grossInterest = Math.Round(monthlyInstallment * rDec * sumQuartersOrMonths, 2);

            result.EstimatedGrossInterest = grossInterest;
            result.EstimatedMaturityAmount = totalPrincipalExpected + grossInterest;
        }
        else // Compound Interest RD
        {
            // Periodic compounding: Indian banking standard compounds quarterly (n = 4) or per selected frequency
            var n = (double)GetPeriodsPerYear(cleanCompFreq);
            var r = (double)(rate / 100m);
            var p = (double)monthlyInstallment;

            var maturitySum = 0.0;
            for (int i = 1; i <= totalMonths; i++)
            {
                // Months remaining for installment i
                var monthsRemaining = totalMonths - i + 1;
                var t = (double)monthsRemaining / 12.0;
                var installmentMaturity = p * Math.Pow(1.0 + (r / n), n * t);
                maturitySum += installmentMaturity;
            }

            var maturityAmount = Math.Round((decimal)maturitySum, 2);
            result.EstimatedMaturityAmount = maturityAmount;
            result.EstimatedGrossInterest = Math.Max(0m, maturityAmount - totalPrincipalExpected);
        }

        return result;
    }

    /// <summary>
    /// Calculates early closure or actual maturity settlement for a Recurring Deposit.
    /// Only installments ACTUALLY PAID receive interest. Unpaid future installments are never counted.
    /// </summary>
    public static RdEarlyClosureResult CalculateRdEarlyClosure(
        IEnumerable<(decimal Amount, DateTime DueDate)> paidInstallments,
        int totalExpectedInstallments,
        decimal? annualRate,
        DateTime openingDate,
        DateTime contractualMaturityDate,
        DateTime actualClosureDate,
        string? method,
        string? compoundingFrequency,
        decimal? prematurePenaltyRate,
        decimal interestPreviouslyPaid,
        decimal? manualPenalty,
        decimal? manualTds,
        decimal? bankConfirmedSettlement)
    {
        var paidList = paidInstallments.ToList();
        var totalPrincipalPaid = paidList.Sum(x => x.Amount);
        var paidCount = paidList.Count;
        var unpaidCount = Math.Max(0, totalExpectedInstallments - paidCount);
        var isPremature = actualClosureDate.Date < contractualMaturityDate.Date;

        var cleanMethod = string.Equals(method, "Simple", StringComparison.OrdinalIgnoreCase) ? "Simple" : "Compound";
        var cleanCompFreq = NormalizeCompoundingFrequency(cleanMethod, compoundingFrequency);

        var result = new RdEarlyClosureResult
        {
            TotalPrincipalDeposited = totalPrincipalPaid,
            PaidInstallmentsCount = paidCount,
            UnpaidInstallmentsCount = unpaidCount,
            OpeningDate = openingDate,
            ContractualMaturityDate = contractualMaturityDate,
            ActualClosureDate = actualClosureDate,
            IsPremature = isPremature,
            InterestPreviouslyPaid = Math.Max(0m, interestPreviouslyPaid),
            PenaltyAmount = manualPenalty ?? 0m,
            TaxDeducted = manualTds ?? 0m,
            IsBankConfirmed = bankConfirmedSettlement.HasValue
        };

        if (bankConfirmedSettlement.HasValue)
        {
            var netAmount = Math.Max(0m, bankConfirmedSettlement.Value);
            result.NetSettlementAmount = netAmount;
            result.ReturnedPrincipal = Math.Min(totalPrincipalPaid, netAmount);
            result.ConfirmedInterestReceived = Math.Max(0m, netAmount - result.ReturnedPrincipal);
            result.EstimatedInterestEarned = result.ConfirmedInterestReceived + result.InterestPreviouslyPaid;
            result.Remarks = $"Settled with bank-confirmed settlement amount of ₹{netAmount:N2}.";
            return result;
        }

        var rate = annualRate ?? 0m;
        var penaltyRate = (isPremature && prematurePenaltyRate.HasValue) ? prematurePenaltyRate.Value : 0m;
        var effectiveRate = Math.Max(0m, rate - penaltyRate);

        decimal totalInterestEarned = 0m;

        if (effectiveRate > 0 && paidList.Count > 0)
        {
            if (cleanMethod == "Simple")
            {
                var rDec = effectiveRate / 100m;
                foreach (var inst in paidList)
                {
                    var daysInvested = Math.Max(0, (actualClosureDate.Date - inst.DueDate.Date).TotalDays);
                    var yearsInvested = (decimal)daysInvested / 365.25m;
                    totalInterestEarned += inst.Amount * rDec * yearsInvested;
                }
            }
            else // Compound
            {
                var n = (double)GetPeriodsPerYear(cleanCompFreq);
                var r = (double)(effectiveRate / 100m);

                foreach (var inst in paidList)
                {
                    var daysInvested = Math.Max(0, (actualClosureDate.Date - inst.DueDate.Date).TotalDays);
                    var yearsInvested = (double)daysInvested / 365.25;
                    var p = (double)inst.Amount;
                    var val = p * Math.Pow(1.0 + (r / n), n * yearsInvested);
                    totalInterestEarned += Math.Max(0m, (decimal)val - inst.Amount);
                }
            }
        }

        totalInterestEarned = Math.Round(totalInterestEarned, 2);
        result.EstimatedInterestEarned = totalInterestEarned;

        var unpaidInterest = Math.Max(0m, totalInterestEarned - result.InterestPreviouslyPaid);
        var netCalculated = totalPrincipalPaid + unpaidInterest - result.PenaltyAmount - result.TaxDeducted;
        result.NetSettlementAmount = Math.Max(0m, Math.Round(netCalculated, 2));

        result.ReturnedPrincipal = Math.Min(totalPrincipalPaid, result.NetSettlementAmount);
        result.ConfirmedInterestReceived = Math.Max(0m, result.NetSettlementAmount - result.ReturnedPrincipal);

        result.Remarks = isPremature
            ? $"Premature closure. {paidCount} installments paid (₹{totalPrincipalPaid:N2}). Effective rate applied: {effectiveRate:N2}% p.a."
            : $"Contractual maturity settlement for {paidCount} installments.";

        return result;
    }
}
