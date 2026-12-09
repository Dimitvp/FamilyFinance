using Avalonia.Headless.XUnit;

namespace FamilyFinance.Ui.Tests;

/// <summary>The first start: an empty app leads a person through the household, the accounts and the categories.</summary>
public sealed class SetupWizardTests
{
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFirstStart_EndsWithTheAccountThatWasEntered(bool onPhone)
    {
        await using var app = await AppUnderTest.StartAsync(onPhone ? AppUnderTest.Phone : AppUnderTest.Computer, demo: false);
        await AppUnderTest.WaitForAsync(() => app.Shows("Основна валута"), "настройката за първи старт");
        var problems = new List<string>(Layout.Problems(app.Window));

        await app.ClickAsync("Напред");
        await app.TypeAsync("име", "Петър");
        problems.AddRange(Layout.Problems(app.Window));
        await app.ClickAsync("Напред");
        await app.TypeAsync(onPhone ? "име, напр. ДСК, Revolut" : "напр. ДСК, Revolut", "Портфейл");
        await app.TypeAsync(onPhone ? "салдо днес" : "0,00", "125,50");
        problems.AddRange(Layout.Problems(app.Window));
        app.Snap($"{(onPhone ? "phone" : "computer")}-wizard-accounts");
        while (!app.Shows("После, когато ти потрябват:"))
        {
            await app.ClickAsync("Напред");
            problems.AddRange(Layout.Problems(app.Window));
        }

        await app.ClickAsync("Запази");
        await app.OpenPageAsync("Сметки");

        Assert.True(app.Shows("Портфейл"), string.Join(" | ", app.VisibleTexts()));
        Assert.True(app.Shows("125,50"), string.Join(" | ", app.VisibleTexts()));
        Assert.Empty(problems.Distinct());
    }

    [AvaloniaFact]
    public async Task ABalanceThatIsNotANumber_IsExplained_NotACrash()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Phone, demo: false);
        await AppUnderTest.WaitForAsync(() => app.Shows("Основна валута"), "настройката за първи старт");
        await app.ClickAsync("Напред");
        await app.TypeAsync("име", "Петър");
        await app.ClickAsync("Напред");
        await app.TypeAsync("име, напр. ДСК, Revolut", "Портфейл");
        await app.TypeAsync("салдо днес", "сто лева");

        await app.ClickAsync("Напред");

        app.Snap("phone-wizard-bad-balance");
        Assert.True(app.Shows("Не разбирам салдото на „Портфейл“"), string.Join(" | ", app.VisibleTexts()));
    }
}
