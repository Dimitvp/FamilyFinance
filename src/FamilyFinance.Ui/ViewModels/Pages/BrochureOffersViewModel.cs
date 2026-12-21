using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Brochures;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Visuals;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>
/// „Промоции от брошурите“ in „Пазаруване“: the offers read from the grocery brochures, one list per chain that opens and
/// closes, with a search over all of them. Each chain can be left out; its brochures are then not downloaded. Offers for
/// the products we buy often (from the receipts) are marked and come first.
/// </summary>
public sealed partial class BrochureOffersViewModel : ObservableObject
{
    private readonly IScoped<IBrochureService> _brochures;
    private readonly IScoped<IReceiptQueries> _receipts;
    private OwnerFilter _filter = OwnerFilter.Everyone;
    private IReadOnlyList<BrochureReading> _readings = [];
    private BrochureMatcher _matcher = BrochureMatcher.None;

    [ObservableProperty] private bool _isShown;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _status = "Още не са четени брошури. Натисни „Прочети брошурите“.";
    [ObservableProperty] private string _search = string.Empty;
    [ObservableProperty] private string _link = string.Empty;

    public BrochureOffersViewModel(IScoped<IBrochureService> brochures, IScoped<IReceiptQueries> receipts, IBrochureChainsStore store)
    {
        _brochures = brochures;
        _receipts = receipts;
        var excluded = store.ExcludedBrochureChains;
        var closed = store.ClosedBrochureChains;
        Chains = [.. Enum.GetValues<BrochureChain>().Select(c => new BrochureChainGroup(c, !excluded.Contains(c), !closed.Contains(c), store))];
    }

    /// <summary>Lidl, Kaufland, Фантастико: each with its tick and its list.</summary>
    public IReadOnlyList<BrochureChainGroup> Chains { get; }

    /// <summary>Shows what was read before, without going online.</summary>
    public async Task LoadAsync()
    {
        if (_readings.Count > 0)
        {
            return;
        }

        Show(await _brochures.RunAsync(s => s.CurrentAsync(CancellationToken.None)), []);
    }

    /// <summary>The products from the receipts (of whose budget is viewed), to mark the offers for them.</summary>
    public void UseProducts(IEnumerable<BoughtProduct> products, OwnerFilter filter)
    {
        _filter = filter;
        _matcher = new BrochureMatcher(products);
        foreach (var chain in Chains)
        {
            chain.Show(_readings.Where(r => r.Brochure.Chain == chain.Chain), Search, _matcher, PurchasesAsync, force: true);
        }
    }

    /// <summary>Where and for how much the product was bought, from the receipts.</summary>
    private Task<ProductHistory?> PurchasesAsync(Guid product) =>
        _receipts.RunAsync(q => q.ProductHistoryAsync(product, _filter, CancellationToken.None));

    [RelayCommand]
    private void Toggle() => IsShown = !IsShown;

