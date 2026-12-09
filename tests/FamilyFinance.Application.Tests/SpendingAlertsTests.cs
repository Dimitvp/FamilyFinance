using FamilyFinance.Application.Reports;

namespace FamilyFinance.Application.Tests;

public sealed class SpendingAlertsTests
{
    private static CategoryHistory Category(string name, decimal[] months, decimal[] expenses, params (string, decimal)[] thisMonth) =>
        new(name, months, expenses, thisMonth);

    [Fact]
    public void ACategoryWellAboveItsUsualMonth_IsFlagged()
    {
        var alerts = SpendingAlerts.Find([Category("Заведения", [100m, 90m, 110m, 100m, 400m, 95m], [30m, 45m, 40m], ("Вечеря", 80m), ("Рожден ден", 100m))], "€");

        var alert = Assert.Single(alerts);
        Assert.Equal(AlertKind.CategoryAboveUsual, alert.Kind);
        Assert.Equal(80m, alert.Amount); // 180 − median 100 (the odd 400 does not move it)
        Assert.Contains("около 100", alert.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SmallOverruns_AndCategoriesWithoutAUsualMonth_AreLeftAlone()
    {
        var alerts = SpendingAlerts.Find(
        [
            Category("Кафе", [20m, 20m, 20m, 20m, 20m, 20m], [4m, 4m, 4m], ("Кафе", 45m)), // +25, under 50
            Category("Ремонт", [0m, 0m, 0m, 0m, 0m, 300m], [300m], ("Плочки", 900m)),        // rare category, few expenses
        ], "€");

        Assert.Empty(alerts);
    }

    [Fact]
    public void ASingleExpenseFarAboveTheUsualOne_IsFlagged()
    {
        var alerts = SpendingAlerts.Find([Category("Храна", [600m, 620m, 580m, 610m, 600m, 590m], [30m, 45m, 25m, 50m, 35m], ("Кашон зехтин", 180m))], "€");

        var alert = Assert.Single(alerts);
        Assert.Equal((AlertKind.LargeExpense, 180m), (alert.Kind, alert.Amount));
    }

    [Theory]
    [InlineData(new[] { 3.0, 1.0, 2.0 }, 2.0)]
    [InlineData(new[] { 4.0, 1.0, 2.0, 3.0 }, 2.5)]
    [InlineData(new double[0], 0.0)]
    public void Median_IsTheMiddle(double[] values, double expected) =>
        Assert.Equal((decimal)expected, SpendingAlerts.Median([.. values.Select(v => (decimal)v)]));
}
