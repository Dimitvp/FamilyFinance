namespace FamilyFinance.Application.ShopPrices;

/// <summary>One shopping-list line with today's prices of its product (null when it has none).</summary>
public sealed record BasketItem(string Name, CheapestToday? Prices);

/// <param name="Covered">How many of the priced lines this chain sells today.</param>
/// <param name="Missing">Priced lines this chain does not have today.</param>
public sealed record ChainBasket(string Chain, decimal Total, int Covered, IReadOnlyList<string> Missing);

/// <param name="Chains">Best first: the one that has the most of the list, then the cheapest.</param>
/// <param name="CheapestMix">Each priced line at its cheapest chain — the floor, if one went to several shops.</param>
/// <param name="Unpriced">Lines without today's prices (no linked product, or not sold today).</param>
public sealed record BasketComparison(IReadOnlyList<ChainBasket> Chains, decimal CheapestMix, int Priced, IReadOnlyList<string> Unpriced);

/// <summary>
/// Where a shopping list costs least today: each chain's total for the lines it sells (one piece or package
/// each — the list's free-text quantities are not read), best coverage first. Prices are the chains' own,
/// published daily by КЗП.
/// </summary>
public static class BasketComparer
{
    public static BasketComparison Compare(IReadOnlyList<BasketItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var priced = items.Where(i => i.Prices is { Chains.Count: > 0 }).ToList();
        var unpriced = items.Except(priced).Select(i => i.Name).ToList();
        var chains = priced.SelectMany(i => i.Prices!.Chains.Select(c => c.Chain)).Distinct(StringComparer.Ordinal).ToList();

        var baskets = chains.Select(chain =>
            {
                var here = priced.Select(i => (i.Name, Price: i.Prices!.Chains.Where(c => c.Chain == chain).Select(c => (decimal?)c.Price).Min())).ToList();
                return new ChainBasket(
                    chain,
                    here.Sum(h => h.Price ?? 0m),
                    here.Count(h => h.Price is not null),
                    [.. here.Where(h => h.Price is null).Select(h => h.Name)]);
            })
            .OrderByDescending(b => b.Covered)
            .ThenBy(b => b.Total)
            .ThenBy(b => b.Chain, StringComparer.Ordinal)
            .ToList();

        return new BasketComparison(baskets, priced.Sum(i => i.Prices!.Chains.Min(c => c.Price)), priced.Count, unpriced);
    }
}
