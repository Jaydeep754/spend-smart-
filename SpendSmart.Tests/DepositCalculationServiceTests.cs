using SpendSmart.Services;

namespace SpendSmart.Tests;

// Expected numbers were computed independently (Python) from the textbook formulas:
// FD compound  A = P(1 + r/n)^(n t),   FD simple  I = P r t,   t = days / 365.25
// RD simple    I = P r M(M+1)/24,       RD compound = sum over installments of P(1 + r/n)^(n * monthsLeft/12)
public sealed class DepositCalculationServiceTests
{
    private static readonly DateTime Jan1 = new(2026, 1, 1);
    private static readonly DateTime NextJan1 = new(2027, 1, 1);

    [Theory]
    [InlineData("Simple", "Monthly", null)]
    [InlineData("simple", null, null)]
    [InlineData("Compound", null, "Quarterly")]
    [InlineData("Compound", "  ", "Quarterly")]
    [InlineData("Compound", "monthly", "Monthly")]
    [InlineData("Compound", "Quarterly", "Quarterly")]
    [InlineData("Compound", "Half-Yearly", "Half-Yearly")]
    [InlineData("Compound", "Yearly", "Annually")]
    [InlineData("Compound", "Annually", "Annually")]
    [InlineData("Compound", "Fortnightly", "Quarterly")]
    [InlineData(null, "Monthly", "Monthly")]
    public void NormalizeCompoundingFrequency(string? method, string? frequency, string? expected) =>
        Assert.Equal(expected, DepositCalculationService.NormalizeCompoundingFrequency(method, frequency));

    [Theory]
    [InlineData("Monthly", 12)]
    [InlineData("Quarterly", 4)]
    [InlineData("Half-Yearly", 2)]
    [InlineData("Annually", 1)]
    [InlineData("Yearly", 1)]
    [InlineData(null, 4)]
    [InlineData("weird", 4)]
    public void GetPeriodsPerYear(string? frequency, int expected) =>
        Assert.Equal(expected, DepositCalculationService.GetPeriodsPerYear(frequency));

    [Theory]
    [InlineData("At maturity", 0)]
    [InlineData(null, 0)]
    [InlineData("Monthly payout", 12)]
    [InlineData("Quarterly payout", 4)]
    [InlineData("Half-yearly payout", 2)]
    [InlineData("Annual payout", 1)]
    public void GetPayoutPeriodsPerYear(string? payout, int expected) =>
        Assert.Equal(expected, DepositCalculationService.GetPayoutPeriodsPerYear(payout));

    [Fact]
    public void Fd_compound_quarterly_paid_at_maturity()
    {
        var r = DepositCalculationService.CalculateFdEstimate(100000m, 7m, Jan1, NextJan1, "Compound", "Quarterly", "At maturity");

        Assert.Equal(365, r.TenureDays);
        Assert.Equal(107180.81m, r.EstimatedMaturityAmount);
        Assert.Equal(7180.81m, r.EstimatedGrossInterest);
        Assert.Equal(0, r.TotalPayoutsCount);
        Assert.Equal("Quarterly", r.CompoundingFrequency);
    }

    [Fact]
    public void Fd_simple_paid_at_maturity()
    {
        var r = DepositCalculationService.CalculateFdEstimate(100000m, 7m, Jan1, NextJan1, "Simple", "Monthly", null);

        Assert.Equal("Simple", r.Method);
        Assert.Null(r.CompoundingFrequency);
        Assert.Equal(6995.21m, r.EstimatedGrossInterest);
        Assert.Equal(106995.21m, r.EstimatedMaturityAmount);
    }

    [Fact]
    public void Fd_with_monthly_payout_returns_only_principal_at_maturity()
    {
        var r = DepositCalculationService.CalculateFdEstimate(120000m, 6m, Jan1, NextJan1, "Simple", null, "Monthly payout");

        Assert.Equal(600m, r.PeriodicInterestPayout);
        Assert.Equal(12, r.TotalPayoutsCount);
        Assert.Equal(120000m, r.EstimatedMaturityAmount);
    }

