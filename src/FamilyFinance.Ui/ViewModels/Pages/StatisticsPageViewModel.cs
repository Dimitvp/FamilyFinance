using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using FamilyFinance.Application.Export;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Receipts;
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
    [NotifyPropertyChangedFor(nameof(ExpensesMode), nameof(IncomeMode), nameof(ProductsMode), nameof(DiscountsMode), nameof(TotalLabel))]
    private StatisticsMode _mode = StatisticsMode.Expenses;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PeriodTitle), nameof(TrendTitle), nameof(MonthMode), nameof(WholeYear), nameof(AllTime))]
    private StatisticsPeriod _period = StatisticsPeriod.Month;

    public bool MonthMode
    {
        get => Period == StatisticsPeriod.Month;
        set => Choose(value, StatisticsPeriod.Month);
    }

    /// <summary>The whole year of the chosen month instead of the month.</summary>
    public bool WholeYear
    {
        get => Period == StatisticsPeriod.Year;
        set => Choose(value, StatisticsPeriod.Year);
    }

    /// <summary>Everything from the first receipt on; only the discounts are shown so.</summary>
    public bool AllTime
    {
        get => Period == StatisticsPeriod.All;
        set => Choose(value, StatisticsPeriod.All);
    }

    /// <summary>„Декември 2026“, or „2026 г.“ for the year.</summary>
    public string PeriodTitle => WholeYear ? $"{State.Month.Year} г." : State.MonthTitle;

    public string TrendTitle => WholeYear ? $"Месеците на {State.Month.Year} г." : "Последните 6 месеца";

    partial void OnPeriodChanged(StatisticsPeriod value) => _ = LoadAsync();

    private void Choose(bool chosen, StatisticsPeriod period)
    {
        if (chosen)
        {
            Period = period;
        }
    }

    /// <summary>A month back, or a year back when the year is shown.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void PreviousPeriod() => State.Month = State.Month.AddMonths(WholeYear ? -12 : -1);

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void NextPeriod() => State.Month = State.Month.AddMonths(WholeYear ? 12 : 1);

    /// <summary>„Продукти“ and „Отстъпки“: what part of the spending the receipts explain, and what is counted.</summary>
    [ObservableProperty]
    private string _coverage = string.Empty;

    [ObservableProperty]
    private string _total = Formats.Money(0);

    [ObservableProperty]
    private string _averageExpense = Formats.Money(0);

    [ObservableProperty]
    private string _savingsRate = "-";

    [ObservableProperty]
    private CategorySlice? _selected;

    public StatisticsPageViewModel(AppState state, IScopeRunner scopes)
        : base(state) => _scopes = scopes;

    public override string Title => "Статистика";

    public ObservableCollection<CategorySlice> Slices { get; } = [];

    public ObservableCollection<TrendPoint> Trend { get; } = [];

    public string TotalLabel => Mode switch
    {
        StatisticsMode.Income => "Приходи от „Транзакции“",
        StatisticsMode.Products => "Продукти от „Бележки“",
        StatisticsMode.Discounts => "Спестено от отстъпки",
        _ => "Разходи от „Транзакции“",
    };

    /// <summary>The switch buttons; each sets the mode when chosen (a radio button never sets false on itself).</summary>
    public bool ExpensesMode
    {
        get => Mode == StatisticsMode.Expenses;
        set => Choose(value, StatisticsMode.Expenses);
    }

    public bool IncomeMode
    {
        get => Mode == StatisticsMode.Income;
        set => Choose(value, StatisticsMode.Income);
    }

    public bool ProductsMode
    {
        get => Mode == StatisticsMode.Products;
        set => Choose(value, StatisticsMode.Products);
    }

    public bool DiscountsMode
    {
        get => Mode == StatisticsMode.Discounts;
        set => Choose(value, StatisticsMode.Discounts);
    }

    private void Choose(bool chosen, StatisticsMode mode)
    {
        if (chosen)
        {
            Mode = mode;
        }
    }

    partial void OnModeChanged(StatisticsMode value)
    {
        if (AllTime && value != StatisticsMode.Discounts)
        {
            Period = StatisticsPeriod.Month; // loads the page itself
            return;
        }

        _ = LoadAsync();
    }

    /// <summary>The slice under the mouse - on the pie or on its row in the list; both light up together.</summary>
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

    public override Task LoadAsync() => DiscountsMode ? LoadDiscountsAsync() : LoadSpendingAsync();

    private async Task LoadDiscountsAsync()
    {
        OnPropertyChanged(nameof(PeriodTitle));
        var (period, periodName) = Period switch
        {
            StatisticsPeriod.All => (ExportPeriod.All, "целия период"),
            StatisticsPeriod.Year => (ExportPeriod.Year(State.Month.Year), "годината"),
            _ => (ExportPeriod.Months(State.Month), "месеца"),
        };
        var stores = await _scopes.RunAsync(sp =>
            sp.GetRequiredService<IDiscountQueries>().DiscountsByStoreAsync(period, State.Filter, CancellationToken.None));
        if (!DiscountsMode)
        {
            return; // another view was chosen meanwhile
        }

        var saved = stores.Sum(s => s.Saved);
        ShowSlices(stores.Select((s, i) => new CategorySlice(s, saved, CategoryVisuals.SliceColor(i))));
        Total = Formats.Money(saved);
        Coverage = stores.Count == 0
            ? $"Няма отстъпки в бележките за {periodName}."
            : $"Сборът от „Отстъпка“ в бележките за {periodName}. Бележките в чужда валута не се броят.";
    }

    private void ShowSlices(IEnumerable<CategorySlice> slices)
    {
        Hovered = null;
        Selected = null;
        Slices.Clear();
        foreach (var slice in slices)
        {
            Slices.Add(slice);
        }
    }

    private async Task LoadSpendingAsync()
    {
        var kind = Mode == StatisticsMode.Income ? TransactionKind.Income : TransactionKind.Expense;
        var products = Mode == StatisticsMode.Products;
        OnPropertyChanged(nameof(PeriodTitle));
        OnPropertyChanged(nameof(TrendTitle));

        // The year: its 12 months from January, and the trend over all of them.
        var (fromMonth, months, trendEnd, trendMonths) = WholeYear ? (1, 12, 12, 12) : (State.Month.Month, 1, State.Month.Month, TrendMonths);
        var year = State.Month.Year;
        var (byCategory, byGroup, trend) = await _scopes.RunAsync(async sp =>
        {
            var queries = sp.GetRequiredService<ITransactionQueries>();
            var categories = await queries.GetByCategoryAsync(year, fromMonth, months, kind, State.Filter, CancellationToken.None);
            var groups = products
                ? await sp.GetRequiredService<Application.Receipts.IReceiptQueries>().GroupSpendingAsync(year, fromMonth, months, State.Filter, CancellationToken.None)
                : [];
            var history = await queries.GetTrendAsync(year, trendEnd, trendMonths, State.Filter, CancellationToken.None);
            return (categories, groups, history);
        });

        if (DiscountsMode)
        {
            return; // another view was chosen meanwhile
        }

        if (products)
        {
            var bought = byGroup.Sum(g => g.Amount);
            ShowSlices(byGroup.Select((g, i) => new CategorySlice(g, bought, CategoryVisuals.SliceColor(i))));

            var spent = byCategory.Sum(c => c.AmountEur);
            Total = Formats.Money(bought);
            Coverage = spent == 0m
                ? $"Няма разходи за {(WholeYear ? "годината" : "месеца")}."
                : $"Само покупките с касова бележка с артикули: {Formats.Money(bought)} от {Formats.Money(spent)} разходи за {(WholeYear ? "годината" : "месеца")} ({bought / spent * 100:0} %). Бюджетът и категориите не се променят от този изглед.";
        }
        else
        {
            ShowSlices(byCategory.Select((c, i) => new CategorySlice(c, CategoryVisuals.SliceColor(i))));

            Total = Formats.Money(byCategory.Sum(c => c.AmountEur));
            Coverage = string.Empty;
        }

        Trend.Clear();
        foreach (var month in trend)
        {
            Trend.Add(new TrendPoint(Formats.ShortMonth(month.Month), (double)month.IncomeEur, (double)month.ExpenseEur));
        }

        var withData = trend.Where(t => t.IncomeEur > 0 || t.ExpenseEur > 0).ToList();
        AverageExpense = Formats.Money(withData.Count == 0 ? 0 : withData.Average(t => t.ExpenseEur));
        var income = withData.Sum(t => t.IncomeEur);
        SavingsRate = income == 0 ? "-" : $"{(income - withData.Sum(t => t.ExpenseEur)) / income * 100:0} %";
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

    /// <summary>A group of products from the receipts (Статистика → „По продукти“): its products are the records.</summary>
    public CategorySlice(Application.Receipts.ProductGroupSpending group, decimal total, string color)
    {
        ArgumentNullException.ThrowIfNull(group);
        Name = group.Group;
        Color = color;
        Value = (double)group.Amount;
        Amount = Formats.Money(group.Amount);
        Share = total == 0m ? "0 %" : $"{group.Amount / total * 100:0} %";
        Count = group.Products.Count == 1 ? "1 продукт" : $"{group.Products.Count} продукта";
        Icon = MaterialIconKind.CartOutline;
        Subcategories = [];
        Entries = group.Products.Select(p => new CategoryEntryRow(p)).ToList();
        SubcategoryHint = string.Empty;
    }

    /// <summary>A store and what it took off (Статистика → „Отстъпки“): the products with a discount are the records.</summary>
    public CategorySlice(StoreDiscounts store, decimal total, string color)
    {
        ArgumentNullException.ThrowIfNull(store);
        Name = store.Store;
        Color = color;
        Value = (double)store.Saved;
        Amount = Formats.Money(store.Saved);
        Share = $"{store.Saved / total * 100:0} %";
        Count = $"{store.DiscountedReceipts} от {(store.Receipts == 1 ? "1 бележка" : $"{store.Receipts} бележки")} · платено {Formats.Money(store.Paid)}";
        Icon = MaterialIconKind.StoreOutline;
        Subcategories = [];
        Entries = store.Products.Select(p => new CategoryEntryRow(p)).ToList();
        SubcategoryHint = string.Empty;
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

/// <summary>One record of the month in an opened category - or one product of an opened group („Продукти“) or store („Отстъпки“).</summary>
public sealed class CategoryEntryRow
{
    public CategoryEntryRow(TransactionListItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        Date = item.OccurredAt.ToString("dd.MM", Formats.Bulgarian);

        // The note, or the (sub)category when there is none; then the subcategory (when not already the title) and the account.
        Title = string.IsNullOrWhiteSpace(item.Note) ? item.Title : item.Note.Trim();
        Detail = string.Join(" · ", new[]
        {
            string.IsNullOrWhiteSpace(item.Note) || item.ParentCategory is null ? null : item.Title,
            item.AccountName,
            item.Kind == TransactionKind.Refund ? "възстановени" : null,
            item.Part is { } counted ? HowCounted(item, counted) : null,
        }.Where(x => x is not null));
        Amount = (item.Kind == TransactionKind.Refund ? "−" : string.Empty) + Formats.Money(item.AmountInBase);
        if (item.Part is { Rest.Count: > 0 } part)
        {
            WholeAmount = $"от {Formats.Money(part.Whole)}";
            Rest = "Останалото: " + string.Join(", ", part.Rest.Select(r => $"{Formats.Money(r.Amount)} в {CategoryPath(r.Category, r.ParentCategory)}"));
        }
    }

    public CategoryEntryRow(Application.Receipts.ProductSpending product)
    {
        ArgumentNullException.ThrowIfNull(product);
        Date = string.Empty;
        Title = product.Name;
        Detail = $"{(product.Purchases == 1 ? "1 покупка" : $"{product.Purchases} покупки")} · {product.Quantity.ToString("0.###", Formats.Bulgarian)} {Formats.UnitLabel(product.Unit)}";
        Amount = Formats.Money(product.Amount);
    }

    public CategoryEntryRow(ProductDiscount product)
    {
        ArgumentNullException.ThrowIfNull(product);
        Date = string.Empty;
        Title = product.Name ?? "Отстъпка за цялата бележка";
        Detail = product.Receipts.Count == 1
            ? $"бележка от {Day(product.Receipts[0])}"
            : $"{product.Receipts.Count} бележки: {string.Join(", ", product.Receipts.Select(r => $"{Day(r)}\u00A0({Formats.Money(r.Saved)})"))}";
        Amount = Formats.Money(product.Saved);
    }

    public string Date { get; }

    public string Title { get; }

    public string Detail { get; }

    public string Amount { get; }

    /// <summary>„от 141,13 €“ under the amount when only a part of the payment counts here; otherwise empty.</summary>
    public string WholeAmount { get; } = string.Empty;

    /// <summary>Where the rest of the payment counts; empty when all of it is here.</summary>
    public string Rest { get; } = string.Empty;

    private static string Day(ReceiptDiscount receipt) => receipt.Date.ToString("dd.MM.yyyy", Formats.Bulgarian);

    private static string HowCounted(TransactionListItem item, PaymentPart part) => part switch
    {
        { ByReceipt: false } => "разделено плащане",
        { Rest.Count: > 0 } => "разделено по бележката",
        _ => $"по бележката, вместо в {CategoryPath(item.Title, item.ParentCategory)}",
    };

    /// <summary>The subcategory after the category it is found under in the list: „Дете → Обувки“.</summary>
    private static string CategoryPath(string category, string? parent) => parent is null ? category : $"{parent} → {category}";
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

/// <summary>What Статистика shows: expenses or income by budget category, what the receipts say was bought, or the discounts by store.</summary>
public enum StatisticsMode
{
    Expenses,
    Income,
    Products,
    Discounts,
}

public enum StatisticsPeriod
{
    Month,
    Year,
    All,
}
