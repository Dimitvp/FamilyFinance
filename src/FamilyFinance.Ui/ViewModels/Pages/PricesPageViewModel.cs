using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Ui.Controls;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Visuals;
using FamilyFinance.Domain.Inflation;
using FamilyFinance.Domain.Receipts;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>"Цени": personal inflation, which store is cheaper for what we buy, and every product's price history.</summary>
public sealed partial class PricesPageViewModel(
    AppState state, IScopeRunner scopes, IDialogHost dialogs, Func<ViewModels.Dialogs.ProductEditorViewModel> newProductEditor,
    Func<ViewModels.Dialogs.ProductDuplicatesViewModel> newDuplicates, Func<ViewModels.Dialogs.StoreNamesViewModel> newStoreNames,
    Func<ViewModels.Dialogs.ReceiptDetailViewModel> newReceipt)
    : PageViewModel(state)
{
    private IReadOnlyList<ProductSummary> _all = [];
    private Guid? _selectAfterLoad;
    private readonly HashSet<string> _openStores = new(StringComparer.Ordinal);

    [ObservableProperty] private bool _hasData;
    [ObservableProperty] private string _inflationHeadline = string.Empty;
    [ObservableProperty] private string _inflationNote = string.Empty;
    [ObservableProperty] private string _withoutFuelNote = string.Empty;
    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private ProductRow? _selected;
    [ObservableProperty] private string _detailTitle = string.Empty;
    [ObservableProperty] private string _detailSubtitle = string.Empty;
    [ObservableProperty] private bool _hasSelection;

    public override string Title => "Цени";

    public ObservableCollection<IndexPointRow> Inflation { get; } = [];

    public ObservableCollection<StoreIndexRow> Stores { get; } = [];

    public ObservableCollection<ProductRow> Products { get; } = [];

    public ObservableCollection<MerchantPriceRow> DetailStores { get; } = [];

    public ObservableCollection<PurchaseRow> DetailPurchases { get; } = [];

    public override async Task LoadAsync()
    {
        var (inflation, stores, products) = await scopes.RunAsync(async sp =>
        {
            var q = sp.GetRequiredService<IReceiptQueries>();
            return (await q.PersonalInflationAsync(State.Filter, CancellationToken.None),
                await q.MerchantIndexAsync(State.Filter, CancellationToken.None),
                await q.ProductsAsync(State.Filter, CancellationToken.None));
        });

        HasData = products.Count > 0;
        ShowInflation(inflation);

        Stores.Clear();
        var maxDeviation = stores.Where(s => s.HasEnoughData).Select(s => Math.Abs(s.Index - 100m)).Append(1m).Max();
        foreach (var s in stores)
        {
            Stores.Add(new StoreIndexRow(s, maxDeviation, ShowProduct) { IsOpen = _openStores.Contains(s.Merchant), Toggled = StoreToggled });
        }

        _all = products;
        ApplySearch();
        var keep = _selectAfterLoad ?? Selected?.Id;
        _selectAfterLoad = null;
        Selected = keep is { } id ? Products.FirstOrDefault(p => p.Id == id) : null;
    }

    private void ShowInflation(PersonalInflation inflation)
    {
        Inflation.Clear();
        foreach (var p in inflation.All)
        {
            Inflation.Add(new IndexPointRow(p));
        }

        WithoutFuelNote = string.Empty;
        if (inflation.All.Count < 2)
        {
            InflationHeadline = "-";
            InflationNote = "Трябват бележки от поне два месеца.";
            return;
        }

        var last = inflation.All[^1];
        InflationHeadline = SinceStart(inflation.All);
        InflationNote = "Всеки продукт е сравнен с последната цена, на която си го купил, след отстъпките. Продуктите, за които харчиш повече, тежат повече. "
            + $"Последно: {MonthName(last.Month)} {SignedPercent(last.MonthOverMonthChangePercent)} спрямо предходния месец, по {last.ComparedProducts} продукта.";
        if (inflation.WithoutFuel.Count >= 2)
        {
            WithoutFuelNote = $"Без горивото: {SinceStart(inflation.WithoutFuel)}, последно {SignedPercent(inflation.WithoutFuel[^1].MonthOverMonthChangePercent)}.";
        }
    }

    private static string SinceStart(IReadOnlyList<MonthlyIndexPoint> points) => $"{SignedPercent(points[^1].Index - 100m)} от {MonthName(points[0].Month)}";

    private static string MonthName(DateOnly month) => Formats.MonthTitle(month).ToLower(Formats.Bulgarian);

    private static string SignedPercent(decimal percent) => $"{(percent >= 0m ? "+" : "−")}{Math.Abs(percent).ToString("0.0", Formats.Bulgarian)} %";

    /// <summary>Look-alike products ("Лук пресен" / "Пресен лук") offered for merging.</summary>
    [RelayCommand]
    private async Task FindDuplicatesAsync()
    {
        var dialog = newDuplicates();
        await dialog.InitializeAsync();
        dialogs.Show(dialog);
    }

    /// <summary>All stores by name: a name is corrected, or several names of one store become one.</summary>
    [RelayCommand]
    private async Task EditStoreNamesAsync()
    {
        var dialog = newStoreNames();
        await dialog.InitializeAsync();
        dialogs.Show(dialog);
    }

    /// <summary>Fixes the selected product's name (brand, size), category, or which purchases are something else.</summary>
    [RelayCommand]
    private async Task EditProductAsync()
    {
        if (Selected is not { } row)
        {
            return;
        }

        var editor = newProductEditor();
        await editor.InitializeAsync(row.Id);
        editor.Saved += (_, id) => _selectAfterLoad = id;
        dialogs.Show(editor);
    }

    /// <summary>Opens the receipt a purchase came from, with that line marked, so the line can be counted as another product.</summary>
    [RelayCommand]
    private async Task OpenPurchaseAsync(PurchaseRow? purchase)
    {
        if (purchase is null)
        {
            return;
        }

        var receipt = newReceipt();
        await receipt.InitializeAsync(purchase.ReceiptId, purchase.LineId);
        dialogs.Show(receipt);
    }

    /// <summary>A product picked from a store's list: shown in the product list and its details, even if the search hid it.</summary>
    private void ShowProduct(Guid productId)
    {
        if (Products.FirstOrDefault(p => p.Id == productId) is not { } row)
        {
            SearchText = string.Empty;
            row = Products.FirstOrDefault(p => p.Id == productId);
        }

        Selected = row;
    }

    /// <summary>Remembers which stores are open, so they stay open after the page reloads.</summary>
    private void StoreToggled(StoreIndexRow store)
    {
        if (store.IsOpen)
        {
            _openStores.Add(store.Merchant);
        }
        else
        {
            _openStores.Remove(store.Merchant);
        }
    }

    /// <summary>On a phone the details replace the list; this goes back to it.</summary>
    [RelayCommand]
    private void BackToList() => Selected = null;

    partial void OnSearchTextChanged(string value) => ApplySearch();

    partial void OnSelectedChanged(ProductRow? value) => _ = LoadDetailAsync(value);

    private void ApplySearch()
    {
        var words = SearchText.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Products.Clear();
        foreach (var p in _all.Where(p => Application.Search.TextMatch.ContainsAll(words, p.Name, p.Category)).Take(300))
        {
            Products.Add(new ProductRow(p));
        }
    }

    private async Task LoadDetailAsync(ProductRow? row)
    {
        HasSelection = row is not null;
        DetailStores.Clear();
        DetailPurchases.Clear();
        if (row is null)
        {
            return;
        }

        var history = await scopes.RunAsync(sp => sp.GetRequiredService<IReceiptQueries>().ProductHistoryAsync(row.Id, State.Filter, CancellationToken.None));
        if (history is null)
        {
            return;
        }

        DetailTitle = history.Name;
        DetailSubtitle = $"{history.Points.Count} покупки · цените са за 1 {Formats.UnitLabel(history.Unit)}";
        var cheapest = history.ByMerchant.Count > 0 ? history.ByMerchant[0].AveragePrice : 0m;
        foreach (var m in history.ByMerchant)
        {
            DetailStores.Add(new MerchantPriceRow(m, history.Unit, cheapest));
        }

        foreach (var p in history.Points)
        {
            DetailPurchases.Add(new PurchaseRow(p));
        }
    }
}

