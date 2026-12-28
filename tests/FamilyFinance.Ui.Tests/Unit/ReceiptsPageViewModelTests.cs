using FamilyFinance.Application.Export;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Ui.Tests.Unit.Fakes;
using FamilyFinance.Ui.ViewModels;
using FamilyFinance.Ui.ViewModels.Dialogs;
using FamilyFinance.Ui.ViewModels.Pages;

namespace FamilyFinance.Ui.Tests.Unit;

/// <summary>„Бележки“ on its own: the month's receipts, „Само несвързани“ for the receipts no payment is linked to, „Съмнителни“ for wrong-looking links.</summary>
public sealed class ReceiptsPageViewModelTests
{
    private static readonly DateOnly November = new(2026, 11, 1);

    private readonly AppState _state = new() { Month = November };
    private readonly FakeReceiptQueries _queries = new();
    private readonly FakeReceiptLinkAudit _audit = new();
    private readonly FakeDialogHost _dialogs = new();
    private readonly ManualClock _clock = new();
    private readonly ReceiptsPageViewModel _page;

    public ReceiptsPageViewModelTests()
    {
        _page = new ReceiptsPageViewModel(
            _state,
            new InlineScoped<IReceiptQueries>(_queries),
            new InlineScoped<IReceiptLinkAudit>(_audit),
            _dialogs,
            () => throw new NotSupportedException("No receipt is opened here."),
            () => throw new NotSupportedException("No receipt is typed in here."),
            () => new ReceiptExportViewModel(new InlineScoped<IReceiptExportService>(new FakeReceiptExportService()), new FakeFilePicker(), _state),
            _clock);
    }

    [Fact]
    public void Export_OpensTheDialog_ForTheMonthShown()
    {
        _page.ExportCommand.Execute(null);

        var export = Assert.IsType<ReceiptExportViewModel>(Assert.Single(_dialogs.Shown));
        Assert.Equal(new DateTime(2026, 11, 1), export.From);
        Assert.Equal(new DateTime(2026, 11, 30), export.To);
    }

    private static ReceiptSummary Receipt(string store, int month, int day, bool isLinked) =>
        new(Guid.NewGuid(), new DateTimeOffset(2026, month, day, 12, 0, 0, TimeSpan.Zero), store, store, 10m, "EUR", 2, isLinked);

    [Fact]
    public async Task LoadAsync_ShowsTheMonth_AndCountsUnlinkedReceiptsOfEveryMonth()
    {
        _queries.Receipts.AddRange(
        [
            Receipt("Ябълка", 11, 10, isLinked: true),
            Receipt("Круша", 11, 12, isLinked: false),
            Receipt("Слива", 7, 26, isLinked: false),
        ]);

        await _page.LoadAsync();

        Assert.Equal(["Круша", "Ябълка"], _page.Receipts.Select(r => r.Merchant));
        Assert.Equal(2, _page.UnlinkedCount);
        Assert.True(_page.CanFilterUnlinked);
        Assert.Equal("Само несвързани (2)", _page.UnlinkedFilterText);
    }

