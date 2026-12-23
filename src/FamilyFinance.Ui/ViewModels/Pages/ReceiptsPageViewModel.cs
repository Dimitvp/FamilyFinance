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
/// „Съмнителни“ lists every receipt whose payments look like another receipt's (sum or time far off), with the reasons,
/// so a wrong link can be found without opening every receipt. Nothing is changed here: the user opens one and decides.
/// </summary>
public sealed partial class ReceiptsPageViewModel(
    AppState state,
    IScoped<IReceiptQueries> queries,
    IScoped<IReceiptLinkAudit> audit,
    IDialogHost dialogs,
    Func<ReceiptDetailViewModel> newDetail,
    Func<ReceiptEditorViewModel> newEditor,
    Func<ReceiptExportViewModel> newExport)
    : PageViewModel(state)
{
    [ObservableProperty]
    private string _summary = string.Empty;

    [ObservableProperty]
    private bool _isEmpty = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyTitle), nameof(EmptyHint), nameof(SpansMonths))]
    private bool _showUnlinkedOnly;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UnlinkedFilterText), nameof(CanFilterUnlinked))]
    private int _unlinkedCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyTitle), nameof(EmptyHint), nameof(SpansMonths))]
    private bool _showSuspiciousOnly;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SuspiciousFilterText), nameof(CanFilterSuspicious))]
    private int _suspiciousCount;

    public override string Title => "Бележки";

    public ObservableCollection<ReceiptRow> Receipts { get; } = [];

    public string UnlinkedFilterText => $"Само несвързани ({UnlinkedCount})";

    /// <summary>The switch shows while there is something to find, or to switch it back off.</summary>
    public bool CanFilterUnlinked => UnlinkedCount > 0 || ShowUnlinkedOnly;

    public string SuspiciousFilterText => $"Съмнителни ({SuspiciousCount})";

    public bool CanFilterSuspicious => SuspiciousCount > 0 || ShowSuspiciousOnly;

    /// <summary>A filter is on: the list is from all months, so the month switch hides.</summary>
    public bool SpansMonths => ShowUnlinkedOnly || ShowSuspiciousOnly;

    public string EmptyTitle => ShowSuspiciousOnly ? "Няма съмнителни връзки"
        : ShowUnlinkedOnly ? "Всички бележки са свързани с транзакция"
        : "Няма бележки за този месец";

    public string EmptyHint => ShowSuspiciousOnly ? "Сумата и часът на плащанията съвпадат с бележките им."
        : ShowUnlinkedOnly ? "Няма бележка без плащане."
        : "Добави я с „Нова бележка“ или внеси „Касови бележки.json“ от Настройки.";

    public override async Task LoadAsync()
    {
        var (receipts, unlinked) = await queries.RunAsync(async q =>
        {
            var unlinkedNow = await q.UnlinkedAsync(State.Filter, CancellationToken.None);
            var month = ShowUnlinkedOnly || ShowSuspiciousOnly
                ? []
                : await q.ListAsync(State.Month.Year, State.Month.Month, State.Filter, CancellationToken.None);
            return (month, unlinkedNow);
        });
        var suspicious = await audit.RunAsync(a => a.FindSuspiciousAsync(State.Filter, CancellationToken.None));

        IReadOnlyList<ReceiptSummary> shown = ShowSuspiciousOnly ? [.. suspicious.Select(s => s.Receipt)] : ShowUnlinkedOnly ? unlinked : receipts;
        var problems = suspicious.ToDictionary(s => s.Receipt.Id, s => ReceiptProblemText.Describe(s.Problems));
        Receipts.Clear();
        foreach (var r in shown)
        {
            Receipts.Add(new ReceiptRow(r, Open, withDate: SpansMonths, problems: problems.GetValueOrDefault(r.Id)));
        }

        UnlinkedCount = unlinked.Count;
        SuspiciousCount = suspicious.Count;
        Summary = SummaryOf(shown);
        IsEmpty = shown.Count == 0;
    }

    /// <summary>The two filters exclude each other: turning one on turns the other off.</summary>
    partial void OnShowUnlinkedOnlyChanged(bool value)
    {
        if (value && ShowSuspiciousOnly)
        {
            ShowSuspiciousOnly = false;
            return;
        }

        _ = LoadAsync();
    }

    partial void OnShowSuspiciousOnlyChanged(bool value)
    {
        if (value && ShowUnlinkedOnly)
        {
            ShowUnlinkedOnly = false;
            return;
        }

        _ = LoadAsync();
    }

    private string SummaryOf(IReadOnlyList<ReceiptSummary> list)
    {
        if (list.Count == 0)
        {
            return string.Empty;
        }

        var eur = list.Where(r => r.Currency == Formats.BaseCurrency).Sum(r => r.Total);
        var lines = list.Sum(r => r.Lines);
        var receipts = $"{list.Count} {(list.Count == 1 ? "бележка" : "бележки")}";
        return ShowSuspiciousOnly ? $"{receipts} с плащания, които може да са на друга бележка"
            : ShowUnlinkedOnly ? $"{receipts} без транзакция · {Formats.Money(eur)}"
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

    /// <summary>Asks for a period and saves its receipts with their products to a file; starts from the month shown.</summary>
    [RelayCommand]
    private void Export()
    {
        var export = newExport();
        export.InitializeFor(State.Month);
        dialogs.Show(export);
    }

    private async void Open(Guid id)
    {
        var detail = newDetail();
        await detail.InitializeAsync(id);
        dialogs.Show(detail);
    }
}

/// <param name="withDate">Show the full date: the list spans months.</param>
/// <param name="problems">Why its payments look wrong, or null when they look right.</param>
public sealed class ReceiptRow(ReceiptSummary r, Action<Guid> open, bool withDate = false, string? problems = null)
{
    public string Merchant { get; } = r.Merchant;

    public string Store { get; } = string.Equals(r.Store, r.Merchant, StringComparison.OrdinalIgnoreCase) ? string.Empty : r.Store;

    public string Day { get; } = r.IssuedAt.ToString("dd", Formats.Bulgarian);

    public string When { get; } = r.IssuedAt.ToString(withDate ? "dd.MM.yyyy, ddd, HH:mm" : "ddd, HH:mm", Formats.Bulgarian);

    public string Items { get; } = r.Lines == 0 ? "без артикули" : $"{r.Lines} артикула";

    public string Total { get; } = Formats.Money(r.Total, r.Currency);

    public bool IsLinked { get; } = r.IsLinked;

    public string Problems { get; } = problems ?? string.Empty;

    public bool HasProblems { get; } = !string.IsNullOrEmpty(problems);

    public IRelayCommand OpenCommand { get; } = new RelayCommand(() => open(r.Id));
}
