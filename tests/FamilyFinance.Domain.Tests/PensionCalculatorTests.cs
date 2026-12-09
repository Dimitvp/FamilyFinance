using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Pensions;

namespace FamilyFinance.Domain.Tests;

/// <summary>Invented inputs; the formula follows чл. 70 КСО as NOI applies it.</summary>
public sealed class PensionCalculatorTests
{
    private static readonly DateOnly DataDate = new(2026, 6, 1);

    private static PensionProfile Profile(int serviceYears = 10, int serviceMonths = 0, DateOnly? retirement = null, SecondPillarData? pillar = null) =>
        new(Guid.NewGuid(), Ownership.Shared, retirement ?? new DateOnly(2046, 6, 1), 40,
            new StatePensionData(DataDate, serviceYears, serviceMonths, 1.5m, 1.2m, 1000m, 1.35m),
            pillar);

    [Fact]
    public void StatePensionToday_IsAverageIncomeTimesReducedCoefficientTimesPercent()
    {
        var estimate = PensionCalculator.StatePensionToday(Profile().State);

        Assert.Equal(13.50m, estimate.Percent);
        Assert.Equal(162.00m, estimate.MonthlyPension);
    }

    [Fact]
    public void Percent_IsRoundedToTwoDecimals_LikeNoi()
    {
        // 13 y 3 m = 13.25 y × 1.35 % = 17.8875 % → 17.89 %.
        var estimate = PensionCalculator.StatePensionToday(Profile(13, 3).State);

        Assert.Equal(17.89m, estimate.Percent);
    }

    [Fact]
    public void Service_GrowsUntilRetirement_AndShortfallIsReported()
    {
        var profile = Profile(10, 0, new DateOnly(2046, 6, 1));

        Assert.Equal(30 * 12, PensionCalculator.ServiceAtRetirementInMonths(profile));
        Assert.Equal(10 * 12, PensionCalculator.ServiceShortfallInMonths(profile));
    }

    [Fact]
    public void ProjectedCoefficient_IsWeightedByMonths()
    {
        // 10 past years at 1.5, 20 future years at 3.0 → (1.5×120 + 3×240) / 360 = 2.5.
        Assert.Equal(2.5m, PensionCalculator.ProjectedCoefficient(Profile(), 3.0m));
    }

    [Fact]
    public void StatePensionAtRetirement_AppliesTheSameReduction()
    {
        var estimate = PensionCalculator.StatePensionAtRetirement(Profile(), 2.5m);

        // 2.5 × 0.8 = 2.0; 30 years × 1.35 % = 40.5 %; 1000 × 2.0 × 0.405 = 810.
        Assert.Equal(2.0m, estimate.Coefficient);
        Assert.Equal(810.00m, estimate.MonthlyPension);
    }

    [Fact]
    public void SecondPillar_WithoutReturn_IsBalancePlusNetContributions()
    {
        var profile = Profile(pillar: new SecondPillarData("УПФ", DataDate, 1000m, 4m, 20));

        var estimate = PensionCalculator.SecondPillarAtRetirement(profile, 100m, 0m);

        // 240 months × 96 net + 1000 = 24 040; paid over 20 years → 100.17 a month.
        Assert.Equal(24040m, estimate.BalanceAtRetirement);
        Assert.Equal(100.17m, estimate.MonthlyPayout);
    }

    [Fact]
    public void SecondPillar_WithReturn_Compounds()
    {
        var profile = Profile(pillar: new SecondPillarData("УПФ", DataDate, 1000m, 0m, 20));

        var estimate = PensionCalculator.SecondPillarAtRetirement(profile, 0m, 6m);

        // 1000 × (1 + 0.5 %)^240 ≈ 3310.20
        Assert.Equal(3310.20m, estimate.BalanceAtRetirement);
    }

    [Fact]
    public void ReducedCoefficientAboveFull_IsRejected() =>
        Assert.Throws<DomainException>(() => new PensionProfile(Guid.NewGuid(), Ownership.Shared, new DateOnly(2046, 1, 1), 40,
            new StatePensionData(DataDate, 10, 0, 1.0m, 1.2m, 1000m, 1.35m), null));
}
