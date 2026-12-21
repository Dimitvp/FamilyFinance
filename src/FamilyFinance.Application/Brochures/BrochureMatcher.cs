using FamilyFinance.Application.ShopPrices;

namespace FamilyFinance.Application.Brochures;

/// <summary>One of our products, as the receipts name it, and how often we bought it.</summary>
public sealed record BoughtProduct(Guid Id, string Name, int Purchases);

/// <summary>
/// Finds which of the products we buy an offer is for: "SCHOFFERHOFER бира пшенична бутилка 500 мл" is our
/// "Бира Schöfferhofer 0.5 л". Words are compared as <see cref="ShopOfferMatcher"/> compares them (endings, Latin and
/// Cyrillic, brands spelled differently); at least two thirds of the product's words must be in the offer. Only products
/// bought more than once count, so that a one-off purchase does not light up the brochure.
/// </summary>
public sealed class BrochureMatcher
{
    public const int OftenBought = 2;

    private const decimal NeededShare = 0.67m;

    private readonly List<(BoughtProduct Product, IReadOnlyList<string> Words)> _products;

    public BrochureMatcher(IEnumerable<BoughtProduct> products)
    {
        ArgumentNullException.ThrowIfNull(products);
        _products = products
            .Where(p => p.Purchases >= OftenBought)
            .Select(p => (p, ShopOfferMatcher.Words(p.Name)))
            .Where(p => p.Item2.Count > 0)
            .ToList();
    }

    /// <summary>No products yet: nothing is matched.</summary>
    public static BrochureMatcher None { get; } = new([]);

    /// <summary>The product the offer is most likely for, or null when it is for none of ours.</summary>
    public BoughtProduct? Match(string? offerName)
    {
        if (string.IsNullOrWhiteSpace(offerName) || _products.Count == 0)
        {
            return null;
        }

        var words = ShopOfferMatcher.Words(offerName);
        return _products
            .Select(p => (p.Product, Share: (decimal)p.Words.Count(w => words.Any(o => ShopOfferMatcher.SameWord(w, o))) / p.Words.Count, p.Words.Count))
            .Where(p => p.Share >= NeededShare)
            .OrderByDescending(p => p.Share).ThenByDescending(p => p.Count).ThenByDescending(p => p.Product.Purchases)
            .Select(p => p.Product)
            .FirstOrDefault();
    }
}
