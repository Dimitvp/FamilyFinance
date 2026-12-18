using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Queries;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.ViewModels.Dialogs;
using FamilyFinance.Ui.Visuals;
using FamilyFinance.Domain.Transactions;
using Material.Icons;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>Money Manager-style daily list for one month, with month totals and quick add.</summary>
public sealed partial class TransactionsPageViewModel : PageViewModel
{
    private readonly IScopeRunner scopes;
    private readonly IDialogHost dialogs;
    private readonly Func<TransactionEditorViewModel> newEditor;
    private readonly IFilePicker filePicker;

    public TransactionsPageViewModel(AppState state, IScopeRunner scopes, IDialogHost dialogs, Func<TransactionEditorViewModel> newEditor, TransactionSearchViewModel search, QuickEntryViewModel quick, IFilePicker filePicker)
        : base(state)
    {
        this.scopes = scopes;
        this.dialogs = dialogs;
        this.newEditor = newEditor;
        Search = search;
        Search.Changed += async (_, _) => await LoadAsync();
        Quick = quick;
        this.filePicker = filePicker;
        Quick.Added += async (_, _) => await LoadAsync();
    }

    /// <summary>Unusual spending this month (already happened, not forecast).</summary>
    public ObservableCollection<string> Alerts { get; } = [];

    public bool HasAlerts => Alerts.Count > 0 && !IsSearching;

    /// <summary>Closed by default: one line, so the list keeps the screen.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AlertsChevron))]
    private bool _alertsExpanded;

    public string AlertsSummary => Alerts.Count == 1
        ? "1 необичаен разход този месец"
        : $"{Alerts.Count} необичайни разхода този месец";

    public Material.Icons.MaterialIconKind AlertsChevron => AlertsExpanded ? Material.Icons.MaterialIconKind.ChevronUp : Material.Icons.MaterialIconKind.ChevronDown;

    [RelayCommand]
    private void ToggleAlerts() => AlertsExpanded = !AlertsExpanded;

    partial void OnIsSearchingChanged(bool value) => OnPropertyChanged(nameof(HasAlerts));

    /// <summary>"12,50 храна лидл" + Enter.</summary>
    public QuickEntryViewModel Quick { get; }

    [ObservableProperty]
    private bool _isSearching;

    [ObservableProperty]
    private string _resultInfo = string.Empty;

    [ObservableProperty]
    private string _thirdLabel = "Остават";

    [ObservableProperty]
    private string _income = Formats.Money(0);

    [ObservableProperty]
    private string _expense = Formats.Money(0);

    [ObservableProperty]
    private string _net = Formats.Money(0);

    /// <summary>Explains "Остават" when loan installments or borrowing are part of it.</summary>
    [ObservableProperty]
    private string _netNote = string.Empty;

    [ObservableProperty]
    private bool _isEmpty = true;

    /// <summary>Clicking the "Приходи" or "Разходи" card shows only those; clicking it again (or "Остават") shows all.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsIncomes), nameof(ShowsExpenses), nameof(ShowsAll), nameof(ListNote))]
    private ListFilter _listFilter = ListFilter.All;

    private IReadOnlyList<TransactionListItem> _items = [];

    public bool ShowsIncomes => ListFilter == ListFilter.Incomes;

    public bool ShowsExpenses => ListFilter == ListFilter.Expenses;

    public bool ShowsAll => ListFilter == ListFilter.All;

    public string ListNote => ListFilter switch
    {
        ListFilter.Incomes => "Показани са само приходите",
        ListFilter.Expenses => "Показани са само разходите (и възстановяванията)",
        _ => string.Empty,
    };

    public override string Title => "Транзакции";

    /// <summary>The days drawn so far: the first <see cref="PageSize"/> records or so, then more on request.</summary>
    public ObservableCollection<DayGroup> Days { get; } = [];

    /// <summary>
    /// Records are drawn about this many at a time (whole days): a full month drawn at once kept the phone's screen
    /// still for a second, at start and on every visit.
    /// </summary>
    public const int PageSize = 40;

    /// <summary>Every day of the month (or search) with the kind chosen; <see cref="Days"/> is its beginning.</summary>
    private IReadOnlyList<DayGroup> _allDays = [];

