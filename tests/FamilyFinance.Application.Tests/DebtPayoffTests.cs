using FamilyFinance.Application.Reports;

namespace FamilyFinance.Application.Tests;

public sealed class DebtPayoffTests
{
    [Fact]
    public void AnAnnuity_EndsWhenTheBankSays()
    {
        // 10 000 at 6 % over 5 years: the standard installment is 193,33.
        var plan = DebtPayoff.Simulate([new Debt("Кредит", 10_000m, 6m, 193.33m)], 0m, PayoffOrder.AsScheduled);

        Assert.Equal(60, plan.Months);
        Assert.InRange(plan.TotalInterest, 1595m, 1605m); // 60 × 193,33 − 10 000 ≈ 1 600
    }

    [Fact]
    public void ExtraMoney_ShortensItAndSavesInterest()
    {
        Debt[] debts = [new("Кредит", 1200m, 0m, 100m)];

        Assert.Equal(12, DebtPayoff.Simulate(debts, 0m, PayoffOrder.AsScheduled).Months);
        Assert.Equal(6, DebtPayoff.Simulate(debts, 100m, PayoffOrder.HighestRateFirst).Months);
    }

    [Fact]
    public void HighestRateFirst_CostsLeast_SmallestFirst_FreesAnInstallmentSoonest()
    {
        Debt[] debts = [new("Карта", 3000m, 20m, 60m), new("Потребителски", 800m, 5m, 50m)];

        var avalanche = DebtPayoff.Simulate(debts, 150m, PayoffOrder.HighestRateFirst);
        var snowball = DebtPayoff.Simulate(debts, 150m, PayoffOrder.SmallestFirst);
        var scheduled = DebtPayoff.Simulate(debts, 0m, PayoffOrder.AsScheduled);

        Assert.True(avalanche.TotalInterest < snowball.TotalInterest);
        Assert.True(snowball.TotalInterest < scheduled.TotalInterest);
        Assert.Equal("Потребителски", snowball.PaidOff[0].Name);
        Assert.True(snowball.PaidOff[0].Month < avalanche.PaidOff.Single(p => p.Name == "Потребителски").Month);
    }

    [Fact]
    public void AnInstallmentBelowTheInterest_NeverEnds()
    {
        var plan = DebtPayoff.Simulate([new Debt("Кредит", 10_000m, 12m, 90m)], 0m, PayoffOrder.AsScheduled);

        Assert.Null(plan.Months);
    }
}
