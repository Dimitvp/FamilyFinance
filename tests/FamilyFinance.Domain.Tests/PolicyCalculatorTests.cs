using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Insurance;

namespace FamilyFinance.Domain.Tests;

/// <summary>Invented policy with the same structure as a unit-linked life insurance.</summary>
public sealed class PolicyCalculatorTests
{
    private static readonly PolicyTerms Terms = new(10m, 5m, 1m, 3, [100m, 50m, 20m], 1m, []);

    private static InsurancePolicy Policy(decimal sumInsured = 0m) =>
        new(Guid.NewGuid(), Ownership.Shared, "1/1", "Insurer", new DateOnly(2020, 1, 1), 10, 100m, 4, sumInsured, Terms, Valuation(1000m));

    private static PolicyValuation Valuation(decimal fundValue, decimal cash = 0m, DateOnly? asOf = null) =>
        new(asOf ?? new DateOnly(2022, 6, 15), cash, [new FundHolding("Fund", null, fundValue / 10m, 10m)]);

    [Theory]
    [InlineData("2020-01-01", 1)]
    [InlineData("2020-03-31", 1)]
    [InlineData("2020-04-01", 2)]
    [InlineData("2029-10-01", 40)]
    [InlineData("2035-01-01", 40)]
    public void InstalmentsDue_CountsDueDatesSoFar(string date, int expected) =>
        Assert.Equal(expected, PolicyCalculator.InstalmentsDue(Policy(), DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void Surrender_InEarlyYear_TakesTheFeeFromUnitsOnly()
    {
        // Year 3 → 20 % of the units; cash is returned in full.
        var estimate = PolicyCalculator.Surrender(Policy(), Valuation(1000m, cash: 50m), new DateOnly(2022, 6, 15));

        Assert.Equal(3, estimate.InsuranceYear);
        Assert.Equal(200m, estimate.Fee);
        Assert.Equal(850m, estimate.Value);
    }

    [Fact]
    public void Surrender_AfterTheFeeYears_OnlyTakesTheAdminPercent()
    {
        var estimate = PolicyCalculator.Surrender(Policy(), Valuation(1000m), new DateOnly(2023, 1, 1));

        Assert.Equal(4, estimate.InsuranceYear);
        Assert.Equal(1m, estimate.FeePercent);
        Assert.Equal(990m, estimate.Value);
    }

    [Fact]
    public void Project_WithoutReturn_AddsInstalmentsAndTakesAnniversaryCharges()
    {
        // From mid-2022 to 2023-01-01: instalments on 1 Jul and 1 Oct (+200), then 2023-01-01 closes year 3:
        // admin 5 % of 1200 = 60, fixed fee 10, and the instalment due that day (+100).
        var projection = PolicyCalculator.Project(Policy(), Valuation(1000m), new DateOnly(2023, 1, 1), 0m);

        Assert.Equal(300m, projection.Paid);
        Assert.Equal(70m, projection.Charges);
        Assert.Equal(1230m, projection.Value);
    }

    [Fact]
    public void Project_ChargesRiskPremiumOnTheSumAtRisk()
    {
        var policy = new InsurancePolicy(Guid.NewGuid(), Ownership.Shared, "1/1", "Insurer", new DateOnly(2020, 1, 1), 10, 100m, 4, 3200m,
            Terms with { RiskRates = [0.01m, 0.01m, 0.01m, 0.01m] }, Valuation(1000m));

        var projection = PolicyCalculator.Project(policy, Valuation(1000m), new DateOnly(2023, 1, 1), 0m);

        // Same as above plus 1 % of (3200 − 1200) = 20.
        Assert.Equal(90m, projection.Charges);
    }

    [Fact]
    public void Alternative_WithoutReturnOrCost_IsCapitalPlusRemainingInstalments()
    {
        // From 2029-06-15 to the end (2029-12-31): instalments on 1 Jul and 1 Oct.
        Assert.Equal(700m, PolicyCalculator.Alternative(Policy(), new DateOnly(2029, 6, 15), 500m, 0m, 0m));
    }

    [Fact]
    public void RecordStatement_KeepsTheHistoryInOrder_AndTheLatestIsTheValuation()
    {
        var policy = Policy();
        policy.RecordStatement(Valuation(1300m, asOf: new DateOnly(2024, 6, 15)));
        policy.RecordStatement(Valuation(1100m, asOf: new DateOnly(2023, 6, 15)));

        Assert.Equal([2022, 2023, 2024], policy.Statements.Select(s => s.AsOf.Year));
        Assert.Equal(1300m, policy.Valuation.Total);
    }

    [Fact]
    public void RecordStatement_OnTheSameDate_ReplacesIt()
    {
        var policy = Policy();
        policy.RecordStatement(Valuation(1200m, asOf: new DateOnly(2022, 6, 15)));

        Assert.Equal(1200m, Assert.Single(policy.Statements).Total);
    }

    [Fact]
    public void Gain_IsValueMinusPremiumsPaid()
    {
        var statement = new PolicyValuation(new DateOnly(2026, 2, 27), 100m, [new FundHolding("Fund", null, 10m, 50m)], 550m);

        Assert.Equal(50m, statement.Gain);
    }
}

