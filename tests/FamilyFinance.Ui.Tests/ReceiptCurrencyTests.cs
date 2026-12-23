using Avalonia.Headless.XUnit;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Domain.Receipts;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.ViewModels;
using FamilyFinance.Ui.ViewModels.Dialogs;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.Tests;

/// <summary>A receipt from abroad (an invented café, in lei) opened in the editor on both screen sizes.</summary>
public sealed class ReceiptCurrencyTests
{
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AReceiptInLei_IsOpenedAndSavedInLei(bool onPhone)
    {
        await using var app = await AppUnderTest.StartAsync(onPhone ? AppUnderTest.Phone : AppUnderTest.Computer);
        var id = await SaveReceiptInLeiAsync(app);
        var editor = ActivatorUtilities.CreateInstance<ReceiptEditorViewModel>(app.Services);
        await editor.InitializeForEditAsync(id);
        app.Services.GetRequiredService<DialogHost>().Show(editor);
        await AppUnderTest.WaitForAsync(() => app.Shows("Редакция на бележка"), "редакцията на бележката");
        await AppUnderTest.SettleAsync();
        app.Snap(onPhone ? "phone-receipt-in-lei" : "receipt-in-lei");

        Assert.Empty(Layout.Problems(app.Window));
        Assert.Equal("RON", editor.Lines.Currency); // still chosen after the drop-down is on screen
        Assert.True(app.Shows("23,00 RON"));

        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Null(editor.Error);
        Assert.Equal("RON", (await OpenAsync(app, id)).Currency);
    }

    private static async Task<Guid> SaveReceiptInLeiAsync(AppUnderTest app)
    {
        using var scope = app.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ReceiptEntryService>().SaveAsync(
            null,
            new ReceiptInput("Кафене Ябълка", DateTimeOffset.Now, null, null, [new ReceiptLineInput("Лате (заведение)", 1m, QuantityUnit.Piece, 23m)], [], Currency: "RON"),
            CancellationToken.None);
    }

    private static async Task<ReceiptInput> OpenAsync(AppUnderTest app, Guid id)
    {
        using var scope = app.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ReceiptEntryService>().GetAsync(id, CancellationToken.None);
    }
}
