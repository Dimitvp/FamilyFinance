using FamilyFinance.Application.Reports;

namespace FamilyFinance.Application.Tests;

public sealed class CashFlowForecastTests
{
    [Fact]
    public void TheEnd_IsNowPlusWhatIsStillUsual()
    {
        var forecast = CashFlowForecasting.Build(1000m,
        [
            new("Заплата", [2000m, 2000m, 2000m], 0m),        // not yet arrived
            new("Храна", [-600m, -660m, -540m], -250m),       // 350 more usual
            new("→ Авариен фонд", [-300m, -300m, -300m], -300m), // done for the month
        ]);

        Assert.Equal(2000m, forecast.ExpectedIn);
        Assert.Equal(-350m, forecast.ExpectedOut);
        Assert.Equal(2650m, forecast.ExpectedEnd);
        Assert.Equal(["Заплата", "Храна"], forecast.Still.Select(i => i.Name));
    }

    [Fact]
    public void AOneOff_IsNotExpectedAgain()
    {
        var forecast = CashFlowForecasting.Build(500m, [new("Почивка", [0m, -860m, 0m], 0m)]);

        Assert.Empty(forecast.Still);
        Assert.Equal(500m, forecast.ExpectedEnd);
    }

    [Fact]
    public void SpendingMoreThanUsual_AddsNothing_AndDoesNotGiveMoneyBack()
    {
        var forecast = CashFlowForecasting.Build(500m,
        [
            new("Заведения", [-100m, -100m, -100m], -180m),
            new("Заплата", [2000m, 2000m, 2000m], 2100m),
        ]);

        Assert.Equal(500m, forecast.ExpectedEnd);
    }

    [Theory]
    [InlineData(new[] { 1.0, 1.0, 0.0 }, true)]
    [InlineData(new[] { 1.0, 0.0, 0.0 }, false)]
    [InlineData(new double[0], false)]
    public void Regular_MeansMostMonths(double[] months, bool regular) =>
        Assert.Equal(regular, CashFlowForecasting.IsRegular(new("x", [.. months.Select(m => (decimal)m)], 0m)));
}
