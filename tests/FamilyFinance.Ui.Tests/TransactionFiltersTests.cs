using Avalonia.Headless.XUnit;
using FamilyFinance.Ui.ViewModels.Pages;

namespace FamilyFinance.Ui.Tests;

/// <summary>The filter panel in Транзакции: three columns on a computer, one under another on a phone - nothing overlaps.</summary>
public sealed class TransactionFiltersTests
{
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FilterPanel_Fits(bool phone)
    {
        await using var app = await AppUnderTest.StartAsync(phone ? AppUnderTest.Phone : AppUnderTest.Computer);
        await app.OpenPageAsync("Транзакции");
        var page = Assert.IsType<TransactionsPageViewModel>(app.Shell.CurrentPage);

        page.Search.TogglePanelCommand.Execute(null);
        await AppUnderTest.SettleAsync();

        Assert.True(page.Search.IsPanelOpen);
        Assert.Empty(Layout.Problems(app.Window));
        app.Snap(phone ? "phone-transaction-filters" : "computer-transaction-filters");
    }
}
