using FamilyFinance.Domain.Calculators;
using FamilyFinance.Domain.Common;

namespace FamilyFinance.Domain.Tests;

public sealed class CalculatorsTests
{
    [Fact]
    public void CompoundGrowth_WithoutReturn_IsJustWhatWasPaidIn()
    {
        var projection = CompoundGrowth.Project(start: 1_000m, monthly: 100m, annualRatePercent: 0m, years: 2);

        Assert.Equal(2, projection.Years.Count);
        Assert.Equal(3_400m, projection.Final.Contributed);
        Assert.Equal(3_400m, projection.Final.Value);
        Assert.Equal(0m, projection.Final.Growth);
    }

    [Fact]
    public void CompoundGrowth_CompoundsMonthly()
    {
        var projection = CompoundGrowth.Project(start: 10_000m, monthly: 0m, annualRatePercent: 12m, years: 1);

        // 10 000 × 1.01^12
        Assert.Equal(11_268.25m, projection.Final.Value);
        Assert.Equal(1_268.25m, projection.Final.Growth);
    }

    [Fact]
    public void CompoundGrowth_RejectsAnImpossibleHorizon() =>
        Assert.Throws<DomainException>(() => CompoundGrowth.Project(0m, 100m, 7m, 0));

    [Fact]
    public void Loan_Annuity_MatchesTheStandardFormula()
    {
        var loan = LoanPlan.Annuity(principal: 100_000m, annualRatePercent: 3m, months: 360);

        Assert.Equal(421.60m, loan.MonthlyPayment);
        Assert.Equal(51_776m, decimal.Round(loan.TotalInterest));
    }

    [Fact]
    public void Loan_WithoutInterest_SplitsThePrincipal()
    {
        var loan = LoanPlan.Annuity(1_200m, 0m, 12);

        Assert.Equal(100m, loan.MonthlyPayment);
        Assert.Equal(0m, loan.TotalInterest);
    }

    [Fact]
    public void RentalYield_SubtractsCostsForTheNetYieldAndPayback()
    {
        // A 60 000 € flat let for 360 €/month with about 767 € of yearly costs.
        var flat = RentalYield.Of(price: 60_000m, monthlyRent: 360m, yearlyCosts: 767m);

        Assert.Equal(7.2m, flat.GrossYieldPercent);
        Assert.Equal(5.92m, decimal.Round(flat.NetYieldPercent, 2));
        Assert.Equal(16.9m, decimal.Round(flat.PaybackYears!.Value, 1));
        Assert.True(flat.IsGood);
    }

    [Fact]
    public void RentalYield_WithoutNetIncome_NeverPaysBack() =>
        Assert.Null(RentalYield.Of(50_000m, 100m, 1_500m).PaybackYears);

    [Fact]
    public void AnnualizedReturn_ScalesTheProfitToAYear() =>
        // 50 € on 1 000 € in 73 days is 5 % in a fifth of a year, so 25 % a year.
        Assert.Equal(25m, AnnualizedReturn.Percent(invested: 1_000m, profit: 50m, days: 73));
}

public sealed class WithdrawalRateTests
{
    [Fact]
    public void CapitalFor_AtFourPercent_IsTwentyFiveYearsOfSpending() =>
        Assert.Equal(300_000m, WithdrawalRate.CapitalFor(monthlyIncome: 1_000m, ratePercent: 4m));

    [Fact]
    public void MonthlyIncomeFrom_IsTheInverse() =>
        Assert.Equal(1_000m, WithdrawalRate.MonthlyIncomeFrom(capital: 300_000m, ratePercent: 4m));
}
