using Avalonia.Headless.XUnit;
using FamilyFinance.Ui.ViewModels.Pages;

namespace FamilyFinance.Ui.Tests;

/// <summary>Статистика for the whole year; and a test environment that cannot be mistaken for the real app.</summary>
public sealed class YearAndTestEnvironmentTests
{
    [AvaloniaFact]
    public async Task Statistics_ShowsTheWholeYear_AndStepsByYear()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Computer);
        await app.OpenPageAsync("Статистика");
        var page = Assert.IsType<StatisticsPageViewModel>(app.Shell.CurrentPage);
        await AppUnderTest.WaitForAsync(() => page.Slices.Count > 0, "месеца");
        var month = page.Slices.Sum(s => s.Value);
        var year = page.State.Month.Year;

        await app.ClickAsync("Година");

        await AppUnderTest.WaitForAsync(() => page.WholeYear && page.Trend.Count == 12, "годината");
        Assert.Equal($"{year} г.", page.PeriodTitle);
        Assert.True(app.Shows($"Месеците на {year} г."));
        Assert.True(page.Slices.Sum(s => s.Value) >= month);
        Assert.Empty(Layout.Problems(app.Window));
        app.Snap("computer-statistics-year");

        page.PreviousPeriodCommand.Execute(null);
        await AppUnderTest.WaitForAsync(() => page.PeriodTitle == $"{year - 1} г.", "предишната година");

        await app.ClickAsync("Месец");
        await AppUnderTest.WaitForAsync(() => !page.WholeYear && page.Trend.Count == 6, "месеца отново");
    }

    [AvaloniaFact]
    public async Task OnAPhone_TheYearSwitchFits()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Phone);
        await app.OpenPageAsync("Статистика");
        await app.ClickAsync("Година");
        await AppUnderTest.SettleAsync();

        Assert.Empty(Layout.Problems(app.Window));
        app.Snap("phone-statistics-year");
    }

    [AvaloniaFact]
    public async Task ATestEnvironment_SaysSoOnEveryPage()
    {
        Environment.SetEnvironmentVariable("FAMILYFINANCE_ENVIRONMENT", "проба");
        try
        {
            await using var app = await AppUnderTest.StartAsync(AppUnderTest.Computer);

            Assert.True(app.Shows("ТЕСТОВА СРЕДА „проба“ — не са истинските ти данни"));
            await app.OpenPageAsync("Сметки");
            Assert.True(app.Shows("ТЕСТОВА СРЕДА „проба“ — не са истинските ти данни"));
            app.Snap("computer-test-environment");
        }
        finally
        {
            Environment.SetEnvironmentVariable("FAMILYFINANCE_ENVIRONMENT", null);
        }
    }

    [AvaloniaFact]
    public async Task TheRealApp_HasNoBanner()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Computer);

        Assert.False(app.Shows("ТЕСТОВА СРЕДА"));
    }
}
