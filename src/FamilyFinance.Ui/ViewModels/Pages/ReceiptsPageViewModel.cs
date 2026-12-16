using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.ViewModels.Dialogs;
using FamilyFinance.Ui.Visuals;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>
/// "Бележки": the month's receipts; opening one shows its lines and lets the user correct products, and new ones can be typed in.
/// „Само несвързани“ lists instead every receipt no transaction pays, from all months, so a missing payment can be found.
/// </summary>
public sealed partial class ReceiptsPageViewModel(
    AppState state, IScoped<IReceiptQueries> queries, IDialogHost dialogs, Func<ReceiptDetailViewModel> newDetail, Func<ReceiptEditorViewModel> newEditor)
    : PageViewModel(state)
{
    [ObservableProperty]
    private string _summary = string.Empty;

    [ObservableProperty]
    private bool _isEmpty = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyTitle), nameof(EmptyHint))]
    private bool _showUnlinkedOnly;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UnlinkedFilterText), nameof(CanFilterUnlinked))]
    private int _unlinkedCount;

    public override string Title => "Бележки";

    public ObservableCollection<ReceiptRow> Receipts { get; } = [];

    public string UnlinkedFilterText => $"Само несвързани ({UnlinkedCount})";

    /// <summary>The switch shows while there is something to find, or to switch it back off.</summary>
    public bool CanFilterUnlinked => UnlinkedCount > 0 || ShowUnlinkedOnly;

    public string EmptyTitle => ShowUnlinkedOnly ? "Всички бележки са свързани с транзакция" : "Няма бележки за този месец";

    public string EmptyHint => ShowUnlinkedOnly
        ? "Няма бележка без плащане."
        : "Добави я с „Нова бележка“ или внеси „Касови бележки.json“ от Настройки.";

    public override async Task LoadAsync()
    {
        var (shown, unlinked) = await queries.RunAsync(async q =>
        {
            var unlinkedNow = await q.UnlinkedAsync(State.Filter, CancellationToken.None);
            var list = ShowUnlinkedOnly
                ? unlinkedNow
                : await q.ListAsync(State.Month.Year, State.Month.Month, State.Filter, CancellationToken.None);
            return (list, unlinkedNow.Count);
        });

        Receipts.Clear();
        foreach (var r in shown)
        {
            Receipts.Add(new ReceiptRow(r, Open, withDate: ShowUnlinkedOnly));
        }

        UnlinkedCount = unlinked;
        Summary = SummaryOf(shown);
        IsEmpty = shown.Count == 0;
    }

    partial void OnShowUnlinkedOnlyChanged(bool value) => _ = LoadAsync();

    private string SummaryOf(IReadOnlyList<ReceiptSummary> list)
    {
        if (list.Count == 0)
        {
            return string.Empty;
        }

        var eur = list.Where(r => r.Currency == Formats.BaseCurrency).Sum(r => r.Total);
        var lines = list.Sum(r => r.Lines);
        var receipts = $"{list.Count} {(list.Count == 1 ? "бележка" : "бележки")}";
        return ShowUnlinkedOnly
            ? $"{receipts} без транзакция · {Formats.Money(eur)}"
            : $"{receipts} · {Formats.Money(eur)} · {lines} {(lines == 1 ? "артикул" : "артикула")}";
    }

    /// <summary>A receipt typed in by hand: dated today, or on the 1st when another month is open.</summary>
    [RelayCommand]
    private async Task AddAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var day = today.Year == State.Month.Year && today.Month == State.Month.Month ? today : new DateOnly(State.Month.Year, State.Month.Month, 1);
        var editor = newEditor();
        await editor.InitializeForNewAsync(day);
        dialogs.Show(editor);
    }

    private async void Open(Guid id)
    {
        var detail = newDetail();
        await detail.InitializeAsync(id);
        dialogs.Show(detail);
    }
}

/// <param name="withDate">Show the full date: the list spans months.</param>
public sealed class ReceiptRow(ReceiptSummary r, Action<Guid> open, bool withDate = false)
{
    public string Merchant { get; } = r.Merchant;

    public string Store { get; } = string.Equals(r.Store, r.Merchant, StringComparison.OrdinalIgnoreCase) ? string.Empty : r.Store;

    public string Day { get; } = r.IssuedAt.ToString("dd", Formats.Bulgarian);

    public string When { get; } = r.IssuedAt.ToString(withDate ? "dd.MM.yyyy, ddd, HH:mm" : "ddd, HH:mm", Formats.Bulgarian);

    public string Items { get; } = r.Lines == 0 ? "без артикули" : $"{r.Lines} артикула";

    public string Total { get; } = Formats.Money(r.Total, r.Currency);

    public bool IsLinked { get; } = r.IsLinked;

    public IRelayCommand OpenCommand { get; } = new RelayCommand(() => open(r.Id));
}
