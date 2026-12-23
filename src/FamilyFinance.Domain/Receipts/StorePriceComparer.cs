namespace FamilyFinance.Domain.Receipts;

/// <summary>One purchase as the stores are compared by it.</summary>
public sealed record StorePurchase(string Store, PricedProduct Product, DateOnly Date, decimal PricePerUnit, decimal Spent)
{
    public decimal Units => Spent / PricePerUnit;
}

/// <summary>What a product cost per unit in the store, and what it cost in the other stores around the same days.</summary>
public sealed record StoreProductComparison(PricedProduct Product, decimal Here, decimal Elsewhere);

/// <param name="Paid">What the compared purchases cost in the store.</param>
/// <param name="Elsewhere">What the same quantities would have cost in the other stores.</param>
/// <param name="Purchases">How many purchases could be compared.</param>
public sealed record StoreComparison(string Store, decimal Paid, decimal Elsewhere, int Purchases, IReadOnlyList<StoreProductComparison> Products)
{
    /// <summary>100 = as dear as the others, 92 = 8 % cheaper.</summary>
    public decimal Index => Paid / Elsewhere * 100m;
}

/// <summary>Compares stores by the household's own purchases.</summary>
public interface IStorePriceComparer
{
    IReadOnlyList<StoreComparison> Compare(IEnumerable<StorePurchase> purchases);
}

/// <summary>
/// Answers "what did I pay here, and what would the same things have cost elsewhere at the time?". A purchase is
/// compared only with other stores' prices from around the same days, so prices going up over the year are not
/// mistaken for a dear store; each other store counts once, however often it was visited. Prices too far apart to be
/// for the same thing are left out.
/// </summary>
public sealed class StorePriceComparer : IStorePriceComparer
{
    /// <summary>How far apart, either way, two purchases may be to count as "at the same time".</summary>
    public const int WindowDays = 60;

    public IReadOnlyList<StoreComparison> Compare(IEnumerable<StorePurchase> purchases)
    {
        ArgumentNullException.ThrowIfNull(purchases);
        return purchases
            .Where(p => p.PricePerUnit > 0m && p.Spent > 0m)
            .GroupBy(p => p.Product)
            .SelectMany(product => Matched([.. product]))
            .GroupBy(m => m.Purchase.Store)
            .Select(store => new StoreComparison(
                store.Key,
                store.Sum(m => m.Purchase.Spent),
                store.Sum(m => m.CostElsewhere),
                store.Count(),
                [.. store.GroupBy(m => m.Purchase.Product).Select(Summarize)]))
            .ToList();
    }

    /// <summary>The purchases of one product that another store's price can be found for.</summary>
    private static IEnumerable<Match> Matched(List<StorePurchase> purchases) =>
        purchases
            .Select(p => (Purchase: p, Price: PriceElsewhere(p, purchases)))
            .Where(x => x.Price is not null)
            .Select(x => new Match(x.Purchase, x.Purchase.Units * x.Price!.Value));

    private static decimal? PriceElsewhere(StorePurchase purchase, List<StorePurchase> sameProduct)
    {
        var storePrices = sameProduct
            .Where(o => o.Store != purchase.Store && Math.Abs(o.Date.DayNumber - purchase.Date.DayNumber) <= WindowDays)
            .GroupBy(o => o.Store)
            .Select(s => s.Sum(o => o.Spent) / s.Sum(o => o.Units))
            .Where(price => SameGoods.CanCompare(purchase.PricePerUnit, price))
            .ToList();
        return storePrices.Count == 0 ? null : storePrices.Average();
    }

    private static StoreProductComparison Summarize(IGrouping<PricedProduct, Match> product)
    {
        var units = product.Sum(m => m.Purchase.Units);
        return new StoreProductComparison(product.Key, product.Sum(m => m.Purchase.Spent) / units, product.Sum(m => m.CostElsewhere) / units);
    }

    private sealed record Match(StorePurchase Purchase, decimal CostElsewhere);
}
