using System.Text.RegularExpressions;
using FamilyFinance.Domain.Receipts;

namespace FamilyFinance.Application.ShopPrices;

/// <summary>One article's price in one store on the day of the KZP snapshot. Prices are in euro.</summary>
public sealed partial record ShopOffer(string Chain, string Store, string Name, int Category, decimal RetailPrice, decimal? PromoPrice)
{
    /// <summary>What it costs today: the promotional price when there is one.</summary>
    public decimal Price => PromoPrice ?? RetailPrice;

    public bool IsPromo => PromoPrice is not null;

    public ShopItem Item => new(Chain, Name);

    /// <summary>
    /// The size in the name ("830 гр" → 0.83 kg); a name that only says "кг" ("Краставици кг") is priced per kg.
    /// </summary>
    public ProductSize Size
    {
        get
        {
            var size = ProductSize.Parse(Name);
            return size.Unit == QuantityUnit.Piece && PerKilogram().IsMatch(Name)
                ? new ProductSize(QuantityUnit.Kilogram, 1m)
                : size;
        }
    }

    /// <summary>Price of one comparable unit (piece, kg or l).</summary>
    public decimal PricePerUnit => Size is var s && s.Unit == QuantityUnit.Piece ? Price : decimal.Round(Price / s.Amount, 4);

    [GeneratedRegex(@"(?<![\p{L}\d])(кг|kg)(?![\p{L}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PerKilogram();
}

/// <summary>All offers published for one day, limited to one settlement (EKATTE code).</summary>
public sealed class ShopPriceSnapshot
{
    private readonly ILookup<(string Chain, string Name), ShopOffer> _byItem;

    public ShopPriceSnapshot(DateOnly date, string settlement, IReadOnlyList<ShopOffer> offers)
    {
        Date = date;
        Settlement = settlement;
        Offers = offers;
        _byItem = offers.ToLookup(o => (o.Chain.ToUpperInvariant(), o.Name.ToUpperInvariant()));
    }

    public DateOnly Date { get; }

    public string Settlement { get; }

    public IReadOnlyList<ShopOffer> Offers { get; }

    public int StoreCount => Offers.Select(o => o.Store).Distinct().Count();

    public IReadOnlyList<string> Chains => Offers.Select(o => o.Chain).Distinct().Order(StringComparer.CurrentCulture).ToList();

    /// <summary>The same day with only the stores the filter allows.</summary>
    public ShopPriceSnapshot Where(ShopFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return new ShopPriceSnapshot(Date, Settlement, Offers.Where(filter.Allows).ToList());
    }

    /// <summary>Every store's offer for the article.</summary>
    public IEnumerable<ShopOffer> For(ShopItem item) => _byItem[(item.Chain.ToUpperInvariant(), item.Name.ToUpperInvariant())];
}

/// <summary>Where the published price data comes from (the KZP "Колко струва" open data).</summary>
public interface IShopPriceSource
{
    /// <summary>The newest snapshot available, downloading it when there's none for today yet.</summary>
    Task<ShopPriceSnapshot?> LatestAsync(bool refresh, CancellationToken cancellationToken);

    /// <summary>Keeps an archive the user downloaded themselves and returns its snapshot.</summary>
    Task<ShopPriceSnapshot> ImportAsync(string zipPath, CancellationToken cancellationToken);
}
