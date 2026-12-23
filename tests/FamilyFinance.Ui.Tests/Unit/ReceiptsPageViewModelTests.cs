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
            () => new ReceiptExportViewModel(new InlineScoped<IReceiptExportService>(new FakeReceiptExportService()), new FakeFilePicker(), _state));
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
    public async Task NothingSuspicious_HidesTheSwitch()
    {
        _queries.Receipts.Add(Receipt("Ябълка", 11, 10, isLinked: true));

        await _page.LoadAsync();

        Assert.False(_page.CanFilterSuspicious);
        Assert.False(Assert.Single(_page.Receipts).HasProblems);
    }
}
