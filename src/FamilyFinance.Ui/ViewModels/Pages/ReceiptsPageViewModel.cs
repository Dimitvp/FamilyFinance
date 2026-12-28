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
/// The search box looks in all months by store, product or total; with one of the filters on, only among its receipts.
/// </summary>
public sealed partial class ReceiptsPageViewModel : PageViewModel
{
    /// <summary>A search can find hundreds of receipts; they are drawn this many at a time.</summary>
    public const int PageSize = 40;

    private readonly IScoped<IReceiptQueries> _queries;
    private readonly IScoped<IReceiptLinkAudit> _audit;
    private readonly IDialogHost _dialogs;
    private readonly Func<ReceiptDetailViewModel> _newDetail;
    private readonly Func<ReceiptEditorViewModel> _newEditor;
    private readonly Func<ReceiptExportViewModel> _newExport;
    private readonly Debouncer _searchLater;

    /// <summary>Every receipt of the list; <see cref="Receipts"/> is its beginning.</summary>
    private IReadOnlyList<ReceiptRow> _all = [];

    /// <summary>Counts the loads, so a slower earlier one never overwrites a later one.</summary>
    private int _loads;

    /// <summary>How many suspicious receipts have a likelier free or a swapped payment: most likely wrong links, listed first.</summary>
    private int _likelyWrong;

    public ReceiptsPageViewModel(
        AppState state,
        IScoped<IReceiptQueries> queries,
        IScoped<IReceiptLinkAudit> audit,
        IDialogHost dialogs,
        Func<ReceiptDetailViewModel> newDetail,
        Func<ReceiptEditorViewModel> newEditor,
        Func<ReceiptExportViewModel> newExport,
        TimeProvider time)
        : base(state)
    {
        _queries = queries;
        _audit = audit;
        _dialogs = dialogs;
        _newDetail = newDetail;
        _newEditor = newEditor;
        _newExport = newExport;
        _searchLater = new Debouncer(time, () => _ = LoadAsync());
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSearching), nameof(EmptyTitle), nameof(EmptyHint), nameof(SpansMonths))]
    private string _searchText = string.Empty;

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

    public bool IsSearching => !string.IsNullOrWhiteSpace(SearchText);

    /// <summary>A search or a filter is on: the list is from all months, so the month switch hides.</summary>
    public bool SpansMonths => IsSearching || ShowUnlinkedOnly || ShowSuspiciousOnly;

    public bool HasMore => _all.Count > Receipts.Count;

    public string MoreText => $"Покажи още ({_all.Count - Receipts.Count})";

    public string EmptyTitle => IsSearching ? "Няма намерени бележки"
        : ShowSuspiciousOnly ? "Няма съмнителни връзки"
        : ShowUnlinkedOnly ? "Всички бележки са свързани с транзакция"
        : "Няма бележки за този месец";

    public string EmptyHint => IsSearching ? "Опитай с по-малко думи, част от името на магазина или продукта, или друга сума."
        : ShowSuspiciousOnly ? "Сумата и датата на плащанията съвпадат с бележките им."
        : ShowUnlinkedOnly ? "Няма бележка без плащане."
        : "Добави я с „Нова бележка“ или внеси „Касови бележки.json“ от Настройки.";

    public override async Task LoadAsync()
    {
        var (month, filter, text, load) = (State.Month, State.Filter, SearchText, ++_loads);
        var (listed, unlinked) = await _queries.RunInBackgroundAsync(async q =>
        {
            IReadOnlyList<FoundReceipt> receipts = string.IsNullOrWhiteSpace(text)
                ? WithoutProducts(await q.ListAsync(month.Year, month.Month, filter, CancellationToken.None))
                : await q.SearchAsync(text, filter, CancellationToken.None);
            return (receipts, await q.UnlinkedAsync(filter, CancellationToken.None));
        });
        var suspicious = await _audit.RunInBackgroundAsync(a => a.FindSuspiciousAsync(filter, CancellationToken.None));
        if (load != _loads)
        {
            return; // something else was typed or chosen meanwhile; its own load shows it
        }

        var shown = ShowSuspiciousOnly ? Filtered([.. suspicious.Select(s => s.Receipt)], listed)
            : ShowUnlinkedOnly ? Filtered(unlinked, listed)
            : listed;
        var problems = suspicious.ToDictionary(s => s.Receipt.Id, s => ReceiptProblemText.Describe(s.Problems));
        Show([.. shown.Select(f => new ReceiptRow(f.Receipt, Open, SpansMonths, problems.GetValueOrDefault(f.Receipt.Id), f.Products))]);

        UnlinkedCount = unlinked.Count;
        SuspiciousCount = suspicious.Count;
        _likelyWrong = suspicious.Count(s => s.Problems.Any(ReceiptLinkCheck.IsLikelyWrong));
        Summary = SummaryOf([.. shown.Select(f => f.Receipt)]);
        IsEmpty = shown.Count == 0;
    }

    /// <summary>The filter's receipts from every month; while searching, only those the search found.</summary>
    private IReadOnlyList<FoundReceipt> Filtered(IReadOnlyList<ReceiptSummary> receipts, IReadOnlyList<FoundReceipt> found)
    {
        if (!IsSearching)
        {
            return WithoutProducts(receipts);
        }

        var ids = receipts.Select(r => r.Id).ToHashSet();
        return [.. found.Where(f => ids.Contains(f.Receipt.Id))];
    }

    private static IReadOnlyList<FoundReceipt> WithoutProducts(IReadOnlyList<ReceiptSummary> receipts) => [.. receipts.Select(r => new FoundReceipt(r, []))];

    /// <summary>Draws the first page; the same receipts loaded again (one was opened and saved) stay drawn as far as they were.</summary>
    private void Show(IReadOnlyList<ReceiptRow> rows)
    {
        var drawn = rows.Select(r => r.Id).SequenceEqual(_all.Select(r => r.Id)) ? Receipts.Count : 0;
        _all = rows;
        Receipts.Clear();
        Draw(Math.Max(PageSize, drawn));
    }

    [RelayCommand]
    private void ShowMore() => Draw(PageSize);

    private void Draw(int count)
    {
        foreach (var row in _all.Skip(Receipts.Count).Take(count).ToList())
        {
            Receipts.Add(row);
        }

        OnPropertyChanged(nameof(HasMore));
        OnPropertyChanged(nameof(MoreText));
    }

    partial void OnSearchTextChanged(string value) => _ = _searchLater.RunLaterAsync();

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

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
        return IsSearching ? $"Намерени: {receipts} · {Formats.Money(eur)}"
            : ShowSuspiciousOnly ? $"{receipts} с плащания, които може да са на друга бележка"
                + (_likelyWrong > 0 ? $" · {_likelyWrong} вероятно грешни (има по-подходящо или разменено плащане), те са най-отгоре" : string.Empty)
            : ShowUnlinkedOnly ? $"{receipts} без транзакция · {Formats.Money(eur)}"
            : $"{receipts} · {Formats.Money(eur)} · {lines} {(lines == 1 ? "артикул" : "артикула")}";
    }

    /// <summary>A receipt typed in by hand: dated today, or on the 1st when another month is open.</summary>
    [RelayCommand]
    private async Task AddAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var day = today.Year == State.Month.Year && today.Month == State.Month.Month ? today : new DateOnly(State.Month.Year, State.Month.Month, 1);
        var editor = _newEditor();
        await editor.InitializeForNewAsync(day);
        _dialogs.Show(editor);
    }

    /// <summary>Asks for a period and saves its receipts with their products to a file; starts from the month shown.</summary>
    [RelayCommand]
    private void Export()
    {
        var export = _newExport();
        export.InitializeFor(State.Month);
        _dialogs.Show(export);
    }

    private async void Open(Guid id)
    {
        var detail = _newDetail();
        await detail.InitializeAsync(id);
        _dialogs.Show(detail);
    }
}