    /// <summary>How many records are not drawn yet.</summary>
    public int More => _allDays.Skip(Days.Count).Sum(d => d.Rows.Count);

    public bool HasMore => Days.Count < _allDays.Count;

    public string MoreText => $"Покажи още ({More})";

    public TransactionSearchViewModel Search { get; }

    public string EmptyTitle => IsSearching ? "Няма намерени транзакции" : "Няма записи за този месец";

    public string EmptyHint => IsSearching
        ? "Опитай с по-малко думи, друга сума или по-широк период."
        : "Добави разход с бутона „+“ или внеси извлечение от банката от Настройки → „Внеси файл“.";

    /// <summary>Counts the loads, so a slower earlier one never overwrites a later one.</summary>
    private int _loads;

    public override async Task LoadAsync()
    {
        await Quick.LoadAsync();
        IsSearching = Search.IsActive;
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyHint));
        if (IsSearching)
        {
            await LoadSearchAsync();
            return;
        }

        ThirdLabel = "Остават";
        ResultInfo = string.Empty;
        var (month, filter, load) = (State.Month, State.Filter, ++_loads);
        var (summary, history) = await scopes.RunInBackgroundAsync(async sp => // the month's reading kept the phone's screen still
        {
            var queries = sp.GetRequiredService<ITransactionQueries>();
            return (await queries.GetMonthAsync(month.Year, month.Month, filter, CancellationToken.None),
                await queries.SpendingHistoryAsync(month.Year, month.Month, Application.Reports.SpendingAlerts.Months, filter, CancellationToken.None));
        });
        if (load != _loads)
        {
            return; // another month or person was chosen meanwhile; its own load shows it
        }

        Alerts.Clear();
        foreach (var alert in Application.Reports.SpendingAlerts.Find(history, Formats.BaseSymbol).Take(4))
        {
            Alerts.Add(alert.Message);
        }

        OnPropertyChanged(nameof(HasAlerts));
        OnPropertyChanged(nameof(AlertsSummary));

        Income = Formats.Money(summary.IncomeEur);
        Expense = Formats.Money(summary.ExpenseEur);
        Net = Formats.Money(summary.NetEur);
        NetNote = string.Join(" · ", new[]
        {
            summary.LoanPaymentsEur > 0m ? $"− вноски по кредити {Formats.Money(summary.LoanPaymentsEur)}" : null,
            summary.BorrowedEur > 0m ? $"+ взети на заем {Formats.Money(summary.BorrowedEur)}" : null,
        }.OfType<string>());

        Show(summary.Items);
    }

    [RelayCommand]
    private void ToggleIncomes() => ListFilter = ShowsIncomes ? ListFilter.All : ListFilter.Incomes;

    [RelayCommand]
    private void ToggleExpenses() => ListFilter = ShowsExpenses ? ListFilter.All : ListFilter.Expenses;

    [RelayCommand]
    private void ShowAllRecords() => ListFilter = ListFilter.All;

    partial void OnListFilterChanged(ListFilter value) => Rebuild();

    /// <summary>Groups the loaded records by day, keeping only the kind chosen with the cards, and draws the first page.</summary>
    private void Rebuild()
    {
        // A payment split across categories is one row: one payment, one amount, its parts written under it.
        var rows = _items
            .GroupBy(i => i.SplitGroupId ?? i.Id)
            .Select(g => g.Count() == 1 ? new TransactionRow(g.First(), Edit) : TransactionRow.Split(g.Key, [.. g], Edit))
            .OrderByDescending(r => r.At)
            .Where(r => ListFilter switch
        {
            ListFilter.Incomes => r.CountsAsIncome,
            ListFilter.Expenses => r.IsExpense || r.IsRefund,
            _ => true,
        });
        _allDays = [.. rows.GroupBy(r => r.Day).Select(day => new DayGroup(day.Key, [.. day]))];
        Days.Clear();
        ShowMore();
        IsEmpty = _allDays.Count == 0;
    }

    /// <summary>Draws the next whole days, until about <see cref="PageSize"/> more records are on screen.</summary>
    [RelayCommand]
    private void ShowMore()
    {
        var added = 0;
        while (Days.Count < _allDays.Count && added < PageSize)
        {
            var day = _allDays[Days.Count];
            Days.Add(day);
            added += day.Rows.Count;
        }

        OnPropertyChanged(nameof(More));
        OnPropertyChanged(nameof(HasMore));
        OnPropertyChanged(nameof(MoreText));
    }

    /// <summary>What is on screen - the search, or the month - with every row, to Excel or CSV.</summary>
    [RelayCommand]
    private async Task ExportAsync(Application.Export.ExportFormat format)
    {
        var criteria = Search.IsActive
            ? Search.Build(State.Filter, DateOnly.FromDateTime(DateTime.Today))
            : new Application.Search.TransactionSearch(State.Filter, [], From: State.Month, To: State.Month.AddMonths(1).AddDays(-1));
        var name = Search.IsActive ? "Транзакции - търсене" : $"Транзакции {State.Month:yyyy-MM}";
        var extension = format == Application.Export.ExportFormat.Excel ? "xlsx" : "csv";
        await using var file = await filePicker.SaveAsync("Износ на транзакциите", $"{name}.{extension}", extension);
        if (file is null)
        {
            return;
        }

        var count = await scopes.RunAsync(sp => sp.GetRequiredService<Application.Export.TransactionExportService>().ExportAsync(criteria, format, file, CancellationToken.None));
        ResultInfo = $"Изнесени {count} транзакции.";
    }

    private async Task LoadSearchAsync()
    {
        var criteria = Search.Build(State.Filter, DateOnly.FromDateTime(DateTime.Today));
        var result = await scopes.RunAsync(sp => sp.GetRequiredService<ITransactionQueries>().SearchAsync(criteria, CancellationToken.None));

        Income = Formats.Money(result.IncomeEur);
        Expense = Formats.Money(result.ExpenseEur);
        ThirdLabel = "Намерени";
        NetNote = string.Empty;
        Net = result.Count.ToString(Formats.Bulgarian);
        ResultInfo = result.IsTruncated
            ? $"Намерени {result.Count} - показани са последните {result.Items.Count}. Сумите горе са за всички."
            : $"Намерени {result.Count} {(result.Count == 1 ? "транзакция" : "транзакции")}";

        Show(result.Items);
    }

    /// <summary>Coming back to the page usually finds the same records: what is drawn stays (no redraw, no jump).</summary>
    private void Show(IReadOnlyList<TransactionListItem> items)
    {
        if (items.SequenceEqual(_items) && _allDays.Count > 0)
        {
            return;
        }

        _items = items;
        Rebuild();
    }

    [RelayCommand]
    private async Task AddAsync()
    {
        var editor = newEditor();
        await editor.InitializeForNewAsync(State.Month);
        dialogs.Show(editor);
    }

    private async void Edit(Guid id)
    {
        var editor = newEditor();
        await editor.InitializeForEditAsync(id);
        dialogs.Show(editor);
    }
}

