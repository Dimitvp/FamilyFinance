using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Search;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.ViewModels.Dialogs;
using FamilyFinance.Domain.Transactions;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Pages;

public enum SearchPeriod
{
    AllTime,
    ThisMonth,
    LastThreeMonths,
    ThisYear,
    LastYear,
    Custom,
}

/// <summary>Category in a picker; sub-categories are indented under their parent.</summary>
public sealed record CategoryChoice(Guid? Id, string Name, bool IsChild)
{
    public string Display => IsChild ? "    " + Name : Name;

    public override string ToString() => Display;
}

public sealed record AccountChoice(Guid? Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>
/// Search box and filters of the transactions page. Raises <see cref="Changed"/> 300 ms after the last edit,
/// so typing does not run a search per keystroke.
/// </summary>
public sealed partial class TransactionSearchViewModel : ViewModelBase
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(300);
    private readonly IScopeRunner _scopes;
    private int _version;
    private bool _lookupsLoaded;
    private bool _suspended;

    [ObservableProperty] private string _text = string.Empty;
    [ObservableProperty] private bool _isPanelOpen;
    [ObservableProperty] private Choice<SearchPeriod> _period;
    [ObservableProperty] private DateTime? _from;
    [ObservableProperty] private DateTime? _to;
    [ObservableProperty] private bool _expenses;
    [ObservableProperty] private bool _incomes;
    [ObservableProperty] private bool _transfers;
    [ObservableProperty] private CategoryChoice? _category;
    [ObservableProperty] private AccountChoice? _account;
    [ObservableProperty] private string _amountMin = string.Empty;
    [ObservableProperty] private string _amountMax = string.Empty;

    public TransactionSearchViewModel(IScopeRunner scopes)
    {
        _scopes = scopes;
        _period = Periods[0];
        PropertyChanged += OnAnyChanged;
    }

    public event EventHandler? Changed;

    public IReadOnlyList<Choice<SearchPeriod>> Periods { get; } =
    [
        new(SearchPeriod.AllTime, "Всички дати"),
        new(SearchPeriod.ThisMonth, "Този месец"),
        new(SearchPeriod.LastThreeMonths, "Последните 3 месеца"),
        new(SearchPeriod.ThisYear, "Тази година"),
        new(SearchPeriod.LastYear, "Миналата година"),
        new(SearchPeriod.Custom, "Избран период…"),
    ];

    public ObservableCollection<CategoryChoice> Categories { get; } = [];

    public ObservableCollection<AccountChoice> Accounts { get; } = [];

    public bool IsCustomPeriod => Period.Value == SearchPeriod.Custom;

    /// <summary>Filters set in the panel (the search text not counted) — shown as a badge on the filter button.</summary>
    public int FilterCount =>
        (Period.Value != SearchPeriod.AllTime ? 1 : 0)
        + (Expenses || Incomes || Transfers ? 1 : 0)
        + (Category?.Id is not null ? 1 : 0)
        + (Account?.Id is not null ? 1 : 0)
        + (PayslipEditorViewModel.Parse(AmountMin) is not null || PayslipEditorViewModel.Parse(AmountMax) is not null ? 1 : 0);

    public bool HasFilters => FilterCount > 0;

    public bool IsActive => !string.IsNullOrWhiteSpace(Text) || HasFilters;

    public async Task EnsureLookupsAsync()
    {
        if (_lookupsLoaded)
        {
            return;
        }

        var (categories, accounts) = await _scopes.RunAsync(async sp =>
        {
            var lookups = sp.GetRequiredService<ILookupQueries>();
            return (await lookups.CategoriesAsync(CancellationToken.None), await lookups.AccountsAsync(CancellationToken.None));
        });

        _suspended = true;
        Categories.Clear();
        Categories.Add(new CategoryChoice(null, "Всички категории", false));
        var children = categories.Where(c => c.ParentId is not null).ToLookup(c => c.ParentId);
        foreach (var parent in categories.Where(c => c.ParentId is null).OrderBy(c => c.Kind).ThenBy(c => c.Name))
        {
            Categories.Add(new CategoryChoice(parent.Id, parent.Name, false));
            foreach (var child in children[parent.Id].OrderBy(c => c.Name))
            {
                Categories.Add(new CategoryChoice(child.Id, child.Name, true));
            }
        }

        Accounts.Clear();
        Accounts.Add(new AccountChoice(null, "Всички сметки"));
        foreach (var a in accounts)
        {
            Accounts.Add(new AccountChoice(a.Id, a.Name));
        }

        Category = Categories[0];
        Account = Accounts[0];
        _suspended = false;
        _lookupsLoaded = true;
    }

    public TransactionSearch Build(OwnerFilter owner, DateOnly today)
    {
        var (words, typedAmount) = SearchTextParser.Parse(Text);
        var min = PayslipEditorViewModel.Parse(AmountMin);
        var max = PayslipEditorViewModel.Parse(AmountMax);
        var amount = min is null && max is null ? typedAmount : new AmountRange(min, max);
        var (from, to) = Range(today);

        HashSet<TransactionKind> kinds = [];
        if (Expenses)
        {
            kinds.Add(TransactionKind.Expense);
            kinds.Add(TransactionKind.Refund);
        }

        if (Incomes) kinds.Add(TransactionKind.Income);
        if (Transfers) kinds.Add(TransactionKind.Transfer);

        return new TransactionSearch(
            owner,
            words,
            amount,
            from,
            to,
            kinds,
            Category?.Id is { } c ? new HashSet<Guid> { c } : null,
            Account?.Id is { } a ? new HashSet<Guid> { a } : null);
    }

    [RelayCommand]
    private async Task TogglePanelAsync()
    {
        await EnsureLookupsAsync();
        IsPanelOpen = !IsPanelOpen;
    }

    [RelayCommand]
    private void Clear()
    {
        _suspended = true;
        Text = string.Empty;
        Period = Periods[0];
        From = To = null;
        Expenses = Incomes = Transfers = false;
        Category = Categories.FirstOrDefault();
        Account = Accounts.FirstOrDefault();
        AmountMin = AmountMax = string.Empty;
        _suspended = false;
        RaiseDerived();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void ClearText() => Text = string.Empty;

    private (DateOnly? From, DateOnly? To) Range(DateOnly today)
    {
        var month = new DateOnly(today.Year, today.Month, 1);
        return Period.Value switch
        {
            SearchPeriod.ThisMonth => (month, month.AddMonths(1).AddDays(-1)),
            SearchPeriod.LastThreeMonths => (month.AddMonths(-2), month.AddMonths(1).AddDays(-1)),
            SearchPeriod.ThisYear => (new DateOnly(today.Year, 1, 1), new DateOnly(today.Year, 12, 31)),
            SearchPeriod.LastYear => (new DateOnly(today.Year - 1, 1, 1), new DateOnly(today.Year - 1, 12, 31)),
            SearchPeriod.Custom => (From is { } f ? DateOnly.FromDateTime(f) : null, To is { } t ? DateOnly.FromDateTime(t) : null),
            _ => (null, null),
        };
    }

    private void OnAnyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_suspended || e.PropertyName is nameof(IsPanelOpen) or nameof(FilterCount) or nameof(HasFilters) or nameof(IsActive) or nameof(IsCustomPeriod))
        {
            return;
        }

        RaiseDerived();
        _ = RaiseChangedLaterAsync();
    }

    private void RaiseDerived()
    {
        OnPropertyChanged(nameof(IsCustomPeriod));
        OnPropertyChanged(nameof(FilterCount));
        OnPropertyChanged(nameof(HasFilters));
        OnPropertyChanged(nameof(IsActive));
    }

    private async Task RaiseChangedLaterAsync()
    {
        var version = ++_version;
        await Task.Delay(Debounce);
        if (version == _version)
        {
            Changed?.Invoke(this, EventArgs.Empty); // only the last edit within the window searches
        }
    }
}