public sealed class IndexPointRow(MonthlyIndexPoint p) : IIndexPoint
{
    public string Label { get; } = Formats.ShortMonth(p.Month.Month);

    public double Value { get; } = (double)p.Index;
}

/// <summary>One store in „Къде е по-изгодно“; opens to show the products it was compared on.</summary>
public sealed partial class StoreIndexRow(MerchantPriceIndex s, decimal maxDeviation, Action<Guid> showProduct) : ObservableObject
{
    [ObservableProperty] private bool _isOpen;

    public string Merchant { get; } = s.Merchant;

    public IReadOnlyList<StoreProductRow> Products { get; } = s.Products.Select(p => new StoreProductRow(p, showProduct)).ToList();

    /// <summary>Lets the page remember open stores across reloads.</summary>
    public Action<StoreIndexRow>? Toggled { get; init; }

    [RelayCommand]
    private void Toggle()
    {
        IsOpen = !IsOpen;
        Toggled?.Invoke(this);
    }

    public string Index { get; } = !s.HasEnoughData ? "-" : (s.Index - 100m) switch
    {
        0m => "0 %",
        < 0m and var below => $"−{(-below).ToString("0.0", Formats.Bulgarian)} %",
        var above => $"+{above.ToString("0.0", Formats.Bulgarian)} %",
    };

