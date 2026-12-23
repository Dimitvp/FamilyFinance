using Avalonia.Headless.XUnit;
using FamilyFinance.Ui.ViewModels.Dialogs;
using FamilyFinance.Ui.ViewModels.Pages;

namespace FamilyFinance.Ui.Tests;

/// <summary>Lists that open in place: stores in „Цени“, categories in „Статистика“, and a purchase that opens its receipt.</summary>
public sealed class PricesAndStatisticsTests
{
    [AvaloniaFact]
    public async Task AStore_OpensToItsProducts_AndAProductThereShowsItsPrices()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Computer);
        await app.OpenPageAsync("Цени");
        Assert.False(app.Shows("тук · другаде"));

        var page = Assert.IsType<PricesPageViewModel>(app.Shell.CurrentPage);
        var store = page.Stores[0].Merchant;
        await app.ClickTextAsync(store);

        await AppUnderTest.WaitForAsync(() => app.Shows("тук · другаде"), "продуктите на магазина");
        app.Snap("computer-prices-store-open");

        await app.ClickAsync("Виж цените на продукта");
        await AppUnderTest.WaitForAsync(() => page.HasSelection && page.DetailPurchases.Count > 0, "цените на продукта");

        await app.ClickTextAsync(store);
        Assert.False(app.Shows("тук · другаде"));
    }

    [AvaloniaFact]
    public async Task APurchase_OpensItsReceipt_WithThatLineMarked()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Computer);
        await app.OpenPageAsync("Цени");
        await app.ClickTextAsync("Банани");
        var page = Assert.IsType<PricesPageViewModel>(app.Shell.CurrentPage);
        await AppUnderTest.WaitForAsync(() => page.DetailPurchases.Count > 0, "покупките на банани");

        await app.ClickAsync("Отвори бележката");

        await AppUnderTest.WaitForAsync(() => app.Shows("Запази продуктите"), "бележката");
        var receipt = FindReceipt(app);
        Assert.NotNull(receipt);
        var marked = Assert.Single(receipt.Lines, l => l.IsMarked);
        Assert.Equal("Банани", marked.Product);
        app.Snap("computer-prices-purchase-receipt");
    }

    [AvaloniaFact]
    public async Task ACategory_OpensToItsRecords_AndASecondClickClosesIt()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Computer);
        await app.OpenPageAsync("Статистика");
        var page = Assert.IsType<StatisticsPageViewModel>(app.Shell.CurrentPage);
        await AppUnderTest.WaitForAsync(() => page.Slices.Count > 0, "категориите");
        var first = page.Slices[0];
        Assert.NotEmpty(first.Entries);

        await app.ClickTextAsync(first.Name);
        await AppUnderTest.WaitForAsync(() => first.IsHighlighted, "отворената категория");
        Assert.True(app.Shows(first.Entries[0].Title));
        app.Snap("computer-statistics-category-open");

        await app.ClickTextAsync(first.Name);
        await AppUnderTest.WaitForAsync(() => !first.IsHighlighted, "затворената категория");
    }

    private static ReceiptDetailViewModel? FindReceipt(AppUnderTest app) =>
        Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(app.Window)
            .OfType<Avalonia.Controls.Control>()
            .Select(c => c.DataContext)
            .OfType<ReceiptDetailViewModel>()
            .FirstOrDefault();
}
