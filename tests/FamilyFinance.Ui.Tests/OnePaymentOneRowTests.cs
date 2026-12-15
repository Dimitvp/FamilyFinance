using Avalonia.Headless.XUnit;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Transactions;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Ui.ViewModels.Dialogs;
using FamilyFinance.Ui.ViewModels.Pages;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.Tests;

/// <summary>
/// One payment is one row, whatever categories it is split into; what the receipts say was bought is a separate
/// view in Статистика that never changes the budget. Invented data only.
/// </summary>
public sealed class OnePaymentOneRowTests
{
    [AvaloniaFact]
    public async Task ASplitPayment_IsOneRow_WithItsPartsUnderIt()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Computer);
        await SplitAsync(app, 7.50m, 4.50m);

        await app.OpenPageAsync("Транзакции");
        var page = Assert.IsType<TransactionsPageViewModel>(app.Shell.CurrentPage);
        await page.LoadAsync(); // the start page was loaded before the payment was made
        await AppUnderTest.WaitForAsync(() => page.Days.SelectMany(d => d.Rows).Any(r => r.IsSplit), "разделеното плащане");

        var row = Assert.Single(page.Days.SelectMany(d => d.Rows), r => r.IsSplit);
        Assert.Equal(7.50m, row.AmountInBase);
        Assert.StartsWith("Разделено: ", row.Category, StringComparison.Ordinal);
        Assert.DoesNotContain(page.Days.SelectMany(d => d.Rows), r => r.Note == "Супермаркет" && !r.IsSplit);
        app.Snap("computer-split-one-row");
    }

    [AvaloniaFact]
    public async Task Statistics_ShowsWhatTheReceiptsSayWasBought_ByProductGroup()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Computer);
        await app.OpenPageAsync("Статистика");
        var page = Assert.IsType<StatisticsPageViewModel>(app.Shell.CurrentPage);
        await AppUnderTest.WaitForAsync(() => page.Slices.Count > 0, "категориите");
        var budget = page.Slices.Select(s => s.Name).ToList();

        await app.ClickAsync("Продукти");

        await AppUnderTest.WaitForAsync(() => page.Mode == StatisticsMode.Products && page.Coverage.Length > 0, "изгледа по продукти");
        Assert.Contains("касова бележка", page.Coverage, StringComparison.Ordinal);
        Assert.All(page.Slices, s => Assert.NotEmpty(s.Entries));
        Assert.Empty(Layout.Problems(app.Window));
        app.Snap("computer-statistics-products");

        await app.ClickAsync("Разходи");
        await AppUnderTest.WaitForAsync(() => page.Slices.Select(s => s.Name).SequenceEqual(budget), "категориите отново");
    }

    [AvaloniaFact]
    public async Task OnAPhone_StatisticsAndTheSplitWindowFit()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Phone);
        var payment = await SplitAsync(app, 7.50m, 4.50m);
        await app.OpenPageAsync("Статистика");
        await app.ClickAsync("Продукти");
        Assert.Empty(Layout.Problems(app.Window));
        app.Snap("phone-statistics-products");

        var split = app.Services.GetRequiredService<SplitEditorViewModel>();
        await split.InitializeAsync(payment);
        app.Services.GetRequiredService<Ui.ViewModels.IDialogHost>().Show(split);
        await AppUnderTest.SettleAsync();

        Assert.Empty(Layout.Problems(app.Window));
        app.Snap("phone-split-window");
    }

    /// <summary>An invented 7,50 € payment "Супермаркет" from a euro account, split: the rest stays, this much goes to another category.</summary>
    private static async Task<Guid> SplitAsync(AppUnderTest app, decimal total, decimal other)
    {
        using var scope = app.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var lookups = sp.GetRequiredService<ILookupQueries>();
        var account = (await lookups.AccountsAsync(default)).First(a => a.Currency == "EUR").Id;
        var expenses = (await lookups.CategoriesAsync(default)).Where(c => c.Kind == CategoryKind.Expense && c.ParentId is null).Take(2).ToList();
        var payment = await sp.GetRequiredService<TransactionService>().CreateAsync(
            new TransactionInput(TransactionKind.Expense, DateTimeOffset.Now.AddMinutes(-5), total, account, null, null, expenses[0].Id, null, "Супермаркет", null), default);
        await sp.GetRequiredService<TransactionSplitService>().SaveAsync(payment, [new(expenses[0].Id, total - other), new(expenses[1].Id, other)], default);
        return payment;
    }
}