public sealed class DayGroup(DateOnly date, IReadOnlyList<TransactionRow> rows)
{
    public string Day { get; } = date.Day.ToString("00", Formats.Bulgarian);

    public string Weekday { get; } = Formats.Bulgarian.DateTimeFormat.GetAbbreviatedDayName(date.DayOfWeek);

    public string MonthYear { get; } = date.ToString("MM.yyyy", Formats.Bulgarian);

    public bool IsWeekend { get; } = date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;

    public string Income { get; } = Format(Total(rows, r => r.CountsAsIncome));

    /// <summary>Spending of the day: refunds lower it, as in the month totals.</summary>
    public string Expense { get; } = Format(Total(rows, r => r.IsExpense) - Total(rows, r => r.IsRefund));

    public IReadOnlyList<TransactionRow> Rows { get; } = rows;

    private static decimal Total(IEnumerable<TransactionRow> rows, Func<TransactionRow, bool> filter) =>
        rows.Where(filter).Sum(r => r.AmountInBase);

    private static string Format(decimal total) => total == 0m ? string.Empty : Formats.Money(total);
}

public sealed class TransactionRow
{
    public TransactionRow(TransactionListItem item, Action<Guid> edit)
    {
        var visual = item.Kind switch
        {
            TransactionKind.Transfer => CategoryVisuals.ForTransfer,
            TransactionKind.BalanceAdjustment => CategoryVisuals.ForAdjustment,
            _ => CategoryVisuals.For(item.Look.Icon, item.Look.Color, item.ParentCategory is null ? item.Title : $"{item.ParentCategory} {item.Title}"),
        };
        Icon = visual.Icon;
        Color = visual.Color;
        IsRefund = item.Kind == TransactionKind.Refund;
        CountsAsIncome = item.Kind == TransactionKind.Income;
        var category = item.ParentCategory is null ? item.Title : $"{item.ParentCategory} · {item.Title}";
        Category = IsRefund ? $"Възстановено · {category}" : category;
        Note = string.IsNullOrWhiteSpace(item.Note) ? Category : item.Note;
        Account = item.TargetAccountName is null ? item.AccountName : $"{item.AccountName} → {item.TargetAccountName}";
        Time = item.OccurredAt.ToString("HH:mm", Formats.Bulgarian);
        Day = DateOnly.FromDateTime(item.OccurredAt.Date);
        Amount = Formats.Money(item.Amount, item.Currency);
        AmountInBase = item.AmountInBase;
        IsIncome = item.Kind is TransactionKind.Income or TransactionKind.BalanceAdjustment or TransactionKind.Refund;
        IsExpense = item.Kind == TransactionKind.Expense;
        IsTransfer = item.Kind == TransactionKind.Transfer;
        HasReceipt = item.HasReceipt;
        HasAttachments = item.HasAttachments;
        At = item.OccurredAt;
        EditCommand = new RelayCommand(() => edit(item.Id));
    }

