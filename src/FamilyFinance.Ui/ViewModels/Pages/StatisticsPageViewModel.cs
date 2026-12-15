using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using FamilyFinance.Application.Queries;
using FamilyFinance.Ui.Controls;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Visuals;
using FamilyFinance.Domain.Transactions;
using Material.Icons;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>Donut by category (expenses or income) and a six-month trend.</summary>
public sealed partial class StatisticsPageViewModel : PageViewModel
{
    private const int TrendMonths = 6;
    private readonly IScopeRunner _scopes;

    [ObservableProperty]
    private bool _showExpenses = true;

    [ObservableProperty]
    private string _total = Formats.Money(0);

    [ObservableProperty]
    private string _averageExpense = Formats.Money(0);

    [ObservableProperty]
    private string _savingsRate = "—";

    [ObservableProperty]
    private CategorySlice? _selected;

    public StatisticsPageViewModel(AppState state, IScopeRunner scopes)
        : base(state) => _scopes = scopes;

    public override string Title => "Статистика";

    public ObservableCollection<CategorySlice> Slices { get; } = [];

    public ObservableCollection<TrendPoint> Trend { get; } = [];

    public string TotalLabel => ShowExpenses ? "Разходи" : "Приходи";

    partial void OnShowExpensesChanged(bool value)
    {
        OnPropertyChanged(nameof(TotalLabel));
        _ = LoadAsync();
    }

    /// <summary>The slice under the mouse — on the pie or on its row in the list; both light up together.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHovered))]
    private CategorySlice? _hovered;

    public bool HasHovered => Hovered is not null;

    /// <summary>
    /// The pie's side of <see cref="Hovered"/>: the chart works with any slice (object), the page with category slices.
    /// A typed two-way binding from the chart could not write back, so the hover never reached the page.
    /// </summary>
    public object? PieHovered
    {
        get => Hovered;
        set => Hovered = value as CategorySlice;
    }

    /// <summary>A second click on the open category closes it.</summary>
    public void Clicked(CategorySlice slice, bool wasSelected)
    {
        if (wasSelected && ReferenceEquals(slice, Selected))
        {
            Selected = null;
        }
    }

    partial void OnSelectedChanged(CategorySlice? oldValue, CategorySlice? newValue)
    {
        oldValue?.SetHighlighted(false);
        newValue?.SetHighlighted(true);
    }

    partial void OnHoveredChanged(CategorySlice? oldValue, CategorySlice? newValue)
    {
        OnPropertyChanged(nameof(PieHovered));
        oldValue?.SetHovered(false);
        newValue?.SetHovered(true);
    }

    public override async Task LoadAsync()
    {
        var kind = ShowExpenses ? TransactionKind.Expense : TransactionKind.Income;
        var (byCategory, trend) = await _scopes.RunAsync(async sp =>
        {
            var queries = sp.GetRequiredService<ITransactionQueries>();
            var categories = await queries.GetByCategoryAsync(State.Month.Year, State.Month.Month, kind, State.Filter, CancellationToken.None);
            var months = await queries.GetTrendAsync(State.Month.Year, State.Month.Month, TrendMonths, State.Filter, CancellationToken.None);
            return (categories, months);
        });

        Hovered = null;
        Selected = null;
        Slices.Clear();
        for (var i = 0; i < byCategory.Count; i++)
        {
            Slices.Add(new CategorySlice(byCategory[i], CategoryVisuals.SliceColor(i)));
        }

        Total = Formats.Money(byCategory.Sum(c => c.AmountEur));

        Trend.Clear();
        foreach (var month in trend)
        {
            Trend.Add(new TrendPoint(Formats.ShortMonth(month.Month), (double)month.IncomeEur, (double)month.ExpenseEur));
        }

        var withData = trend.Where(t => t.IncomeEur > 0 || t.ExpenseEur > 0).ToList();
        AverageExpense = Formats.Money(withData.Count == 0 ? 0 : withData.Average(t => t.ExpenseEur));
        var income = withData.Sum(t => t.IncomeEur);
        SavingsRate = income == 0 ? "—" : $"{(income - withData.Sum(t => t.ExpenseEur)) / income * 100:0} %";
    }
}

public sealed partial class CategorySlice : ObservableObject, IDonutSlice, ISliceShare
{
    [ObservableProperty]
    private bool _isHighlighted;

    [ObservableProperty]
    private bool _isHovered;

    public CategorySlice(CategorySpending spending, string color)
    {
        Name = spending.Category;
        Color = color;
        Value = (double)spending.AmountEur;
        Amount = Formats.Money(spending.AmountEur);
        Share = $"{spending.SharePercent:0} %";
        Count = spending.Count == 1 ? "1 запис" : $"{spending.Count} записа";
        var visual = CategoryVisuals.Resolve(spending.Category);
        Icon = visual.Icon;
        Subcategories = spending.Subcategories.Select(s => new SubcategoryRow(s)).ToList();
        Entries = spending.Entries.Select(e => new CategoryEntryRow(e)).ToList();
        SubcategoryHint = Subcategories.Count == 0 ? string.Empty : $"▾ {Subcategories.Count} подкатегории";
    }

    /// <summary>The category split by subcategory; shown under the row once it is selected.</summary>
    public IReadOnlyList<SubcategoryRow> Subcategories { get; }

    public bool HasSubcategories => Subcategories.Count > 0;

    /// <summary>The month's records in the category; shown under the row once it is selected.</summary>
    public IReadOnlyList<CategoryEntryRow> Entries { get; }

    public string SubcategoryHint { get; }

    public string Name { get; }

    public string Color { get; }

    public double Value { get; }

    public string Amount { get; }

    public string Share { get; }

    public string Count { get; }

    public MaterialIconKind Icon { get; }

    internal void SetHighlighted(bool value) => IsHighlighted = value;

    internal void SetHovered(bool value) => IsHovered = value;
}

/// <summary>One record of the month in an opened category.</summary>
public sealed class CategoryEntryRow(TransactionListItem item)
{
    public string Date { get; } = item.OccurredAt.ToString("dd.MM", Formats.Bulgarian);

    /// <summary>The note, or the (sub)category when there is none.</summary>
    public string Title { get; } = string.IsNullOrWhiteSpace(item.Note) ? item.Title : item.Note.Trim();

    /// <summary>The subcategory (when it is not already the title) and the account.</summary>
    public string Detail { get; } = string.Join(" · ", new[]
    {
        string.IsNullOrWhiteSpace(item.Note) || item.ParentCategory is null ? null : item.Title,
        item.AccountName,
        item.Kind == TransactionKind.Refund ? "възстановени" : null,
    }.Where(x => x is not null));

    public string Amount { get; } = (item.Kind == TransactionKind.Refund ? "−" : string.Empty) + Formats.Money(item.AmountInBase);
}

/// <summary>One subcategory's part of its parent's amount.</summary>
public sealed class SubcategoryRow(SubcategorySpending spending)
{
    public string Name { get; } = spending.Category;

    public string Amount { get; } = Formats.Money(spending.AmountEur);

    public string Share { get; } = $"{spending.SharePercent:0} %";

    public double SharePercent { get; } = (double)spending.SharePercent;

    public string Count { get; } = spending.Count == 1 ? "1 запис" : $"{spending.Count} записа";
}

public sealed record TrendPoint(string Label, double Income, double Expense) : ITrendPoint;
