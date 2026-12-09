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
    Func<ViewModels.Dialogs.ProductDuplicatesViewModel> newDuplicates)
    : PageViewModel(state)
{
    private IReadOnlyList<ProductSummary> _all = [];
    private Guid? _selectAfterLoad;

    [ObservableProperty] private bool _hasData;
    [ObservableProperty] private string _inflationHeadline = string.Empty;
    [ObservableProperty] private string _inflationNote = string.Empty;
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
        Inflation.Clear();
        foreach (var p in inflation)
        {
            Inflation.Add(new IndexPointRow(p));
        }

        if (inflation.Count >= 2)
        {
            var last = inflation[^1];
            var change = last.Index - 100m;
            InflationHeadline = $"{(change >= 0 ? "+" : "−")}{Math.Abs(change).ToString("0.0", Formats.Bulgarian)} % от {Formats.MonthTitle(inflation[0].Month).ToLower(Formats.Bulgarian)}";
            InflationNote = $"Цените на нещата, които купуваш повторно, сравнени месец с месец (претеглени с похарченото). "
                + $"Последно: {Formats.MonthTitle(last.Month).ToLower(Formats.Bulgarian)} {(last.MonthOverMonthChangePercent >= 0 ? "+" : "−")}{Math.Abs(last.MonthOverMonthChangePercent).ToString("0.0", Formats.Bulgarian)} % спрямо предходния месец, по {last.ComparedProducts} продукта.";
        }
        else
        {
            InflationHeadline = "—";
            InflationNote = "Трябват бележки от поне два месеца.";
        }

        Stores.Clear();
        var maxDeviation = stores.Count == 0 ? 1m : Math.Max(stores.Max(s => Math.Abs(s.Index - 100m)), 1m);
        foreach (var s in stores)
        {
            Stores.Add(new StoreIndexRow(s, maxDeviation));
        }

        _all = products;
        ApplySearch();
        var keep = _selectAfterLoad ?? Selected?.Id;
        _selectAfterLoad = null;
        Selected = keep is { } id ? Products.FirstOrDefault(p => p.Id == id) : null;
    }

    /// <summary>Look-alike products ("Лук пресен" / "Пресен лук") offered for merging.</summary>
    [RelayCommand]
    private async Task FindDuplicatesAsync()
    {
        var dialog = newDuplicates();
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
            DetailPurchases.Add(new PurchaseRow(p, history.Unit));
        }
    }
}

public sealed class IndexPointRow(MonthlyIndexPoint p) : IIndexPoint
{
    public string Label { get; } = Formats.ShortMonth(p.Month.Month);

    public double Value { get; } = (double)p.Index;
}

public sealed class StoreIndexRow(MerchantPriceIndex s, decimal maxDeviation)
{
    public string Merchant { get; } = s.Merchant;

    public string Index { get; } = s.Index < 100m
        ? $"−{(100m - s.Index).ToString("0.0", Formats.Bulgarian)} %"
        : $"+{(s.Index - 100m).ToString("0.0", Formats.Bulgarian)} %";

    public bool IsCheaper { get; } = s.Index < 100m;

    public string Detail { get; } = $"{s.ComparedProducts} общи продукта";

    /// <summary>Bar length 0..1 for the deviation from average.</summary>
    public double Bar { get; } = (double)(Math.Abs(s.Index - 100m) / maxDeviation) * 120;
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

public sealed class PurchaseRow(PricePoint p, QuantityUnit unit)
{
    public string Date { get; } = p.Date.ToString("dd.MM.yyyy", Formats.Bulgarian);

    public string Merchant { get; } = p.Merchant;

    public string Price { get; } = Formats.UnitPrice(p.PricePerUnit, unit);

    public string Paid { get; } = $"кол. {p.Quantity.ToString("0.###", Formats.Bulgarian)} · платено {Formats.Money(p.Total)}";
}
