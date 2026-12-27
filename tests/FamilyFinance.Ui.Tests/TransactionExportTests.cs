using Avalonia.Headless.XUnit;
using FamilyFinance.Ui.ViewModels.Dialogs;
using FamilyFinance.Ui.ViewModels.Pages;

namespace FamilyFinance.Ui.Tests;

/// <summary>„Транзакции“ → „Свали транзакциите“ on the screen, on a phone and on a computer.</summary>
public sealed class TransactionExportTests
{
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheDialog_Opens_AndFitsTheScreen(bool onPhone)
    {
        await using var app = await AppUnderTest.StartAsync(onPhone ? AppUnderTest.Phone : AppUnderTest.Computer);
        await app.OpenPageAsync("Транзакции");

        await app.ClickAsync("Свали транзакциите");
        app.Snap($"{(onPhone ? "phone" : "computer")}-Сваляне на транзакции");

        Assert.True(app.Shows("Свали транзакциите"));
        Assert.Empty(Layout.Problems(app.Window));

        await app.ClickAsync("Целият период");
        Assert.Empty(Layout.Problems(app.Window));
    }

    [AvaloniaFact]
    public async Task FromASearch_TheDialogStartsWithTheSearchsDates()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Computer);
        await app.OpenPageAsync("Транзакции");
        var page = Assert.IsType<TransactionsPageViewModel>(app.Shell.CurrentPage);
        page.Search.Text = "лидл";

        await app.ClickAsync("Свали транзакциите");

        var dialog = Assert.IsType<TransactionExportViewModel>(app.Shell.Dialogs.Current);
        Assert.Null(dialog.From);
        Assert.Null(dialog.To);
        Assert.True(app.Shows("Само намерените с търсенето"));
    }
}
