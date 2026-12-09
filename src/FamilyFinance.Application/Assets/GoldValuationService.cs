using FamilyFinance.Application.Abstractions;
using FamilyFinance.Domain.Assets;
using FamilyFinance.Domain.Common;

namespace FamilyFinance.Application.Assets;

/// <summary>A dealer's prices for one product page (in euro, as the Bulgarian dealers show them), or why they couldn't be read.</summary>
public sealed record DealerPrice(string Page, string Dealer, decimal? Buy, decimal? Buyback, DateTimeOffset? AsOf, string? Problem);

/// <summary>Reads buy and buyback prices from dealers' product pages (igold, Tavex).</summary>
public interface IBullionPrices
{
    /// <summary>The dealer a page belongs to, or null when no reader knows the site.</summary>
    string? DealerOf(string page);

    /// <summary>One result per distinct page, in the order given.</summary>
    Task<IReadOnlyList<DealerPrice>> PricesAsync(IEnumerable<string> pages, CancellationToken cancellationToken);
}

/// <summary>What one tracked asset was valued at (or why it wasn't).</summary>
public sealed record AssetBuyback(string Asset, IReadOnlyList<DealerPrice> Dealers, DealerPrice? Best);

/// <param name="Assets">Every gold or silver asset that follows a dealer's buyback.</param>
public sealed record GoldValuation(IReadOnlyList<AssetBuyback> Assets)
{
    public int Updated => Assets.Count(a => a.Best is not null);
}

/// <summary>
/// Values gold and silver at what a dealer would pay for it today (the best buyback among the product's pages), as
/// Стойне counts assets: the price it sells for, not what it cost.
/// </summary>
public sealed class GoldValuationService(IBullionPrices prices, IPersonalAssetRepository assets, IUnitOfWork unitOfWork, TimeProvider clock)
{
    /// <summary>The dealers' prices are in euro: the pages read are Bulgarian ones.</summary>
    private static readonly Currency DealerCurrency = Currency.Eur;

    public async Task<GoldValuation> RefreshAsync(CancellationToken cancellationToken)
    {
        var tracked = (await assets.ListAsync(cancellationToken).ConfigureAwait(false))
            .Where(a => a.Kind == AssetKind.Gold && a.Pieces is not null && a.PricePages.Count > 0)
            .ToList();
        if (tracked.Count == 0)
        {
            return new GoldValuation([]);
        }

        var byPage = (await prices.PricesAsync(tracked.SelectMany(a => a.PricePages), cancellationToken).ConfigureAwait(false))
            .ToDictionary(p => p.Page, StringComparer.OrdinalIgnoreCase);
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var results = new List<AssetBuyback>();
        foreach (var asset in tracked)
        {
            var dealers = asset.PricePages.Select(p => byPage[p]).ToList();
            var best = BestBuyback(dealers);
            if (best is not null)
            {
                asset.RevalueAtBuyback(new Money(best.Buyback!.Value, DealerCurrency), best.Dealer, today);
            }

            results.Add(new AssetBuyback(asset.Name, dealers, best));
        }

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new GoldValuation(results);
    }

    /// <summary>The dealer paying the most, or null when none could be read.</summary>
    public static DealerPrice? BestBuyback(IEnumerable<DealerPrice> dealers) =>
        dealers.Where(d => d.Buyback is > 0m).MaxBy(d => d.Buyback);
}
