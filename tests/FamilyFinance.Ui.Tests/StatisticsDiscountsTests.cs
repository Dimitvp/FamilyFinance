using Avalonia.Headless.XUnit;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Domain.Receipts;
using FamilyFinance.Ui.ViewModels.Pages;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.Tests;

/// <summary>Статистика → „Отстъпки“: what each store took off, for the month, the year or everything.</summary>
public sealed class StatisticsDiscountsTests
{
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Discounts_AreShownByStore_ForTheMonthAndForEverything(bool computer)
    {
        await using var app = await AppUnderTest.StartAsync(computer ? AppUnderTest.Computer : AppUnderTest.Phone);
        await BuyAsync(app, "Пробен магазин", DateTimeOffset.Now, 400m);
        await BuyAsync(app, "Друг магазин", DateTimeOffset.Now, 150m);
        await BuyAsync(app, "Пробен магазин", DateTimeOffset.Now.AddYears(-3), 30m);
        await BuyAsync(app, "Пробен магазин", DateTimeOffset.Now.AddYears(-4), 20m);
        await app.OpenPageAsync("Статистика");
        var page = Assert.IsType<StatisticsPageViewModel>(app.Shell.CurrentPage);

        await app.ClickAsync("Отстъпки");
        await AppUnderTest.WaitForAsync(() => page.Slices.Any(s => s.Name == "Пробен магазин"), "отстъпките за месеца");
        var month = page.Slices.Single(s => s.Name == "Пробен магазин");
        Assert.Equal(400d, month.Value);
        page.Selected = month;
        await AppUnderTest.SettleAsync();
        Assert.True(app.Shows("Кафе на зърна"));
        Assert.True(app.Shows($"бележка от {DateTime.Now:dd.MM.yyyy}"));
        Assert.Empty(Layout.Problems(app.Window));
        app.Snap($"{(computer ? "computer" : "phone")}-statistics-discounts");

        await app.ClickAsync("Общо");
        await AppUnderTest.WaitForAsync(() => page.Slices.Any(s => s is { Name: "Пробен магазин", Value: 450d }), "отстъпките за всичко");
        page.Selected = page.Slices.Single(s => s.Name == "Пробен магазин");
        await AppUnderTest.SettleAsync();
        Assert.Contains($"{DateTime.Now.AddYears(-3):dd.MM.yyyy}\u00A0(30,00", page.Selected.Entries.Single().Detail, StringComparison.Ordinal);
        Assert.Empty(Layout.Problems(app.Window));
        app.Snap($"{(computer ? "computer" : "phone")}-statistics-discounts-all");

        await app.ClickAsync("Разходи");
        await AppUnderTest.WaitForAsync(() => page.MonthMode && page.Slices.All(s => s.Name != "Пробен магазин"), "разходите за месеца");
    }

    private static async Task BuyAsync(AppUnderTest app, string store, DateTimeOffset at, decimal discount)
    {
        using var scope = app.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ReceiptEntryService>().SaveAsync(null, new ReceiptInput(store, at, null, null,
        [
            new("Кафе на зърна", 1, QuantityUnit.Piece, 500m, 500m - discount),
            new("Хляб", 1, QuantityUnit.Piece, 2m),
        ], []), default);
    }
}