    /// <summary>
    /// A payment split across categories, as the one payment it is: the main part's look, note and receipt, the whole
    /// amount, and the parts in place of the category ("Разделено: Food 61,00 € + Бира 10,00 €").
    /// </summary>
    public static TransactionRow Split(Guid mainId, IReadOnlyList<TransactionListItem> parts, Action<Guid> edit)
    {
        ArgumentNullException.ThrowIfNull(parts);
        var ordered = parts.OrderBy(p => p.Id == mainId ? 0 : 1).ThenByDescending(p => p.AmountInBase).ToList();
        var main = ordered[0];
        var whole = main with
        {
            Amount = ordered.Sum(p => p.Amount),
            AmountInBase = ordered.Sum(p => p.AmountInBase),
            HasReceipt = ordered.Any(p => p.HasReceipt),
            HasAttachments = ordered.Any(p => p.HasAttachments),
        };
        var row = new TransactionRow(whole, edit, "Разделено: " + string.Join(" + ", ordered.Select(p =>
            $"{(p.ParentCategory is null ? p.Title : $"{p.ParentCategory} › {p.Title}")} {Formats.Money(p.Amount, p.Currency)}")));
        return row;
    }

    private TransactionRow(TransactionListItem whole, Action<Guid> edit, string parts)
        : this(whole, edit)
    {
        Category = parts;
        Note = string.IsNullOrWhiteSpace(whole.Note) ? parts : whole.Note;
        IsSplit = true;
    }

    /// <summary>When it happened, to keep the day in order once split parts are joined into one row.</summary>
    public DateTimeOffset At { get; }

    /// <summary>One payment split across categories (its parts are in <see cref="Category"/>).</summary>
    public bool IsSplit { get; }

    public MaterialIconKind Icon { get; }

    public string Color { get; }

    public string Category { get; private set; }

    public string Note { get; private set; }

    public string Account { get; }

    public string Time { get; }

    public string Amount { get; }

    public decimal AmountInBase { get; }

    public bool IsIncome { get; }

    public bool IsExpense { get; }

    public bool IsTransfer { get; }

    public bool HasReceipt { get; }

    public bool HasAttachments { get; }

    public bool IsRefund { get; }

    public DateOnly Day { get; }

    /// <summary>Real income only; refunds and balance corrections are shown in blue but are not income.</summary>
    public bool CountsAsIncome { get; }

    public IRelayCommand EditCommand { get; }
}

/// <summary>Which records the list shows, chosen with the summary cards.</summary>
public enum ListFilter
{
    All,
    Incomes,
    Expenses,
}