    [Fact]
    public async Task ShowUnlinkedOnly_ListsOnlyUnlinkedReceipts_FromAllMonths_WithTheirDate()
    {
        _queries.Receipts.AddRange(
        [
            Receipt("Ябълка", 11, 10, isLinked: true),
            Receipt("Круша", 11, 12, isLinked: false),
            Receipt("Слива", 7, 26, isLinked: false),
        ]);

        _page.ShowUnlinkedOnly = true;
        await _page.LoadAsync();

        Assert.Equal(["Круша", "Слива"], _page.Receipts.Select(r => r.Merchant));
        Assert.All(_page.Receipts, r => Assert.False(r.IsLinked));
        Assert.StartsWith("26.07.2026", _page.Receipts[1].When, StringComparison.Ordinal);
        Assert.StartsWith("2 бележки без транзакция", _page.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ShowUnlinkedOnly_NothingUnlinked_SaysAllAreLinked()
    {
        _queries.Receipts.Add(Receipt("Ябълка", 11, 10, isLinked: true));

        _page.ShowUnlinkedOnly = true;
        await _page.LoadAsync();

        Assert.True(_page.IsEmpty);
        Assert.Equal("Всички бележки са свързани с транзакция", _page.EmptyTitle);
    }

    [Fact]
    public async Task LoadAsync_NoUnlinkedReceipts_HidesTheSwitch()
    {
        _queries.Receipts.Add(Receipt("Ябълка", 11, 10, isLinked: true));

        await _page.LoadAsync();

        Assert.Equal(0, _page.UnlinkedCount);
        Assert.False(_page.CanFilterUnlinked);
    }

    [Fact]
    public async Task ShowSuspiciousOnly_ListsThem_FromAllMonths_WithTheReasons()
    {
        var cream = Receipt("Аптека", 7, 26, isLinked: true);
        _queries.Receipts.AddRange([Receipt("Ябълка", 11, 10, isLinked: true), cream]);
        _audit.Suspicious.Add(new SuspiciousReceipt(cream, [new PaymentsDoNotAddUp(3, 41.45m, 21.35m, "EUR")]));

        await _page.LoadAsync();
        Assert.Equal("Съмнителни (1)", _page.SuspiciousFilterText);
        Assert.True(_page.CanFilterSuspicious);

        _page.ShowSuspiciousOnly = true;
        await _page.LoadAsync();

        var row = Assert.Single(_page.Receipts);
        Assert.Equal("Аптека", row.Merchant);
        Assert.True(row.HasProblems);
        Assert.StartsWith("3 плащания за общо 41,45", row.Problems, StringComparison.Ordinal);
        Assert.StartsWith("26.07.2026", row.When, StringComparison.Ordinal);
        Assert.True(_page.SpansMonths);
    }

    [Fact]
    public async Task ALikelierPayment_IsNamedOnTheRow_AndCountedInTheSummary()
    {
        var shop = Receipt("Денонощен", 8, 1, isLinked: true);
        var late = Receipt("Ябълка", 7, 20, isLinked: true);
        _queries.Receipts.AddRange([shop, late]);
        var fee = new LinkedPayment(new DateTimeOffset(2026, 7, 31, 15, 51, 0, TimeSpan.Zero), 3.30m, Guid.NewGuid(), "Allianz Card", "такса");
        var beer = new LinkedPayment(new DateTimeOffset(2026, 8, 1, 22, 13, 0, TimeSpan.Zero), 3.30m, Guid.NewGuid(), "Revolut", "бира");
        _audit.Suspicious.Add(new SuspiciousReceipt(shop, [new BetterPaymentExists(fee, beer)]));
        _audit.Suspicious.Add(new SuspiciousReceipt(late, [new PaymentAtAnotherTime(late.IssuedAt.AddHours(5), late.IssuedAt)]));

        _page.ShowSuspiciousOnly = true;
        await _page.LoadAsync();

        Assert.Equal(
            "Вероятно закачена за грешно плащане: 31.07 15:51 Allianz Card 3,30 € „такса“. Без бележка е 01.08 22:13 Revolut 3,30 € „бира“",
            _page.Receipts[0].Problems);
        Assert.Contains("1 вероятно грешни", _page.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheTwoFilters_ExcludeEachOther()
    {
        _queries.Receipts.Add(Receipt("Круша", 11, 12, isLinked: false));

        _page.ShowUnlinkedOnly = true;
        _page.ShowSuspiciousOnly = true;
        await _page.LoadAsync();

        Assert.False(_page.ShowUnlinkedOnly);
        Assert.True(_page.IsEmpty);
        Assert.Equal("Няма съмнителни връзки", _page.EmptyTitle);
    }

    [Fact]
    public async Task Search_ListsWhatItFinds_FromAllMonths_WithTheDateAndTheProducts()
    {
        var july = Receipt("Ябълка", 7, 26, isLinked: true);
        _queries.Receipts.AddRange([july, Receipt("Круша", 11, 12, isLinked: true)]);
        _queries.FoundProducts[july.Id] = ["Мляко", "Хляб"];

        _page.SearchText = "ябълка";
        await _page.LoadAsync();

        var row = Assert.Single(_page.Receipts);
        Assert.StartsWith("26.07.2026", row.When, StringComparison.Ordinal);
        Assert.Equal("Мляко, Хляб", row.FoundProducts);
        Assert.True(_page.SpansMonths);
        Assert.StartsWith("Намерени: 1 бележка", _page.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Search_WithAFilterOn_LooksOnlyAmongItsReceipts()
    {
        _queries.Receipts.AddRange(
        [
            Receipt("Ябълка", 7, 26, isLinked: true),
            Receipt("Ябълка", 8, 2, isLinked: false),
            Receipt("Круша", 11, 12, isLinked: false),
        ]);

        _page.ShowUnlinkedOnly = true;
        _page.SearchText = "ябълка";
        await _page.LoadAsync();

        Assert.StartsWith("02.08.2026", Assert.Single(_page.Receipts).When, StringComparison.Ordinal);
        Assert.Equal(2, _page.UnlinkedCount);
    }

    [Fact]
    public async Task Search_NothingFound_SaysSo_AndClearingShowsTheMonthAgain()
    {
        _queries.Receipts.Add(Receipt("Ябълка", 11, 10, isLinked: true));
        _page.SearchText = "слива";
        await _page.LoadAsync();
        Assert.Equal("Няма намерени бележки", _page.EmptyTitle);
        Assert.True(_page.IsEmpty);

        _page.ClearSearchCommand.Execute(null);
        await _page.LoadAsync();

        Assert.Single(_page.Receipts);
        Assert.False(_page.SpansMonths);
    }

    [Fact]
    public void Typing_SearchesOnce_AfterAPause()
    {
        _queries.Receipts.Add(Receipt("Ябълка", 7, 10, isLinked: true));

        _page.SearchText = "я";
        _page.SearchText = "яб";
        Assert.Empty(_page.Receipts);
        _clock.LetThePausePass();

        Assert.Single(_page.Receipts);
    }

    [Fact]
    public async Task ALongList_IsDrawnAPageAtATime_AndStaysDrawnWhenLoadedAgain()
    {
        const int more = 5;
        _queries.Receipts.AddRange(Enumerable.Range(0, ReceiptsPageViewModel.PageSize + more).Select(i => Receipt("Ябълка", 11, 1 + (i % 28), isLinked: true)));
        await _page.LoadAsync();
        Assert.Equal(ReceiptsPageViewModel.PageSize, _page.Receipts.Count);
        Assert.Equal($"Покажи още ({more})", _page.MoreText);

        _page.ShowMoreCommand.Execute(null);
        await _page.LoadAsync();

        Assert.Equal(ReceiptsPageViewModel.PageSize + more, _page.Receipts.Count);
        Assert.False(_page.HasMore);
    }

    [Fact]
    public async Task NothingSuspicious_HidesTheSwitch()
    {
        _queries.Receipts.Add(Receipt("Ябълка", 11, 10, isLinked: true));

        await _page.LoadAsync();

        Assert.False(_page.CanFilterSuspicious);
        Assert.False(Assert.Single(_page.Receipts).HasProblems);
    }
}
