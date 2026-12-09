using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.SinkingFunds;

namespace FamilyFinance.Domain.Tests;

public sealed class SinkingFundPlannerTests
{
    /// <summary>Каско from the user's table: 95.10 four times a year, due Jan/Apr/Jul/Oct.</summary>
    private static ScheduledPayment Kasko() =>
        new(Guid.NewGuid(), "каско", Money.Eur(95.10m), [1, 4, 7, 10], Ownership.Shared);

    [Fact]
    public void SkipDueMonthPolicy_ReproducesUserSpreadsheet()
    {
        var plan = new SinkingFundPlanner(new SkipDueMonthAllocationPolicy()).Plan(Kasko(), Money.Eur(0m));

        var expected = new[] { 0m, 31.70m, 31.70m, 0m, 31.70m, 31.70m, 0m, 31.70m, 31.70m, 0m, 31.70m, 31.70m };
        Assert.Equal(expected, plan.Months.Select(m => m.SetAside.Amount));
    }

    [Fact]
    public void SkipDueMonthPolicy_LeavesShortfallOfOneShare()
    {
        // Two months of 31.70 cover 63.40 of a 95.10 payment: the due month's third must come from that month's income.
        var plan = new SinkingFundPlanner(new SkipDueMonthAllocationPolicy()).Plan(Kasko(), Money.Eur(0m), startMonth: 2);

        Assert.True(plan.HasShortfall);
        Assert.Equal(Money.Eur(-31.70m), plan.Months.Single(m => m.Month == 4).FundBalanceAfter);
    }

    [Fact]
    public void EvenMonthlyPolicy_FullyFundsEveryPayment()
    {
        var plan = new SinkingFundPlanner(new EvenMonthlyAllocationPolicy()).Plan(Kasko(), Money.Eur(0m), startMonth: 2);

        Assert.False(plan.HasShortfall);
        Assert.Equal(Money.Eur(380.40m), plan.TotalSetAside);
    }

    [Fact]
    public void AnnualPayment_IsSpreadOverTwelveMonths()
    {
        var netflixYearly = new ScheduledPayment(Guid.NewGuid(), "Microsoft 365", Money.Eur(120m), [4], Ownership.Shared);

        var plan = new SinkingFundPlanner(new EvenMonthlyAllocationPolicy()).Plan(netflixYearly, Money.Eur(0m), startMonth: 5);

        Assert.All(plan.Months, m => Assert.Equal(10m, m.SetAside.Amount));
        Assert.Equal(Money.Eur(0m), plan.Months[^1].FundBalanceAfter);
    }

    [Fact]
    public void AmountOverride_IsUsedForThatMonth()
    {
        var electricity = new ScheduledPayment(Guid.NewGuid(), "ток", Money.Eur(90m), Enumerable.Range(1, 12), Ownership.Shared);
        electricity.OverrideAmount(1, Money.Eur(84.04m));

        Assert.Equal(Money.Eur(84.04m), electricity.AmountDueIn(1));
        Assert.Equal(Money.Eur(1074.04m), electricity.AnnualCost);
    }

    [Fact]
    public void InvalidMonth_Throws()
    {
        Assert.Throws<DomainException>(() => new ScheduledPayment(Guid.NewGuid(), "x", Money.Eur(1m), [13], Ownership.Shared));
    }
}
