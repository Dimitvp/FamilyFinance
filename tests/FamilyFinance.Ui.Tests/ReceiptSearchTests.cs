using Avalonia.Headless.XUnit;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Domain.Receipts;
using FamilyFinance.Ui.ViewModels.Pages;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.Tests;

/// <summary>The search box of „Бележки“ on the screen, on a phone and on a computer. Invented data only.</summary>
public sealed class ReceiptSearchTests
{
    private const string SearchBox = "Търси магазин, продукт или сума";

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TypingAProduct_FindsTheOldReceipt_AndShowsWhatWasFound(bool onPhone)
    {
        await using var app = await AppUnderTest.StartAsync(onPhone ? AppUnderTest.Phone : AppUnderTest.Computer);
        await AddOldReceiptAsync(app);
        await app.OpenPageAsync("Бележки");
        var page = Assert.IsType<ReceiptsPageViewModel>(app.Shell.CurrentPage);
        Assert.DoesNotContain(page.Receipts, r => r.Merchant == "Пчеларят");

        await app.TypeAsync(SearchBox, "мед липов");
        await AppUnderTest.WaitForAsync(() => page.Receipts.Count == 1, "намерената бележка");
        await AppUnderTest.SettleAsync();
        app.Snap($"{(onPhone ? "phone" : "computer")}-Търсене в бележки");

        Assert.True(app.Shows("Липов мед буркан"));
        Assert.Empty(Layout.Problems(app.Window));

        await app.ClickAsync("Изчисти търсенето");
        await AppUnderTest.WaitForAsync(() => page.Receipts.All(r => r.Merchant != "Пчеларят"), "месецът отново");
        Assert.Equal(string.Empty, app.TextIn(SearchBox));
    }

    private static async Task AddOldReceiptAsync(AppUnderTest app)
    {
        using var scope = app.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ReceiptEntryService>().SaveAsync(
            null,
            new ReceiptInput("Пчеларят", DateTimeOffset.Now.AddYears(-1), null, null, [new ReceiptLineInput("Липов мед буркан", 1m, QuantityUnit.Piece, 7.90m)], []),
            CancellationToken.None);
    }
}