    [Fact]
    public void Fd_compound_with_quarterly_payout_does_not_reinvest_interest()
    {
        var r = DepositCalculationService.CalculateFdEstimate(100000m, 8m, Jan1, NextJan1, "Compound", "Quarterly", "Quarterly payout");

        Assert.Equal(2000m, r.PeriodicInterestPayout);
        Assert.Equal(4, r.TotalPayoutsCount);
        Assert.Equal(8000m, r.EstimatedGrossInterest);
        Assert.Equal(100000m, r.EstimatedMaturityAmount);
    }

    [Theory]
    [InlineData(0, 7, 0)]       // no principal
    [InlineData(1000, -1, 0)]   // negative rate
    [InlineData(1000, 7, -10)]  // maturity before opening
    public void Fd_invalid_inputs_give_principal_back_with_no_interest(int principal, int rate, int tenureShiftDays)
    {
        var r = DepositCalculationService.CalculateFdEstimate(principal, rate, Jan1, Jan1.AddDays(tenureShiftDays), "Compound", "Quarterly", null);

        Assert.Equal(principal, r.EstimatedMaturityAmount);
        Assert.Equal(0m, r.EstimatedGrossInterest);
    }

    [Fact]
    public void Fd_premature_redemption_applies_penalty_rate_and_deductions()
    {
        // Held 181 days at 8% - 1% penalty = 7%, compounded quarterly.
        var r = DepositCalculationService.CalculateFdPrematureRedemption(
            100000m, 8m, Jan1, NextJan1, new DateTime(2026, 7, 1), "Compound", "Quarterly", "At maturity",
            prematurePenaltyRate: 1m, interestPreviouslyPaid: 0m, manualPenalty: 100m, manualTds: 50m, bankConfirmedSettlement: null);

        Assert.True(r.IsPremature);
        Assert.Equal(181, r.DaysHeld);
        Assert.Equal(3498.67m, r.EstimatedInterestEarned);
        Assert.Equal(100000m + 3498.67m - 100m - 50m, r.NetSettlementAmount);
        Assert.Equal(100000m, r.ReturnedPrincipal);
        Assert.Equal(3348.67m, r.ConfirmedInterestReceived);
    }

    [Fact]
    public void Fd_redemption_at_maturity_ignores_penalty_rate()
    {
        var r = DepositCalculationService.CalculateFdPrematureRedemption(
            100000m, 7m, Jan1, NextJan1, NextJan1, "Compound", "Quarterly", null,
            prematurePenaltyRate: 1m, interestPreviouslyPaid: 0m, manualPenalty: null, manualTds: null, bankConfirmedSettlement: null);

        Assert.False(r.IsPremature);
        Assert.Equal(7180.81m, r.EstimatedInterestEarned);
        Assert.Equal(107180.81m, r.NetSettlementAmount);
    }

    [Fact]
    public void Fd_redemption_subtracts_interest_already_paid_out()
    {
        var r = DepositCalculationService.CalculateFdPrematureRedemption(
            100000m, 7m, Jan1, NextJan1, NextJan1, "Compound", "Quarterly", null,
            prematurePenaltyRate: null, interestPreviouslyPaid: 7000m, manualPenalty: null, manualTds: null, bankConfirmedSettlement: null);

        Assert.Equal(100180.81m, r.NetSettlementAmount);
    }

    [Fact]
    public void Fd_bank_confirmed_settlement_wins_over_calculation()
    {
        var r = DepositCalculationService.CalculateFdPrematureRedemption(
            50000m, 7m, Jan1, NextJan1, new DateTime(2026, 3, 1), "Compound", "Quarterly", null,
            prematurePenaltyRate: 1m, interestPreviouslyPaid: 0m, manualPenalty: null, manualTds: null, bankConfirmedSettlement: 50500m);

        Assert.True(r.IsBankConfirmed);
        Assert.Equal(50500m, r.NetSettlementAmount);
        Assert.Equal(50000m, r.ReturnedPrincipal);
        Assert.Equal(500m, r.ConfirmedInterestReceived);
    }

    [Fact]
    public void Fd_bank_settlement_below_principal_is_all_principal()
    {
        var r = DepositCalculationService.CalculateFdPrematureRedemption(
            50000m, 7m, Jan1, NextJan1, new DateTime(2026, 3, 1), "Simple", null, null,
            null, 0m, null, null, bankConfirmedSettlement: 49000m);

        Assert.Equal(49000m, r.ReturnedPrincipal);
        Assert.Equal(0m, r.ConfirmedInterestReceived);
    }

