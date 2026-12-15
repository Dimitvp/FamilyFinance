using Avalonia.Headless.XUnit;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Application.Transactions;
using FamilyFinance.Domain.Receipts;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Ui.ViewModels;
using FamilyFinance.Ui.ViewModels.Dialogs;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.Tests;

/// <summary>„Раздели по бележката“ as a person uses it, with an invented receipt: bread 3,00 and beer 4,50, paid as food.</summary>
public sealed class ReceiptSplitUiTests
{
    [AvaloniaFact]
    public async Task ThePrices_OpenTheProductGroups_AndNothingThereIsRequired()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Computer);
        await app.OpenPageAsync("Цени");

        await app.ClickAsync("Продукти в бюджета");

        await AppUnderTest.WaitForAsync(() => app.Shows("Разделяй сам"), "прозореца с групите");
        Assert.True(app.Shows("По желание."));
        app.Snap("computer-product-budget");
    }

    [AvaloniaFact]
    public async Task TheSplitWindow_FillsThePartsFromTheReceipt()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Computer);
        var (payment, beer) = await PaidReceiptAsync(app);
        using (var scope = app.Services.CreateScope())
        {
            var products = await scope.ServiceProvider.GetRequiredService<IReceiptQueries>().ProductsAsync(OwnerFilter.Everyone, default);
            await scope.ServiceProvider.GetRequiredService<ProductBudgetService>().SetProductAsync(products.Single(p => p.Name == "Бира кен 0,5 л").Id, beer, default);
        }

        var split = app.Services.GetRequiredService<SplitEditorViewModel>();
        await split.InitializeAsync(payment);
        app.Services.GetRequiredService<IDialogHost>().Show(split);
        await AppUnderTest.SettleAsync();

        await app.ClickAsync("По бележката");

        Assert.True(split.Rows.All(r => r.Value is not null), $"{split.Error} / {split.ReceiptNote}");
        Assert.Equal([3.00m, 4.50m], split.Rows.Select(r => r.Value!.Value));
        Assert.True(split.IsBalanced);
        app.Snap("computer-split-by-receipt");
    }

    [AvaloniaFact]
    public async Task APaymentSplitByItsReceipt_IsListed_AndJoinedBackWithOneClick()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Computer);
        var (payment, beer) = await PaidReceiptAsync(app);
        using (var scope = app.Services.CreateScope())
        {
            var products = await scope.ServiceProvider.GetRequiredService<IReceiptQueries>().ProductsAsync(OwnerFilter.Everyone, default);
            await scope.ServiceProvider.GetRequiredService<ProductBudgetService>().SetProductAsync(products.Single(p => p.Name == "Бира кен 0,5 л").Id, beer, default);
            Assert.True(await scope.ServiceProvider.GetRequiredService<ReceiptSplitService>().SplitAsync(payment, default));
        }

        await app.OpenPageAsync("Цени");
        await app.ClickAsync("Продукти в бюджета");
        await AppUnderTest.WaitForAsync(() => app.Shows("1 плащане е разделено по бележката"), "разделеното плащане");
        app.Snap("computer-product-budget-split");

        await app.ClickAsync("Върни в едно");

        await AppUnderTest.WaitForAsync(() => !app.Shows("1 плащане е разделено по бележката"), "върнатото плащане");
        using var after = app.Services.CreateScope();
        var parts = await after.ServiceProvider.GetRequiredService<TransactionSplitService>().GetAsync(payment, default);
        Assert.Equal([7.50m], parts.Parts.Select(p => p.Amount));
    }

    [AvaloniaFact]
    public async Task OnAPhone_TheReceiptButtonFits()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Phone);
        var (payment, _) = await PaidReceiptAsync(app);

        var split = app.Services.GetRequiredService<SplitEditorViewModel>();
        await split.InitializeAsync(payment);
        app.Services.GetRequiredService<IDialogHost>().Show(split);
        await AppUnderTest.SettleAsync();

        Assert.True(split.HasReceipt);
        Assert.Empty(Layout.Problems(app.Window));
        app.Snap("phone-split-with-receipt");
    }

    [AvaloniaFact]
    public async Task APaymentWithoutAReceipt_HasNoReceiptButton()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Phone);
        var (payment, _) = await PaidReceiptAsync(app, withReceipt: false);

        var split = app.Services.GetRequiredService<SplitEditorViewModel>();
        await split.InitializeAsync(payment);
        app.Services.GetRequiredService<IDialogHost>().Show(split);
        await AppUnderTest.SettleAsync();

        Assert.False(split.HasReceipt);
        Assert.False(app.Shows("По бележката"));
        app.Snap("phone-split-without-receipt");
    }

    /// <summary>A 7,50 € food payment and, if asked, its receipt; returns the payment and a „Бира“ category.</summary>
    private static async Task<(Guid Payment, Guid Beer)> PaidReceiptAsync(AppUnderTest app, bool withReceipt = true)
    {
        using var scope = app.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var lookups = sp.GetRequiredService<ILookupQueries>();
        var account = (await lookups.AccountsAsync(default)).First(a => a.Currency == "EUR").Id;
        var categories = await lookups.CategoriesAsync(default);
        var food = categories.First(c => c.Kind == CategoryKind.Expense).Id;
        var beer = await sp.GetRequiredService<Application.Categories.CategoryService>()
            .CreateAsync(new Application.Categories.CategoryInput("Бира", CategoryKind.Expense, null, null, null, BudgetGroup.Other), default);
        var at = DateTimeOffset.Now.AddHours(-1);
        var payment = await sp.GetRequiredService<TransactionService>().CreateAsync(
            new TransactionInput(TransactionKind.Expense, at, 7.50m, account, null, null, food, null, "Супермаркет", null), default);
        if (withReceipt)
        {
            await sp.GetRequiredService<ReceiptEntryService>().SaveAsync(null, new ReceiptInput("Супермаркет", at, null, null,
                [new("Хляб", 1, QuantityUnit.Piece, 3.00m), new("Бира кен 0,5 л", 3, QuantityUnit.Piece, 1.50m)], [payment]), default);
        }

        return (payment, beer);
    }
}
