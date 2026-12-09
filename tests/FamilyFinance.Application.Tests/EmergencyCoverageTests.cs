using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Reports;

namespace FamilyFinance.Application.Tests;

/// <summary>The household's real monthly spending from June to November 2026, rounded.</summary>
public sealed class EmergencyCoverageTests
{
    private static readonly MonthTotals[] JuneToNovember =
    [
        new(2026, 6, 0m, 3936.54m), new(2026, 7, 0m, 1882.79m), new(2026, 8, 0m, 2048.69m),
        new(2026, 9, 0m, 1862.16m), new(2026, 10, 0m, 2912.14m), new(2026, 11, 0m, 2338.86m),
    ];

    [Fact]
    public void Coverage_IsTheFundOverTheLastCompleteMonths()
    {
        var c = EmergencyCoverage.Of(9526.80m, JuneToNovember);

        Assert.Equal((3.8m, 2496.86m, 6), (c.Months, c.AverageExpense, c.Counted.Count));
    }

    [Fact]
    public void TheCurrentMonthIsNeverCounted_SoTheFirstOfTheMonthDoesNotJump()
    {
        Assert.Equal(new DateOnly(2026, 11, 1), EmergencyCoverage.LastCompleteMonth(new DateOnly(2026, 12, 1)));
        Assert.Equal(new DateOnly(2026, 12, 1), EmergencyCoverage.LastCompleteMonth(new DateOnly(2027, 1, 31)));
    }

    [Fact]
    public void MonthsBeforeRecordsBegin_AreSkipped_AndNoSpendingMeansNoFigure()
    {
        Assert.Single(EmergencyCoverage.Of(1000m, [new(2026, 10, 0m, 0m), new(2026, 11, 0m, 500m)]).Counted);
        Assert.Null(EmergencyCoverage.Of(1000m, [new(2026, 11, 0m, 0m)]).Months);
        Assert.Null(EmergencyCoverage.Of(0m, JuneToNovember).Months);
    }
}