/// <param name="withDate">Show the full date: the list spans months.</param>
/// <param name="problems">Why its payments look wrong, or null when they look right.</param>
/// <param name="foundProducts">The products a search found it by.</param>
public sealed class ReceiptRow(
    ReceiptSummary r, Action<Guid> open, bool withDate = false, string? problems = null, IReadOnlyList<string>? foundProducts = null)
{
    public Guid Id { get; } = r.Id;

    public string Merchant { get; } = r.Merchant;

    public string Store { get; } = string.Equals(r.Store, r.Merchant, StringComparison.OrdinalIgnoreCase) ? string.Empty : r.Store;

    public string Day { get; } = r.IssuedAt.ToString("dd", Formats.Bulgarian);

    public string When { get; } = r.IssuedAt.ToString(withDate ? "dd.MM.yyyy, ddd, HH:mm" : "ddd, HH:mm", Formats.Bulgarian);

    public string Items { get; } = r.Lines == 0 ? "без артикули" : $"{r.Lines} артикула";

    public string Total { get; } = Formats.Money(r.Total, r.Currency);

    public bool IsLinked { get; } = r.IsLinked;

    public string Problems { get; } = problems ?? string.Empty;

    public bool HasProblems { get; } = !string.IsNullOrEmpty(problems);

    public string FoundProducts { get; } = string.Join(", ", foundProducts ?? []);

    public bool HasFoundProducts { get; } = foundProducts is { Count: > 0 };

    public IRelayCommand OpenCommand { get; } = new RelayCommand(() => open(r.Id));
}