    [Fact]
    public void Rd_simple_interest()
    {
        var r = DepositCalculationService.CalculateRdEstimate(1000m, 7m, 12, "Simple", "Quarterly", null);

        Assert.Equal(12000m, r.TotalPrincipalExpected);
        Assert.Equal(455m, r.EstimatedGrossInterest);
        Assert.Equal(12455m, r.EstimatedMaturityAmount);
        Assert.Null(r.CompoundingFrequency);
    }

    [Fact]
    public void Rd_compound_quarterly()
    {
        var r = DepositCalculationService.CalculateRdEstimate(1000m, 7m, 12, "Compound", "Quarterly", null);

        Assert.Equal(12462.13m, r.EstimatedMaturityAmount);
        Assert.Equal(462.13m, r.EstimatedGrossInterest);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public void Rd_without_rate_matures_at_principal(int? rate)
    {
        var r = DepositCalculationService.CalculateRdEstimate(500m, rate, 10, "Compound", null, null);

        Assert.Equal(5000m, r.EstimatedMaturityAmount);
        Assert.Equal(0m, r.EstimatedGrossInterest);
    }

    [Fact]
    public void Rd_early_closure_pays_interest_only_on_paid_installments()
    {
        var paid = new[] { (1000m, Jan1), (1000m, new DateTime(2026, 2, 1)), (1000m, new DateTime(2026, 3, 1)) };

        var r = DepositCalculationService.CalculateRdEarlyClosure(
            paid, totalExpectedInstallments: 12, annualRate: 6m, Jan1, NextJan1, new DateTime(2026, 4, 1),
            "Simple", null, prematurePenaltyRate: null, interestPreviouslyPaid: 0m, manualPenalty: null, manualTds: null, bankConfirmedSettlement: null);

        Assert.True(r.IsPremature);
        Assert.Equal(3, r.PaidInstallmentsCount);
        Assert.Equal(9, r.UnpaidInstallmentsCount);
        Assert.Equal(3000m, r.TotalPrincipalDeposited);
        Assert.Equal(29.57m, r.EstimatedInterestEarned);
        Assert.Equal(3029.57m, r.NetSettlementAmount);
        Assert.Equal(3000m, r.ReturnedPrincipal);
        Assert.Equal(29.57m, r.ConfirmedInterestReceived);
    }

    [Fact]
    public void Rd_early_closure_penalty_can_remove_all_interest()
    {
        var paid = new[] { (1000m, Jan1) };

        var r = DepositCalculationService.CalculateRdEarlyClosure(
            paid, 12, annualRate: 1m, Jan1, NextJan1, new DateTime(2026, 6, 1),
            "Compound", "Quarterly", prematurePenaltyRate: 2m, interestPreviouslyPaid: 0m, manualPenalty: null, manualTds: null, bankConfirmedSettlement: null);

        Assert.Equal(0m, r.EstimatedInterestEarned);
        Assert.Equal(1000m, r.NetSettlementAmount);
    }

    [Fact]
    public void Rd_early_closure_with_no_paid_installments_settles_to_zero()
    {
        var r = DepositCalculationService.CalculateRdEarlyClosure(
            Array.Empty<(decimal, DateTime)>(), 12, 7m, Jan1, NextJan1, new DateTime(2026, 2, 1),
            "Compound", "Quarterly", null, 0m, null, null, null);

        Assert.Equal(0m, r.NetSettlementAmount);
        Assert.Equal(12, r.UnpaidInstallmentsCount);
    }

    [Fact]
    public void Rd_closure_bank_confirmed_settlement_wins()
    {
        var paid = new[] { (2000m, Jan1), (2000m, new DateTime(2026, 2, 1)) };

        var r = DepositCalculationService.CalculateRdEarlyClosure(
            paid, 12, 7m, Jan1, NextJan1, new DateTime(2026, 3, 1),
            "Compound", "Quarterly", null, 0m, null, null, bankConfirmedSettlement: 4020m);

        Assert.True(r.IsBankConfirmed);
        Assert.Equal(4000m, r.ReturnedPrincipal);
        Assert.Equal(20m, r.ConfirmedInterestReceived);
    }
}
