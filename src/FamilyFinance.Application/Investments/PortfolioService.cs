using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Investments;

namespace FamilyFinance.Application.Investments;

public sealed record TradeView(int Index, DateTimeOffset TradedAt, bool IsSale, decimal Quantity, decimal PricePerUnit, decimal Fees);

/// <param name="Price">Live price, or the last trade price when none could be fetched (<paramref name="IsLivePrice"/> false).</param>
public sealed record PositionView(
    Guid HoldingId,
    Guid AccountId,
    string AccountName,
    string Symbol,
    string Name,
    string? Isin,
    string Currency,
    decimal Quantity,
    decimal? AveragePrice,
    decimal Cost,
    decimal Price,
    bool IsLivePrice,
    DateTimeOffset? PriceAsOf,
    string? PriceProblem,
    decimal? DayChangePercent,
    decimal Realized,
    IReadOnlyList<TradeView> Trades)
{
    public decimal Value => Quantity * Price;

    /// <summary>Broker fees of all the trades, bought and sold.</summary>
    public decimal Fees => Trades.Sum(t => t.Fees);

    public decimal Gain => Value - Cost;

    public decimal? GainPercent => Cost > 0m ? Gain / Cost * 100m : null;
}

/// <summary>Totals are per currency: positions are not converted, so EUR and USD are never added together.</summary>
public sealed record PortfolioTotals(string Currency, decimal Cost, decimal Value, decimal Realized, decimal Fees = 0m)
{
    public decimal Gain => Value - Cost;

    public decimal? GainPercent => Cost > 0m ? Gain / Cost * 100m : null;
}

public sealed record Portfolio(IReadOnlyList<PositionView> Positions, IReadOnlyList<PortfolioTotals> Totals, DateTimeOffset? CheckedAt);

/// <summary>Positions with their value at live prices (or at the last trade price when offline).</summary>
public sealed class PortfolioService(
    IHoldingRepository holdings,
    IInstrumentRepository instruments,
    IAccountRepository accounts,
    IMarketPrices prices,
    IUnitOfWork unitOfWork,
    TimeProvider clock)
{
    /// <summary>
    /// The positions of the accounts whose owner matches <paramref name="filter"/> ("Чий бюджет"); everyone's when null.
    /// </summary>
    public async Task<Portfolio> GetAsync(bool withLivePrices, CancellationToken cancellationToken, OwnerFilter? filter = null)
    {
        var all = await holdings.ListAsync(cancellationToken).ConfigureAwait(false);
        var byId = (await instruments.ListAsync(cancellationToken).ConfigureAwait(false)).ToDictionary(i => i.Id);
        var shown = (await accounts.ListAsync(cancellationToken).ConfigureAwait(false))
            .Where(a => filter?.Matches(a.Owner) ?? true)
            .ToDictionary(a => a.Id, a => a.Name);
        var held = all.Where(h => byId.ContainsKey(h.InstrumentId) && shown.ContainsKey(h.AccountId)).ToList();
        var quotes = withLivePrices && held.Count > 0
            ? (await prices.GetAsync(held.Select(h => byId[h.InstrumentId]).Where(i => i.Source != PriceSource.None).Distinct().ToList(), cancellationToken).ConfigureAwait(false))
                .ToDictionary(q => q.InstrumentId)
            : [];

        await RememberPricesAsync(byId, quotes.Values, cancellationToken).ConfigureAwait(false);
        var positions = held
            .Select(h => ToView(h, byId[h.InstrumentId], shown[h.AccountId], quotes.GetValueOrDefault(h.InstrumentId)))
            .OrderBy(p => p.AccountName, StringComparer.CurrentCulture)
            .ThenBy(p => p.Quantity == 0m)
            .ThenByDescending(p => p.Value)
            .ToList();
        var totals = positions
            .GroupBy(p => p.Currency)
            .Select(g => new PortfolioTotals(g.Key, g.Sum(p => p.Cost), g.Sum(p => p.Value), g.Sum(p => p.Realized), g.Sum(p => p.Fees)))
            .ToList();

        return new Portfolio(positions, totals, withLivePrices ? clock.GetUtcNow() : null);
    }

    private async Task RememberPricesAsync(Dictionary<Guid, Instrument> byId, IEnumerable<MarketQuote> quotes, CancellationToken cancellationToken)
    {
        var changed = false;
        foreach (var q in quotes)
        {
            if (q is { Price: { } price } && byId.TryGetValue(q.InstrumentId, out var i) && SameCurrency(q, i))
            {
                i.RecordPrice(price, q.AsOf ?? clock.GetUtcNow());
                i.RecordDailyPrice(DateOnly.FromDateTime(clock.GetLocalNow().DateTime), price);
                changed = true;
            }
        }

        if (changed)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static bool SameCurrency(MarketQuote q, Instrument i) =>
        q.Currency is null || string.Equals(q.Currency, i.Currency.Code, StringComparison.OrdinalIgnoreCase);

    private static PositionView ToView(Holding h, Instrument i, string account, MarketQuote? quote)
    {
        var lastTrade = h.Lots.OrderBy(l => l.TradedAt).LastOrDefault();
        var live = quote?.Price is not null && SameCurrency(quote, i);
        var problem = quote is null ? null
            : quote.Price is null ? quote.Problem
            : live ? null
            : $"Цената е в {quote.Currency}, а позицията в {i.Currency.Code}.";

        return new PositionView(
            h.Id,
            h.AccountId,
            account,
            i.QuoteSymbol,
            i.Name,
            i.Isin,
            i.Currency.Code,
            h.Quantity,
            h.AveragePrice(i.Currency),
            h.CostBasis(i.Currency).Amount,
            live ? quote!.Price!.Value : i.LastPrice ?? lastTrade?.UnitPrice ?? 0m,
            live,
            live ? quote!.AsOf : i.LastPriceAt ?? lastTrade?.TradedAt,
            problem,
            live ? quote!.DayChangePercent : null,
            h.Realized(i.Currency).Amount,
            h.Lots.Select((l, index) => new TradeView(index, l.TradedAt, l.Quantity < 0m, Math.Abs(l.Quantity), l.UnitPrice, l.Fees.Amount))
                .OrderByDescending(t => t.TradedAt)
                .ToList());
    }
}