    /// <summary>Downloads and reads the brochures of the ticked chains that came out since the last time.</summary>
    [RelayCommand]
    private async Task RefreshAsync()
    {
        var chains = Chains.Where(c => c.IsIncluded).Select(c => c.Chain).ToHashSet();
        if (chains.Count == 0)
        {
            Status = "Не е избран нито един магазин.";
            return;
        }

        IsBusy = true;
        Status = "Чета брошурите. Всяка е 20-50 MB, затова отнема около минута.";
        try
        {
            var refresh = await _brochures.RunInBackgroundAsync(s => s.RefreshAsync(chains, CancellationToken.None));
            Show(refresh.Readings, refresh.Problems);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Reads the brochure behind the pasted link: Fantastico's site does not let the app read its list.</summary>
    [RelayCommand]
    private async Task ReadLinkAsync()
    {
        if (string.IsNullOrWhiteSpace(Link))
        {
            return;
        }

        IsBusy = true;
        Status = "Чета брошурата от линка.";
        try
        {
            var link = Link;
            Show((await _brochures.RunInBackgroundAsync(s => s.ReadLinkAsync(link, CancellationToken.None))).Readings, []);
            Link = string.Empty;
        }
        catch (Exception ex) when (ex is InvalidDataException or HttpRequestException or IOException or TaskCanceledException)
        {
            Status = $"Не можах да прочета брошурата: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    partial void OnSearchChanged(string value)
    {
        foreach (var chain in Chains)
        {
            chain.Filter(value);
        }
    }

    private void Show(IReadOnlyList<BrochureReading> readings, IReadOnlyList<string> problems)
    {
        _readings = readings;
        foreach (var chain in Chains)
        {
            chain.Show(readings.Where(r => r.Brochure.Chain == chain.Chain), Search, _matcher, PurchasesAsync, force: false);
        }

        Status = problems.Count == 0 && readings.Count == 0
            ? "Няма прочетени брошури."
            : problems.Count == 0 ? string.Empty : $"Не стигнах до: {string.Join("; ", problems)}";
    }
}

/// <summary>One chain in the card: its tick (read it or not), its list that opens and closes, 40 offers at a time.</summary>
public sealed partial class BrochureChainGroup : ObservableObject
{
    public const int PageSize = 40;

    private readonly IBrochureChainsStore _store;
    private List<BrochureOfferRow> _all = [];
    private List<BrochureOfferRow> _matching = [];

    [ObservableProperty] private bool _isIncluded;
    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private bool _hasMore;
    [ObservableProperty] private string _count = string.Empty;

    public BrochureChainGroup(BrochureChain chain, bool isIncluded, bool isOpen, IBrochureChainsStore store)
    {
        Chain = chain;
        _isIncluded = isIncluded;
        _isOpen = isOpen;
        _store = store;
    }

    public BrochureChain Chain { get; }

    public string Name => Chain switch
    {
        BrochureChain.Lidl => "Lidl",
        BrochureChain.Kaufland => "Kaufland",
        _ => "Фантастико",
    };

    /// <summary>Which logo the view shows next to the chain's name.</summary>
    public bool IsLidl => Chain == BrochureChain.Lidl;

    public bool IsKaufland => Chain == BrochureChain.Kaufland;

    public bool IsFantastico => Chain == BrochureChain.Fantastico;

    public ObservableCollection<BrochureOfferRow> Offers { get; } = [];

    partial void OnIsIncludedChanged(bool value) => _store.SaveBrochureChainIncluded(Chain, value);

    partial void OnIsOpenChanged(bool value) => _store.SaveBrochureChainClosed(Chain, !value);

    [RelayCommand]
    private void ToggleOpen() => IsOpen = !IsOpen;

    [RelayCommand]
    private void ShowMore()
    {
        foreach (var row in _matching.Skip(Offers.Count).Take(PageSize))
        {
            Offers.Add(row);
        }

        HasMore = Offers.Count < _matching.Count;
    }

    /// <summary>
    /// The chain's offers, ours first; the list is drawn again only when they changed or the products to mark did
    /// (<paramref name="force"/>).
    /// </summary>
    internal void Show(
        IEnumerable<BrochureReading> readings, string search, BrochureMatcher matcher, Func<Guid, Task<ProductHistory?>> purchases, bool force)
    {
        var rows = readings
            .OrderBy(r => r.Brochure.Kind).ThenBy(r => r.Brochure.ValidFrom)
            .SelectMany(r => r.Offers.Select(o => new BrochureOfferRow(r.Brochure, o, matcher.Match(o.Name), purchases)))
            .OrderBy(r => !r.IsMine)
            .ToList();
        if (force || !rows.Select(r => r.Key).SequenceEqual(_all.Select(r => r.Key)))
        {
            _all = rows;
            Filter(search);
        }
    }

    internal void Filter(string search)
    {
        var words = search.Trim();
        _matching = words.Length == 0
            ? _all
            : [.. _all.Where(r => r.Name.Contains(words, StringComparison.CurrentCultureIgnoreCase))];
        Offers.Clear();
        ShowMore();
        var mine = _all.Count(r => r.IsMine);
        Count = (words.Length == 0 || _matching.Count == _all.Count
            ? $"{_all.Count} оферти"
            : $"{_matching.Count} от {_all.Count} оферти")
            + (mine > 0 ? $", {mine} за твои продукти" : string.Empty);
    }
}

/// <summary>
/// One offer as the card shows it: the product, the brochure price and where in which brochure it is. An offer for a product
/// we buy opens to show where and for how much we bought it, to compare with the brochure price.
/// </summary>
public sealed partial class BrochureOfferRow(
    Brochure brochure, BrochureOffer offer, BoughtProduct? mine = null, Func<Guid, Task<ProductHistory?>>? purchases = null) : ObservableObject
{
    /// <summary>The last purchases shown when the offer is opened; the stores' summary shows the rest.</summary>
    public const int LastPurchases = 8;

    private static readonly CultureInfo Bulgarian = CultureInfo.GetCultureInfo("bg-BG");

    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private string _purchasesNote = string.Empty;

    /// <summary>Per store: how often, the lowest and the last price.</summary>
    public ObservableCollection<string> Stores { get; } = [];

    /// <summary>The last purchases, newest first: day, store, what was paid.</summary>
    public ObservableCollection<string> Purchases { get; } = [];

    /// <summary>Tells two lists apart without comparing every text.</summary>
    public (BrochureChain, string, int, decimal) Key => (brochure.Chain, brochure.Id, offer.Page, offer.Price);

    public string Name => offer.Name ?? "(без име)";

    /// <summary>The offer is for a product we buy often; the view marks it.</summary>
    public bool IsMine => mine is not null;

    public string Mine => mine is null ? string.Empty : $"Купуваш: {mine.Name} ({mine.Purchases} пъти)";

    /// <summary>Opens or closes the purchases; they are read from the receipts the first time.</summary>
    [RelayCommand]
    private async Task ToggleOpenAsync()
    {
        if (mine is null || purchases is null)
        {
            return;
        }

        IsOpen = !IsOpen;
        if (!IsOpen || Stores.Count > 0 || Purchases.Count > 0)
        {
            return;
        }

        var history = await purchases(mine.Id);
        if (history is null || history.Points.Count == 0)
        {
            PurchasesNote = "Няма покупки в бележките.";
            return;
        }

        var unit = Formats.UnitLabel(history.Unit);
        foreach (var store in history.ByMerchant.OrderByDescending(m => m.Count))
        {
            Stores.Add($"{store.Merchant}: {store.Count} пъти, най-ниско {Formats.UnitPrice(store.MinPrice, history.Unit)}, последно {Formats.UnitPrice(store.LastPrice, history.Unit)} ({store.LastDate.ToString("dd.MM.yyyy", Bulgarian)})");
        }

        foreach (var point in history.Points.OrderByDescending(p => p.Date).Take(LastPurchases))
        {
            Purchases.Add($"{point.Date.ToString("dd.MM.yyyy", Bulgarian)}  {point.Merchant}  {Formats.Money(point.Total)} за {point.Quantity.ToString("0.###", Bulgarian)} {unit}");
        }

        PurchasesNote = $"Брошурата: {Price}. Цените по-горе са за 1 {unit}.";
    }

    public string Price => offer.Price.ToString("0.00 €", Bulgarian);

    public string Before => offer.RegularPrice is { } before
        ? $"преди {before.ToString("0.00", Bulgarian)}" + (offer.DiscountPercent is { } cut ? $", -{cut}%" : string.Empty)
        : offer.DiscountPercent is { } only ? $"-{only}%" : string.Empty;

    /// <summary>"21.12-27.12", or "до 10.03" when the chain gives only the last day.</summary>
    private string Days => brochure.ValidFrom is { } from
        ? string.Create(Bulgarian, $"{from:dd.MM}-{brochure.ValidTo:dd.MM}")
        : string.Create(Bulgarian, $"до {brochure.ValidTo:dd.MM}");

    public string Where =>
        $"{(brochure.Kind == BrochureKind.CareBasket ? "Кошница с грижа" : "Брошура")} {Days}, стр. {brochure.PageLabel(offer.Page)}";
}
