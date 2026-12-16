using FamilyFinance.Application.Receipts;
using FamilyFinance.Ui.Tests.Unit.Fakes;
using FamilyFinance.Ui.ViewModels;
using FamilyFinance.Ui.ViewModels.Pages;

namespace FamilyFinance.Ui.Tests.Unit;

/// <summary>„Бележки“ on its own: the month's receipts, and „Само несвързани“ for the receipts no payment is linked to.</summary>
public sealed class ReceiptsPageViewModelTests
{
    private static readonly DateOnly November = new(2026, 11, 1);

    private readonly AppState _state = new() { Month = November };
    private readonly FakeReceiptQueries _queries = new();
    private readonly ReceiptsPageViewModel _page;

    public ReceiptsPageViewModelTests()
    {
        _page = new ReceiptsPageViewModel(
            _state,
            new InlineScoped<IReceiptQueries>(_queries),
            new FakeDialogHost(),
            () => throw new NotSupportedException("No receipt is opened here."),
            () => throw new NotSupportedException("No receipt is typed in here."));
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
}
