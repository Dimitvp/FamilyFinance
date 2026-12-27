using Avalonia.Headless.XUnit;

namespace FamilyFinance.Ui.Tests;

/// <summary>„Бележки“ → „Свали бележките“ on the screen, on a phone and on a computer.</summary>
public sealed class ReceiptExportTests
{
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheDialog_Opens_AndFitsTheScreen(bool onPhone)
    {
        await using var app = await AppUnderTest.StartAsync(onPhone ? AppUnderTest.Phone : AppUnderTest.Computer);
        await app.OpenPageAsync("Бележки");

        await app.ClickAsync("Свали бележките с продуктите");
        app.Snap($"{(onPhone ? "phone" : "computer")}-Сваляне на бележки");

        Assert.True(app.Shows("Свали бележките"));
        Assert.Empty(Layout.Problems(app.Window));

        await app.ClickAsync("Целият период");
        Assert.Empty(Layout.Problems(app.Window));
    }
}
