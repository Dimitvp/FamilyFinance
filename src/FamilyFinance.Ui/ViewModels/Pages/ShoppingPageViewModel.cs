using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.ShopPrices;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Visuals;
using FamilyFinance.Domain.Receipts;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>
/// "Пазаруване": before going to the shop, where the things we usually buy are cheapest today,
/// from the chains' own prices published daily by КЗП („Колко струва“).
/// </summary>
public sealed partial class ShoppingPageViewModel(
    AppState state, IScopeRunner scopes, IFilePicker filePicker, IDialogHost dialogs, Func<Dialogs.ProductEditorViewModel> newProductEditor,
    IShopFilterStore filterStore, BrochureOffersViewModel brochures)
    : PageViewModel(state)
{
    /// <summary>The offers read from the chains' brochures.</summary>
    public BrochureOffersViewModel Brochures { get; } = brochures;

    private Guid? _selectAfterLoad;

    /// <summary>The whole day's prices; <see cref="_snapshot"/> is the part the filter allows.</summary>
    private ShopPriceSnapshot? _all;
    private ShopPriceSnapshot? _snapshot;
    private ShopFilter _filter = filterStore.ShopFilter;
    private IReadOnlyList<ProductLinks> _products = [];

    [ObservableProperty] private string _status = "Натисни „Къде е най-евтино днес“.";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _hasResults;
    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private LinkProductRow? _selected;
    [ObservableProperty] private bool _hasSelection;
    [ObservableProperty] private string _selectionNote = string.Empty;
    [ObservableProperty] private string _storeWords = string.Join(", ", filterStore.ShopFilter.StoreWords);
    [ObservableProperty] private bool _showsFilter;

    /// <summary>Every chain in today's data, ticked when it's compared.</summary>
    public ObservableCollection<ChainToggle> Chains { get; } = [];

    public string FilterSummary => _filter.ExcludedChains.Count == 0 && _filter.StoreWords.Count == 0
        ? "Всички вериги и обекти"
        : string.Join(" · ", new[]
        {
            _filter.ExcludedChains.Count == 0 ? null : $"без {string.Join(", ", _filter.ExcludedChains.Order(StringComparer.CurrentCulture))}",
            _filter.StoreWords.Count == 0 ? null : $"само обекти с „{string.Join("“, „", _filter.StoreWords)}“",
        }.Where(x => x is not null));

    public override string Title => "Пазаруване";

    public ObservableCollection<CheapestRow> Results { get; } = [];

    private IReadOnlyList<CheapestToday> _cheapest = [];

    /// <summary>Shopping lists to price; the comparison is for the selected one.</summary>
    public ObservableCollection<Application.Shopping.ShoppingListView> ShoppingLists { get; } = [];

    [ObservableProperty]
    private Application.Shopping.ShoppingListView? _shoppingList;

    public ObservableCollection<ChainBasketRow> Basket { get; } = [];

    [ObservableProperty]
    private string _basketNote = string.Empty;

    public bool HasShoppingLists => ShoppingLists.Count > 0;

    partial void OnShoppingListChanged(Application.Shopping.ShoppingListView? value) => CompareBasket();

    private async Task LoadShoppingListsAsync()
    {
        var keep = ShoppingList?.Id;
        var lists = await scopes.RunAsync(sp => sp.GetRequiredService<Application.Shopping.ShoppingListService>().ListAsync(State.Filter, CancellationToken.None));
        ShoppingLists.Clear();
        foreach (var list in lists.Where(l => l.ToBuy > 0))
        {
            ShoppingLists.Add(list);
        }

        ShoppingList = ShoppingLists.FirstOrDefault(l => l.Id == keep) ?? ShoppingLists.FirstOrDefault();
        OnPropertyChanged(nameof(HasShoppingLists));
        CompareBasket();
    }

    /// <summary>Where the selected list costs least today.</summary>
    private void CompareBasket()
    {
        Basket.Clear();
        BasketNote = string.Empty;
        if (ShoppingList is not { } list)
        {
            return;
        }

        var prices = _cheapest.ToDictionary(c => c.ProductId);
        var items = list.Items.Where(i => !i.IsTaken)
            .Select(i => new BasketItem(i.Text, i.ProductId is { } id ? prices.GetValueOrDefault(id) : null))
            .ToList();
        var comparison = BasketComparer.Compare(items);
        foreach (var chain in comparison.Chains.Take(5))
        {
            Basket.Add(new ChainBasketRow(chain, comparison.Priced));
        }

        BasketNote = (comparison.Priced == 0
                ? "Нищо от списъка няма днешна цена. "
                : $"Ако купиш всеки артикул там, където е най-евтин: {Formats.Money(comparison.CheapestMix)}. ")
            + (comparison.Unpriced.Count == 0 ? string.Empty : $"Без цена днес: {string.Join(", ", comparison.Unpriced)}. ")
            + "По един брой или пакет от всеки ред; цените са на веригите (КЗП).";
    }

    public ObservableCollection<LinkProductRow> Products { get; } = [];

    public ObservableCollection<LinkedItemRow> Linked { get; } = [];

    public ObservableCollection<CandidateRow> Candidates { get; } = [];

    public override async Task LoadAsync()
    {
        if (_all is not null)
        {
            await ReloadAfterEditAsync();
            return;
        }

        await LoadProductsAsync();
        await Brochures.LoadAsync();
        if (!IsBusy)
        {
            await CheckAsync(refresh: false);
        }
    }

    [RelayCommand]
    private Task CheckToday() => CheckAsync(refresh: true);

    [RelayCommand]
    private async Task ImportArchiveAsync()
    {
        var files = await filePicker.PickFilesAsync("Архив от kolkostruva.bg/opendata", "ZIP архив", ["zip"]);
        if (files.Count == 0)
        {
            return;
        }

        await RunBusyAsync("Чета архива…", async () =>
            _all = await scopes.RunInBackgroundAsync(sp => sp.GetRequiredService<ShopPriceService>().ImportAsync(files[0], CancellationToken.None)));
        await ShowResultsAsync();
    }

    [RelayCommand]
    private async Task LinkAsync(CandidateRow candidate)
    {
        if (Selected is not { } product)
        {
            return;
        }

        await scopes.RunAsync(async sp =>
        {
            await sp.GetRequiredService<ShopPriceService>().LinkAsync(product.Id, candidate.Item, CancellationToken.None);
            return true;
        });
        await AfterLinksChangedAsync(product.Id);
    }

    [RelayCommand]
    private async Task UnlinkAsync(LinkedItemRow item)
    {
        if (Selected is not { } product)
        {
            return;
        }

        await scopes.RunAsync(async sp =>
        {
            await sp.GetRequiredService<ShopPriceService>().UnlinkAsync(product.Id, item.Item, CancellationToken.None);
            return true;
        });
        await AfterLinksChangedAsync(product.Id);
    }

    /// <summary>Gives the selected product its real name (the brand the receipt didn't print) and size before linking it.</summary>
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

    /// <summary>On a phone a picked product replaces the list; this goes back to it.</summary>
    [RelayCommand]
    private void BackToList() => Selected = null;

    partial void OnSearchTextChanged(string value) => ApplySearch();

    partial void OnSelectedChanged(LinkProductRow? value) => _ = LoadSelectionAsync(value);

    private async Task CheckAsync(bool refresh)
    {
        await RunBusyAsync("Свалям днешните цени от kolkostruva.bg…", async () =>
            // Off the screen's thread: reading a day of prices from every shop takes seconds on a phone.
            _all = await scopes.RunInBackgroundAsync(sp => sp.GetRequiredService<ShopPriceService>().SnapshotAsync(refresh, CancellationToken.None)));
        await ShowResultsAsync();
    }

    private async Task RunBusyAsync(string message, Func<Task> work)
    {
        IsBusy = true;
        Status = message;
        try
        {
            await work();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or HttpRequestException or UnauthorizedAccessException)
        {
            Status = $"Не успях да заредя цените: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void ToggleFilter() => ShowsFilter = !ShowsFilter;

    /// <summary>Saves the chains and store words and prices everything again with them.</summary>
    [RelayCommand]
    private async Task ApplyFilterAsync()
    {
        var unseen = _filter.ExcludedChains.Where(c => Chains.All(t => t.Name != c));
        _filter = new ShopFilter(Chains.Where(c => !c.IsIncluded).Select(c => c.Name).Concat(unseen), ShopFilter.ParseWords(StoreWords));
        filterStore.SaveShopFilter(_filter);
        OnPropertyChanged(nameof(FilterSummary));
        ShowsFilter = false;
        await ShowResultsAsync();
    }

    /// <summary>Every chain in the day's data with its number of stores, most stores first.</summary>
    private static List<ChainStores> ChainStoreCounts(ShopPriceSnapshot all) =>
        all.Offers.GroupBy(o => o.Chain)
            .Select(g => new ChainStores(g.Key, g.Select(o => o.Store).Distinct().Count()))
            .OrderByDescending(c => c.Stores)
            .ToList();

    private void BuildChains(IReadOnlyList<ChainStores> chains)
    {
        Chains.Clear();
        foreach (var (chain, stores) in chains)
        {
            Chains.Add(new ChainToggle(chain, stores, !_filter.ExcludedChains.Contains(chain)));
        }
    }

    private async Task ShowResultsAsync()
    {
        var all = _all;
        var filter = _filter;
        var owner = State.Filter;
        var countChains = all is not null && (Chains.Count == 0 || _snapshot?.Date != all.Date);

        // Off the screen's thread: the chain counts, the filter and the cheapest prices each go over the whole day's
        // offers (tens of thousands of lines), which froze a phone's screen for a second or more.
        var (chains, snapshot, rows) = await scopes.RunInBackgroundAsync(async sp =>
        {
            var counted = countChains ? ChainStoreCounts(all!) : null;
            var filtered = all?.Where(filter);
            var cheapest = filtered is null
                ? []
                : await sp.GetRequiredService<ShopPriceService>().CheapestAsync(filtered, owner, CancellationToken.None);
            return (counted, filtered, cheapest);
        });

        if (chains is not null)
        {
            BuildChains(chains);
        }

        _snapshot = snapshot;
        if (snapshot is null)
        {
            if (!Status.StartsWith("Не успях", StringComparison.Ordinal))
            {
                Status = "Няма свалени цени за последните дни. Провери връзката или зареди архив ръчно.";
            }

            return;
        }

        Results.Clear();
        foreach (var r in rows)
        {
            Results.Add(new CheapestRow(r));
        }

        _cheapest = rows;
        await LoadShoppingListsAsync();

        HasResults = Results.Count > 0;
        var linkedCount = _products.Count(p => p.Linked.Count > 0);
        Status = $"Цени от {snapshot.Date.ToString("dd.MM.yyyy", Formats.Bulgarian)} · сравнявам {snapshot.StoreCount} обекта на {snapshot.Chains.Count} вериги в София · "
            + (linkedCount == 0 ? "свържи продуктите си с артикулите във веригите" : $"{Results.Count} от {linkedCount} свързани продукта се продават днес");
        if (Selected is { } selected)
        {
            await LoadSelectionAsync(selected);
        }
    }

    private async Task LoadProductsAsync()
    {
        _products = await scopes.RunAsync(sp => sp.GetRequiredService<ShopPriceService>().ProductsAsync(State.Filter, CancellationToken.None));
        Brochures.UseProducts(_products.Select(p => new Application.Brochures.BoughtProduct(p.ProductId, p.Name, p.Purchases)), State.Filter);
        ApplySearch();
    }

    /// <summary>After an edit elsewhere (a renamed or merged product) the list and today's prices are rebuilt.</summary>
    private async Task ReloadAfterEditAsync()
    {
        await LoadProductsAsync();
        await ShowResultsAsync();
    }

    private void ApplySearch()
    {
        var selectedId = _selectAfterLoad ?? Selected?.Id;
        _selectAfterLoad = null;
        var words = SearchText.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Products.Clear();
        foreach (var p in _products.Where(p => Application.Search.TextMatch.ContainsAll(words, p.Name, p.Category)).Take(200))
        {
            Products.Add(new LinkProductRow(p));
        }

        if (selectedId is { } id && Products.FirstOrDefault(p => p.Id == id) is { } again)
        {
            Selected = again;
        }
    }

    private async Task LoadSelectionAsync(LinkProductRow? row)
    {
        HasSelection = row is not null;
        Linked.Clear();
        Candidates.Clear();
        if (row is null)
        {
            return;
        }

        foreach (var item in row.Links.Linked)
        {
            Linked.Add(new LinkedItemRow(item, _snapshot));
        }

        if (_snapshot is not { } snapshot)
        {
            SelectionNote = "Първо свали днешните цени, за да видиш предложения.";
            return;
        }

        // Off the screen's thread: the suggestions compare the product's name with every article of the day.
        var candidates = await scopes.RunInBackgroundAsync(sp => sp.GetRequiredService<ShopPriceService>().SuggestAsync(row.Id, snapshot, CancellationToken.None));
        if (!ReferenceEquals(row, Selected))
        {
            return; // another product was picked while these were being found
        }

        foreach (var c in candidates)
        {
            Candidates.Add(new CandidateRow(c, row.Links.Unit));
        }

        SelectionNote = Candidates.Count == 0
            ? "Не намирам подобни артикули във веригите. Опитай да преименуваш продукта по-точно (марка, размер)."
            : "Свържи само артикулите, които наистина са същият продукт - после бутонът ги проверява сам.";
    }

    private async Task AfterLinksChangedAsync(Guid productId)
    {
        await LoadProductsAsync();
        Selected = Products.FirstOrDefault(p => p.Id == productId);
        await ShowResultsAsync();
    }
}

/// <summary>A chain in the day's data and how many of its stores it covers.</summary>
public sealed record ChainStores(string Chain, int Stores);

public sealed class CheapestRow(CheapestToday r)
{
    public string Name { get; } = r.ProductName;

    public string BestPrice { get; } = r.Best is { } b
        ? b.Comparable ? Formats.UnitPrice(b.PricePerUnit, r.Unit) : Formats.Money(b.Price) + " / бр."
        : string.Empty;

    public string Where { get; } = r.Best is { } b ? $"{b.Chain} · {b.Store}" + (b.Stores > 1 ? $" · същата цена в още {b.Stores - 1} обекта" : string.Empty) : string.Empty;

    public bool IsPromo { get; } = r.Best?.IsPromo == true;

    public string PromoNote { get; } = r.Best is { IsPromo: true } b ? $"промоция, иначе {Formats.Money(b.RetailPrice)}" : string.Empty;

    public string Article { get; } = r.Best?.ItemName ?? string.Empty;

    public string Paid { get; } = r.LastPaid is { } paid
        ? $"последно {Formats.UnitPrice(paid, r.Unit)}" + (r.LastMerchant is { Length: > 0 } m ? $" в {m}" : string.Empty)
        : string.Empty;

    public string Saving { get; } = r.SavingPerUnit switch
    {
        null => string.Empty,
        > 0.005m and var s => $"−{(s / r.LastPaid!.Value * 100m).ToString("0", Formats.Bulgarian)} %",
        < -0.005m and var s => $"+{(-s / r.LastPaid!.Value * 100m).ToString("0", Formats.Bulgarian)} %",
        _ => "същата цена",
    };

    public bool IsCheaper { get; } = r.SavingPerUnit > 0.005m;

    public bool IsDearer { get; } = r.SavingPerUnit < -0.005m;

    public string Others { get; } = r.Chains.Count > 1
        ? "Също: " + string.Join(" · ", r.Chains.Skip(1).Select(c => $"{c.Chain} {(c.Comparable ? Formats.UnitPrice(c.PricePerUnit, r.Unit) : Formats.Money(c.Price))}{(c.IsPromo ? " (промо)" : string.Empty)}"))
        : string.Empty;

    public bool HasOthers => Others.Length > 0;
}

public sealed class LinkProductRow(ProductLinks p)
{
    public Guid Id { get; } = p.ProductId;

    public ProductLinks Links { get; } = p;

    public string Name { get; } = p.Name;

    public string Detail { get; } = $"{p.Category} · {p.Purchases} покупки";

    public string LinkedText { get; } = p.Linked.Count == 0 ? string.Empty : $"свързан с {p.Linked.Count}";

    public bool IsLinked { get; } = p.Linked.Count > 0;
}

public sealed class LinkedItemRow(ShopItem item, ShopPriceSnapshot? snapshot)
{
    public ShopItem Item { get; } = item;

    public string Name { get; } = item.Name;

    public string Detail { get; } = snapshot is null
        ? item.Chain
        : snapshot.For(item).MinBy(o => o.Price) is { } o
            ? $"{item.Chain} · днес от {Formats.Money(o.Price)}{(o.IsPromo ? " (промо)" : string.Empty)}"
            : $"{item.Chain} · днес не се продава в избраните обекти";
}

public sealed class CandidateRow(ShopCandidate c, QuantityUnit unit)
{
    public ShopItem Item { get; } = c.Item;

    public string Name { get; } = c.Item.Name;

    public string Detail { get; } = $"{c.Item.Chain} · {Formats.Money(c.CheapestPrice)}"
        + (c.SameUnit ? $" = {Formats.UnitPrice(c.PricePerUnit, unit)}" : " · друга мярка")
        + $" · {c.Stores} обекта";

    public string Match { get; } = (c.Score * 100m).ToString("0", CultureInfo.InvariantCulture) + " %";
}

/// <summary>A chain in today's data and whether it is compared.</summary>
public sealed partial class ChainToggle(string name, int stores, bool isIncluded) : ObservableObject
{
    [ObservableProperty]
    private bool _isIncluded = isIncluded;

    public string Name { get; } = name;

    public string Label { get; } = $"{name} ({stores})";
}

public sealed class ChainBasketRow(ChainBasket basket, int priced)
{
    public string Chain { get; } = basket.Chain;

    public string Total { get; } = Formats.Money(basket.Total);

    public string Coverage { get; } = basket.Missing.Count == 0
        ? $"всички {priced}"
        : $"{basket.Covered} от {priced} · няма: {string.Join(", ", basket.Missing)}";

    public bool HasAll { get; } = basket.Missing.Count == 0;
}