    public bool IsCheaper { get; } = s.HasEnoughData && s.Index < 100m;

    public bool IsDearer { get; } = s.HasEnoughData && s.Index > 100m;

    public string Detail { get; } = (s.HasEnoughData ? string.Empty : "малко данни · ") + $"{s.ComparedProducts} общи продукта · {s.Purchases} покупки";

    /// <summary>Bar length for the deviation from the other stores; none when there is too little data.</summary>
    public double Bar { get; } = !s.HasEnoughData ? 0 : (double)(Math.Abs(s.Index - 100m) / maxDeviation) * 120;
}

/// <summary>A product in a store's list: its price there against the other stores'.</summary>
public sealed partial class StoreProductRow(MerchantProductPrice p, Action<Guid> show)
{
    public string Name { get; } = p.Name;

    public string Prices { get; } = $"{Formats.UnitPrice(p.Here, p.Unit)} тук · другаде {Formats.UnitPrice(p.Elsewhere, p.Unit)}";

    public string Difference { get; } = p.DifferencePercent switch
    {
        0m => "0 %",
        < 0m => $"−{Math.Abs(p.DifferencePercent).ToString("0.0", Formats.Bulgarian)} %",
        _ => $"+{p.DifferencePercent.ToString("0.0", Formats.Bulgarian)} %",
    };

    public bool IsCheaper { get; } = p.DifferencePercent < 0m;

    public bool IsDearer { get; } = p.DifferencePercent > 0m;

    /// <summary>Shows the product's prices below.</summary>
    [RelayCommand]
    private void Show() => show(p.ProductId);
}

public sealed class ProductRow(ProductSummary p)
{
    public Guid Id { get; } = p.Id;

    public string Name { get; } = p.Name;

    public string Category { get; } = $"{p.Category} · {p.Purchases} покупки · {Formats.Money(p.Spent)}";

    public string LastPrice { get; } = Formats.UnitPrice(p.LastPrice, p.Unit);

    public string Cheapest { get; } = p.MinPrice < p.LastPrice - 0.005m
        ? $"най-евтино {Formats.UnitPrice(p.MinPrice, p.Unit)} в {p.MinMerchant}"
        : $"последно в {p.LastMerchant}";
}

public sealed class MerchantPriceRow(MerchantPrice m, QuantityUnit unit, decimal cheapest)
{
    public string Merchant { get; } = m.Merchant;

    public string Average { get; } = Formats.UnitPrice(m.AveragePrice, unit);

    public string Detail { get; } = $"{m.Count} покупки · мин. {Formats.UnitPrice(m.MinPrice, unit)} · последно {Formats.UnitPrice(m.LastPrice, unit)} ({m.LastDate:dd.MM})";

    public string Difference { get; } = m.AveragePrice <= cheapest + 0.00005m || cheapest == 0m
        ? "най-евтино"
        : $"+{((m.AveragePrice / cheapest - 1m) * 100m).ToString("0", Formats.Bulgarian)} %";

    public bool IsCheapest { get; } = m.AveragePrice <= cheapest + 0.00005m;
}

public sealed class PurchaseRow(PricePoint p)
{
    public string Date { get; } = p.Date.ToString("dd.MM.yyyy", Formats.Bulgarian);

    public string Merchant { get; } = p.Merchant;

    public string Price { get; } = Formats.UnitPrice(p.PricePerUnit, p.Unit);

    public string Paid { get; } = $"кол. {p.Quantity.ToString("0.###", Formats.Bulgarian)} · платено {Formats.Money(p.Total)}";

    public Guid ReceiptId { get; } = p.ReceiptId;

    public Guid LineId { get; } = p.LineId;
}
