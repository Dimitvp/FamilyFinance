using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Domain.Merchants;
using FamilyFinance.Ui.ViewModels.Dialogs;
using FamilyFinance.Ui.ViewModels.Pages;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.Tests;

/// <summary>Two names of one store become one from „Цени“, on a computer and on a phone.</summary>
public sealed class StoreNamesTests
{
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TwoNames_BecomeOne_AndTheComparisonFollows(bool isPhone)
    {
        await using var app = await AppUnderTest.StartAsync(isPhone ? AppUnderTest.Phone : AppUnderTest.Computer);
        await app.OpenPageAsync("Цени");
        var page = Assert.IsType<PricesPageViewModel>(app.Shell.CurrentPage);
        var (first, second) = (page.Stores[0].Merchant, page.Stores[1].Merchant);
        var before = page.Stores.Count;
        var screen = isPhone ? "phone" : "computer";

        await app.ClickAsync("Поправи име на магазин");
        await app.TypeAsync("Търси магазин", first);
        await TickAsync(app, first);
        await app.TypeAsync("Търси магазин", second);
        await TickAsync(app, second);
        await app.TypeAsync("Търси магазин", " ");
        await app.TypeAsync("Име на магазина", "Кварталният");
        app.Snap($"{screen}-store-names-chosen");
        await app.ClickAsync("Слей 2 магазина");

        await AppUnderTest.WaitForAsync(() => app.Shows("2 магазина вече са „Кварталният“."), "потвърждението");
        app.Snap($"{screen}-store-names-merged");
        await AppUnderTest.WaitForAsync(() => page.Stores.Count == before - 1, "сравнението с един магазин по-малко");
        Assert.DoesNotContain(page.Stores, s => s.Merchant == first || s.Merchant == second);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALongList_Scrolls_AndTheNameStaysInReach(bool isPhone)
    {
        await using var app = await AppUnderTest.StartAsync(isPhone ? AppUnderTest.Phone : AppUnderTest.Computer);
        await AddStoresAsync(app, 60);
        await app.OpenPageAsync("Цени");
        await app.ClickAsync("Поправи име на магазин");
        await TickAsync(app, "Билла");

        var list = app.Window.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "StoreNamesList");
        Assert.True(list.Extent.Height > list.Viewport.Height, "списъкът трябва да се скролва");
        Assert.InRange(app.TopOf("Преименувай"), 0, app.Window.Height - 40);
        app.Snap($"{(isPhone ? "phone" : "computer")}-store-names-long");
    }

    private static async Task AddStoresAsync(AppUnderTest app, int count)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var merchants = scope.ServiceProvider.GetRequiredService<IMerchantRepository>();
        for (var i = 1; i <= count; i++)
        {
            merchants.Add(new Merchant(Guid.NewGuid(), $"Магазин за плодове и зеленчуци номер {i}"));
        }

        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(CancellationToken.None);
    }

    /// <summary>Clicks the store's tick: its name alone is also on the page under the dialog.</summary>
    private static async Task TickAsync(AppUnderTest app, string store)
    {
        var tick = app.Window.GetVisualDescendants().OfType<CheckBox>().Single(c => c.DataContext is StoreNameRow row && row.Name == store);
        var point = tick.TranslatePoint(new Point(12, tick.Bounds.Height / 2), app.Window)!.Value;
        app.Window.MouseDown(point, MouseButton.Left);
        app.Window.MouseUp(point, MouseButton.Left);
        await AppUnderTest.SettleAsync();
    }
}
