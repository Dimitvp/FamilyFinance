using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using FamilyFinance.Application.Categories;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Application.Transactions;
using FamilyFinance.Domain.Receipts;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Ui.ViewModels.Dialogs;
using FamilyFinance.Ui.ViewModels.Pages;
using Microsoft.Extensions.DependencyInjection;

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
    public async Task OpenedStores_ScrollToTheirLastProduct_AndLeaveTheProductListInPlace()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Computer);
        await app.OpenPageAsync("Цени");
        var page = Assert.IsType<PricesPageViewModel>(app.Shell.CurrentPage);
        var products = Named<Border>(app, "ProductList");
        var heightBefore = products.Bounds.Height;

        foreach (var store in page.Stores)
        {
            store.ToggleCommand.Execute(null);
        }

        await AppUnderTest.SettleAsync();
        var stores = Named<ScrollViewer>(app, "StoreList");
        Assert.True(stores.Extent.Height > stores.Viewport.Height, "Отворените магазини трябва да са повече, отколкото се събират.");
        Assert.InRange(products.Bounds.Height, heightBefore * 0.7, heightBefore);
        Assert.True(products.TranslatePoint(new Point(0, products.Bounds.Height), app.Window)!.Value.Y <= app.Window.Height);

        var overStores = stores.TranslatePoint(new Point(stores.Bounds.Width / 2, stores.Bounds.Height / 2), app.Window)!.Value;
        app.Window.MouseWheel(overStores, new Vector(0, -100));
        await AppUnderTest.SettleAsync();

        Assert.Equal(stores.Extent.Height - stores.Viewport.Height, stores.Offset.Y, tolerance: 1);
        app.Snap("computer-prices-stores-scrolled");
    }

    [AvaloniaFact]
    public async Task OnAPhone_OpenedStoresGrow_AndThePageScrolls()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Phone);
        await app.OpenPageAsync("Цени");
        var page = Assert.IsType<PricesPageViewModel>(app.Shell.CurrentPage);
        foreach (var store in page.Stores)
        {
            store.ToggleCommand.Execute(null);
        }

        await AppUnderTest.SettleAsync();

        var stores = Named<ScrollViewer>(app, "StoreList");
        Assert.Equal(stores.Extent.Height, stores.Viewport.Height, tolerance: 1);
        var body = Named<ScrollViewer>(app, "Body");
        Assert.True(body.Extent.Height > body.Viewport.Height);
        var overStores = stores.TranslatePoint(new Point(stores.Bounds.Width / 2, 100), app.Window)!.Value;
        app.Window.MouseWheel(overStores, new Vector(0, -2));
        await AppUnderTest.SettleAsync();
        Assert.True(body.Offset.Y > 0);
        app.Snap("phone-prices-stores-open");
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

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APaymentSpreadByItsReceipt_SaysOfHowMuch_AndWhereTheRestIs(bool computer)
    {
        await using var app = await AppUnderTest.StartAsync(computer ? AppUnderTest.Computer : AppUnderTest.Phone);
        var (own, shoes, sport) = await PayWithReceiptAsync(app);
        await app.OpenPageAsync("Статистика");
        var page = Assert.IsType<StatisticsPageViewModel>(app.Shell.CurrentPage);
        await AppUnderTest.WaitForAsync(() => page.Slices.Any(s => s.Name == shoes), "категориите");

        page.Selected = page.Slices.Single(s => s.Name == own);
        await AppUnderTest.SettleAsync();

        Assert.True(app.Shows("от 100,00 €"));
        Assert.True(app.Shows($"Останалото: 50,00 € в {shoes}, 20,00 € в {sport}"));
        Assert.Empty(Layout.Problems(app.Window));
        app.Snap($"{(computer ? "computer" : "phone")}-statistics-payment-part");
    }

    /// <summary>An invented payment of 100 €, whose receipt has shoes for 50 € and sports things for 20 € that count in categories of their own.</summary>
    private static async Task<(string Own, string Shoes, string Sport)> PayWithReceiptAsync(AppUnderTest app)
    {
        using var scope = app.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var categories = sp.GetRequiredService<ICategoryService>();
        Task<Guid> Category(string name) => categories.CreateAsync(new CategoryInput(name, CategoryKind.Expense, null, null, null, BudgetGroup.Other), default);
        var (own, shoes, sport) = ("Извънредни", "Обувки", "Екипировка");
        var ownId = await Category(own);
        var shoesId = await Category(shoes);
        var sportId = await Category(sport);

        var account = (await sp.GetRequiredService<ILookupQueries>().AccountsAsync(default)).First(a => a.Currency == "EUR").Id;
        var paidAt = DateTimeOffset.Now;
        var payment = await sp.GetRequiredService<TransactionService>().CreateAsync(
            new TransactionInput(TransactionKind.Expense, paidAt, 100m, account, null, null, ownId, null, "Онлайн магазин", null), default);
        await sp.GetRequiredService<ReceiptEntryService>().SaveAsync(null, new ReceiptInput("Онлайн магазин", paidAt, null, null,
        [
            new("Зимни обувки", 1, QuantityUnit.Piece, 50m, Group: "обувки"),
            new("Въже за скачане", 1, QuantityUnit.Piece, 20m, Group: "екипировка"),
            new("Аптечка", 1, QuantityUnit.Piece, 30m),
        ], [payment]), default);
        var groups = sp.GetRequiredService<ProductGroupService>();
        await groups.SetBudgetAsync("обувки", shoesId, default);
        await groups.SetBudgetAsync("екипировка", sportId, default);
        return (own, shoes, sport);
    }

    private static ReceiptDetailViewModel? FindReceipt(AppUnderTest app) =>
        app.Window.GetVisualDescendants()
            .OfType<Control>()
            .Select(c => c.DataContext)
            .OfType<ReceiptDetailViewModel>()
            .FirstOrDefault();

    private static T Named<T>(AppUnderTest app, string name) where T : Control =>
        app.Window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name && c.IsEffectivelyVisible);
}
