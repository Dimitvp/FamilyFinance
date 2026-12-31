using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using FamilyFinance.Ui.Controls;
using FamilyFinance.Ui.ViewModels.Pages;

namespace FamilyFinance.Ui.Tests;

/// <summary>The monthly bars in „Статистика“ have a round scale and a readable amount above each bar.</summary>
public sealed class TrendChartTests
{
    [Theory]
    [InlineData(6900, 2000, 8000)]
    [InlineData(5000, 1000, 5000)]
    [InlineData(5001, 2000, 6000)]
    [InlineData(430, 100, 500)]
    [InlineData(3, 1, 3)]
    [InlineData(0, 1, 1)]   // no records yet: still a valid scale
    public void TheScale_HasRoundSteps_AndHoldsTheHighestBar(double max, double step, double top)
    {
        var scale = AxisScale.For(max);

        Assert.Equal((step, top), (scale.Step, scale.Top));
        Assert.Equal(0, scale.Ticks.First());
        Assert.Equal(top, scale.Ticks.Last());
    }

    [Theory]
    [InlineData(200, false)]  // six months on a computer
    [InlineData(50, true)]    // six months on a phone
    [InlineData(24, true)]    // a year on a phone
    public void Amounts_StandUpright_WhenTheyDoNotFitSideBySide(double monthWidth, bool upright)
    {
        var layout = TrendBarLayout.For(monthWidth, widestAmount: 36);

        Assert.Equal(upright, layout.UprightAmounts);
        Assert.True((2 * layout.BarWidth) + TrendBarLayout.Gap <= monthWidth);
    }

    [AvaloniaTheory]
    [InlineData(true, false, "computer-trend")]
    [InlineData(true, true, "computer-trend-year")]
    [InlineData(false, false, "phone-trend")]
    [InlineData(false, true, "phone-trend-year")]
    public async Task TheChart_FitsOnThePage(bool computer, bool wholeYear, string screen)
    {
        await using var app = await AppUnderTest.StartAsync(computer ? AppUnderTest.Computer : AppUnderTest.Phone);
        await app.OpenPageAsync("Статистика");
        var page = Assert.IsType<StatisticsPageViewModel>(app.Shell.CurrentPage);
        page.WholeYear = wholeYear;
        await AppUnderTest.WaitForAsync(() => page.Trend.Count == (wholeYear ? 12 : 6), "месеците");
        await AppUnderTest.SettleAsync(); // the longer list above pushes the chart down

        app.Window.GetVisualDescendants().OfType<TrendChart>().Single().BringIntoView();
        await Task.Delay(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken); // the bars have risen
        await AppUnderTest.SettleAsync();

        Assert.Empty(Layout.Problems(app.Window));
        app.Snap(screen);
    }
}
