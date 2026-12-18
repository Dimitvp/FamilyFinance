using Avalonia.Headless.XUnit;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Transactions;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Ui.ViewModels.Pages;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.Tests;

/// <summary>
/// A full month drawn at once kept the phone's screen still for a second: Транзакции draws whole days, about a page of
/// records at a time, and coming back with nothing changed draws nothing again. Invented data only.
/// </summary>
public sealed class TransactionsPagingTests
{
    private const int DaysWithPayments = 20;
    private const int PaymentsPerDay = 4;

    [AvaloniaFact]
    public async Task ABusyMonth_IsDrawnAPageAtATime_AndShowMoreDrawsTheRest()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Phone);
        var month = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-1);
        await AddPaymentsAsync(app, month);
        await app.OpenPageAsync("Транзакции");
        var page = Assert.IsType<TransactionsPageViewModel>(app.Shell.CurrentPage);

        page.State.Month = month;
        await page.LoadAsync();

        var drawn = Rows(page);
        Assert.True(page.HasMore);
        Assert.InRange(drawn, TransactionsPageViewModel.PageSize, TransactionsPageViewModel.PageSize + PaymentsPerDay);
        var total = drawn + page.More;
        Assert.True(total >= DaysWithPayments * PaymentsPerDay);

        while (page.HasMore)
        {
            page.ShowMoreCommand.Execute(null);
        }

        Assert.Equal(total, Rows(page));
        Assert.Equal(0, page.More);
        await AppUnderTest.SettleAsync();
        Assert.Empty(Layout.Problems(app.Window));
    }

    [AvaloniaFact]
    public async Task ComingBack_WithNothingChanged_KeepsWhatIsDrawn()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Computer);
        var month = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-1);
        await AddPaymentsAsync(app, month);
        await app.OpenPageAsync("Транзакции");
        var page = Assert.IsType<TransactionsPageViewModel>(app.Shell.CurrentPage);
        page.State.Month = month;
        await page.LoadAsync();
        var first = page.Days[0];

        await page.LoadAsync();

        Assert.Same(first, page.Days[0]);
    }

    private static int Rows(TransactionsPageViewModel page) => page.Days.Sum(d => d.Rows.Count);

    /// <summary>Small invented payments on the first days of <paramref name="month"/>, a few a day.</summary>
    private static async Task AddPaymentsAsync(AppUnderTest app, DateOnly month)
    {
        using var scope = app.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var lookups = sp.GetRequiredService<ILookupQueries>();
        var account = (await lookups.AccountsAsync(default)).First(a => a.Currency == "EUR").Id;
        var category = (await lookups.CategoriesAsync(default)).First(c => c.Kind == CategoryKind.Expense && c.ParentId is null).Id;
        var transactions = sp.GetRequiredService<TransactionService>();
        for (var day = 0; day < DaysWithPayments; day++)
        {
            for (var i = 0; i < PaymentsPerDay; i++)
            {
                var at = new DateTimeOffset(month.AddDays(day).ToDateTime(new TimeOnly(9 + i, 15)));
                await transactions.CreateAsync(new TransactionInput(TransactionKind.Expense, at, 1.10m + i, account, null, null, category, null, $"Проба {day}-{i}", null), default);
            }
        }
    }
}
