using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Domain.Receipts;

namespace FamilyFinance.Application.ShopPrices;

/// <summary>Today's price of a linked article in one chain: its cheapest store, and how many stores have that same price.</summary>
public sealed record ChainPrice(string Chain, string Store, string ItemName, decimal Price, decimal RetailPrice, decimal PricePerUnit, bool IsPromo, bool Comparable, int Stores);

/// <summary>Where one of our products is cheapest today, next to what we usually pay for it (all per comparable unit).</summary>
public sealed record CheapestToday(
    Guid ProductId,
    string ProductName,
    QuantityUnit Unit,
    decimal? LastPaid,
    string? LastMerchant,
    IReadOnlyList<ChainPrice> Chains)
{
    public ChainPrice? Best => Chains.FirstOrDefault(c => c.Comparable) ?? (Chains.Count > 0 ? Chains[0] : null);

    /// <summary>How much less (positive) or more one unit costs at the best place than we paid last time.</summary>
    public decimal? SavingPerUnit => Best is { Comparable: true } best && LastPaid is { } paid ? paid - best.PricePerUnit : null;
}

/// <summary>A product we buy, its links to the chains' articles and today's suggestions for more links.</summary>
public sealed record ProductLinks(Guid ProductId, string Name, string Category, QuantityUnit Unit, int Purchases, IReadOnlyList<ShopItem> Linked);

/// <summary>
/// "Къде е най-евтино днес": the products we buy, linked once to the same articles in the chains' published
/// price lists, priced from the newest KZP snapshot.
/// </summary>
public sealed class ShopPriceService(IShopPriceSource source, IProductRepository products, IReceiptQueries receipts, IUnitOfWork unitOfWork)
{
    public Task<ShopPriceSnapshot?> SnapshotAsync(bool refresh, CancellationToken cancellationToken) =>
        source.LatestAsync(refresh, cancellationToken);

    public Task<ShopPriceSnapshot> ImportAsync(string zipPath, CancellationToken cancellationToken) =>
        source.ImportAsync(zipPath, cancellationToken);

    /// <summary>Our products, most bought first, with what each is linked to.</summary>
    public async Task<IReadOnlyList<ProductLinks>> ProductsAsync(OwnerFilter filter, CancellationToken cancellationToken)
    {
        var all = (await products.ListAsync(cancellationToken)).ToDictionary(p => p.Id);
        var bought = await receipts.ProductsAsync(filter, cancellationToken);
        return bought
            .Where(s => all.ContainsKey(s.Id))
            .OrderByDescending(s => all[s.Id].ShopItems.Count > 0)
            .ThenByDescending(s => s.Purchases)
            .Select(s => new ProductLinks(s.Id, s.Name, s.Category, s.Unit, s.Purchases, all[s.Id].ShopItems))
            .ToList();
    }

    public async Task<IReadOnlyList<ShopCandidate>> SuggestAsync(Guid productId, ShopPriceSnapshot snapshot, CancellationToken cancellationToken)
    {
        var product = await FindAsync(productId, cancellationToken);
        return ShopOfferMatcher.Suggest(product, snapshot)
            .Where(c => !product.ShopItems.Any(i => i.Is(c.Item.Chain, c.Item.Name)))
            .ToList();
    }

    public async Task LinkAsync(Guid productId, ShopItem item, CancellationToken cancellationToken)
    {
        (await FindAsync(productId, cancellationToken)).LinkShopItem(item);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    public async Task UnlinkAsync(Guid productId, ShopItem item, CancellationToken cancellationToken)
    {
        (await FindAsync(productId, cancellationToken)).UnlinkShopItem(item);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Every linked product priced today, biggest saving first; products not on sale anywhere today are left out.</summary>
    public async Task<IReadOnlyList<CheapestToday>> CheapestAsync(ShopPriceSnapshot snapshot, OwnerFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var linked = (await products.ListAsync(cancellationToken)).Where(p => p.ShopItems.Count > 0).ToList();
        var bought = (await receipts.ProductsAsync(filter, cancellationToken)).ToDictionary(s => s.Id);
        var result = new List<CheapestToday>();
        foreach (var product in linked)
        {
            var chains = product.ShopItems
                .SelectMany(snapshot.For)
                .GroupBy(o => o.Chain)
                .Select(g =>
                {
                    var best = g.MinBy(o => o.PricePerUnit)!;
                    return new ChainPrice(best.Chain, best.Store, best.Name, best.Price, best.RetailPrice, best.PricePerUnit, best.IsPromo,
                        best.Size.Unit == product.ComparableUnit, g.Where(o => o.PricePerUnit == best.PricePerUnit).Select(o => o.Store).Distinct().Count());
                })
                .OrderByDescending(c => c.Comparable)
                .ThenBy(c => c.PricePerUnit)
                .ToList();
            if (chains.Count == 0)
            {
                continue;
            }

            // A price paid per piece can't be set against a shop's price per kg.
            var summary = bought.GetValueOrDefault(product.Id) is { } s && s.Unit == product.ComparableUnit ? s : null;
            result.Add(new CheapestToday(product.Id, product.Name, product.ComparableUnit, summary?.LastPrice, summary?.LastMerchant, chains));
        }

        return result.OrderByDescending(r => r.SavingPerUnit ?? decimal.MinValue).ToList();
    }

    private async Task<Product> FindAsync(Guid productId, CancellationToken cancellationToken) =>
        (await products.ListAsync(cancellationToken)).FirstOrDefault(p => p.Id == productId)
        ?? throw new InvalidOperationException("Продуктът не е намерен.");
}
