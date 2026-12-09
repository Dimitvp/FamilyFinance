using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Reports;

namespace FamilyFinance.Application.Tests;

public sealed class FinancialHealthTests
{
    private static IReadOnlyList<MonthTotals> Months(decimal income, decimal spending, int count = 6) =>
        [.. Enumerable.Range(1, count).Select(m => new MonthTotals(2026, m, income, spending))];

    [Fact]
    public void ASolidHousehold_ScoresFull()
    {
        var score = FinancialHealth.Assess(new HealthInputs(6m, Months(3000m, 2000m), 0m, 30_000m));

        Assert.Equal(100, score.Score);
        Assert.All(score.Parts, p => Assert.Equal(FinancialHealth.PartPoints, p.Points));
    }

    [Fact]
    public void EachPart_FollowsItsThresholds()
    {
        var score = FinancialHealth.Assess(new HealthInputs(3m, Months(2000m, 1100m), 700m, 12_000m));
        var points = score.Parts.ToDictionary(p => p.Name, p => p.Points);

        Assert.Equal(12m, points["Авариен фонд"]);        // 3 months
        Assert.Equal(12m, points["Остават от дохода"]);   // 10 % after spending and the 700 installments
        Assert.Equal(20m, points["Месеци на плюс"]);
        Assert.Equal(5m, points["Тежест на кредитите"]);  // 35 %
        Assert.Equal(11.1m, points["Инвестиции"]);        // 12 000 ÷ (1 800 × 12) a year
        Assert.Equal(60, score.Score);                    // 60,1 of 100
    }

    [Fact]
    public void PartsWithoutData_AreLeftOut_NotCountedAsZero()
    {
        var score = FinancialHealth.Assess(new HealthInputs(null, [], 0m, 0m));

        Assert.Equal(100, score.Score); // only "no loans" can be judged
        Assert.Equal(4, score.Parts.Count(p => p.Points is null));
    }

    [Fact]
    public void MonthsInTheRed_LowerTheScore()
    {
        IReadOnlyList<MonthTotals> months = [new(2026, 1, 2000m, 2500m), new(2026, 2, 2000m, 1500m)];

        var part = FinancialHealth.Assess(new HealthInputs(1m, months, 0m, 0m)).Parts.Single(p => p.Name == "Месеци на плюс");

        Assert.Equal(10m, part.Points);
    }

    [Theory]
    [InlineData(-5, 0)]
    [InlineData(5, 6)]
    [InlineData(15, 16)]
    [InlineData(40, 20)]
    public void Scale_IsLinearBetweenPoints(double x, double y) =>
        Assert.Equal((decimal)y, FinancialHealth.Scale((decimal)x, (0m, 0m), (10m, 12m), (20m, 20m)));
}
