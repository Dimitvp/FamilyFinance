using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Investments;

namespace FamilyFinance.Application.Investments;

public enum HistoryRange
{
    /// <summary>The last trading day, every few minutes.</summary>
    Day,

    /// <summary>The last five trading days, every half hour.</summary>
    Week,
    ThreeMonths,
    SixMonths,
    Year,
}

/// <summary>Daily closes of one instrument; empty with a reason when they could not be fetched.</summary>
public sealed record PriceSeries(Guid InstrumentId, IReadOnlyList<(DateOnly Day, decimal Close)> Closes, string? Problem);

/// <summary>Past daily prices. Never throws for data problems.</summary>
public interface IPriceHistory
{
    Task<IReadOnlyList<PriceSeries>> GetAsync(IReadOnlyList<Instrument> instruments, HistoryRange range, CancellationToken cancellationToken);
}

/// <summary>Prices within the last day or week (<see cref="HistoryRange.Day"/>, <see cref="HistoryRange.Week"/>).</summary>
public sealed record IntradaySeries(Guid InstrumentId, IReadOnlyList<(DateTimeOffset At, decimal Price)> Points, string? Problem);

/// <summary>Prices within a day or a week. Never throws for data problems.</summary>
public interface IIntradayPrices
{
    Task<IReadOnlyList<IntradaySeries>> GetAsync(IReadOnlyList<Instrument> instruments, HistoryRange range, CancellationToken cancellationToken);
}

/// <param name="Value">What the positions were worth at that day's close (or at <see cref="At"/>).</param>
/// <param name="Invested">What had been paid for them by then (average cost).</param>
public sealed record PortfolioDay(DateOnly Day, decimal Value, decimal Invested)
{
    /// <summary>The moment of a point within a day or a week; null for a day's close.</summary>
    public DateTimeOffset? At { get; init; }
}

/// <param name="Missing">Instruments whose history couldn't be read; they are left out of the chart.</param>
/// <param name="EstimatedBefore">Bars and coins are estimated from the metal's exchange price before this day.</param>
/// <param name="AtTradePrice">Instruments without a price source, charted at the price of their trades.</param>
/// <param name="OtherCurrency">Positions in another currency, left out so the chart adds up in one currency.</param>
/// <param name="Before">The value just before the range (for a day: the previous close); null when it starts with the chart.</param>
public sealed record PortfolioHistory(
    string Currency,
    IReadOnlyList<PortfolioDay> Days,
    IReadOnlyList<string> Missing,
    DateOnly? EstimatedBefore = null,
    IReadOnlyList<string>? AtTradePrice = null,
    IReadOnlyList<string>? OtherCurrency = null,
    PortfolioDay? Before = null)
{
    /// <summary>
    /// How much the positions gained or lost over the range: the change of value less the money put in meanwhile
    /// (a purchase raises the value but is not a gain).
    /// </summary>
    public decimal? Change => Days.Count == 0 || (Before ?? Days[0]) is not { } from
        ? null
        : (Days[^1].Value - from.Value) - (Days[^1].Invested - from.Invested);

    /// <summary>The change against what was at stake: the value at the start plus the money put in meanwhile.</summary>
    public decimal? ChangePercent => Change is { } change && (Before ?? Days[0]) is var from && from.Value + (Days[^1].Invested - from.Invested) is > 0m and var stake
        ? change / stake * 100m
        : null;
}

/// <summary>
/// Value of the positions in the base currency day by day: units held that day × that day's price. The price is the
/// source's close (Yahoo, Twelve Data), the dealer's buyback for bars and coins, and for an instrument with no source
/// the price of its last trade — so every position counts, even one nobody quotes.
/// </summary>
public sealed class PortfolioHistoryService(
    IHoldingRepository holdings,
    IInstrumentRepository instruments,
    IAccountRepository accounts,
    IPriceHistory history,
    IIntradayPrices intraday,
    TimeZoneInfo timeZone,
    Currencies.BaseCurrency baseCurrency,
    TimeProvider clock)
{
    /// <summary>The history of the accounts whose owner matches <paramref name="filter"/>; everyone's when null.</summary>
    public async Task<PortfolioHistory> GetAsync(HistoryRange range, CancellationToken cancellationToken, OwnerFilter? filter = null)
    {
        var shown = (await accounts.ListAsync(cancellationToken).ConfigureAwait(false))
            .Where(a => filter?.Matches(a.Owner) ?? true)
            .Select(a => a.Id)
            .ToHashSet();
        var all = (await instruments.ListAsync(cancellationToken).ConfigureAwait(false)).ToDictionary(i => i.Id);
        var mine = (await holdings.ListAsync(cancellationToken).ConfigureAwait(false))
            .Where(h => all.ContainsKey(h.InstrumentId) && shown.Contains(h.AccountId) && h.Lots.Count > 0)
            .ToList();
        var otherCurrency = mine.Select(h => all[h.InstrumentId]).Distinct()
            .Where(i => !baseCurrency.Is(i.Currency))
            .Select(i => $"{i.QuoteSymbol} ({i.Currency})")
            .ToList();
        var byId = all.Values.Where(i => baseCurrency.Is(i.Currency)).ToDictionary(i => i.Id);
        var held = mine.Where(h => byId.ContainsKey(h.InstrumentId)).ToList();
        if (held.Count == 0)
        {
            return new PortfolioHistory(baseCurrency.Code, [], [], OtherCurrency: otherCurrency);
        }

        var heldInstruments = held.Select(h => byId[h.InstrumentId]).Distinct().ToList();
        if (range is HistoryRange.Day or HistoryRange.Week)
        {
            return await WithinAsync(range, held, heldInstruments, otherCurrency, cancellationToken).ConfigureAwait(false);
        }

        var quoted = heldInstruments.Where(i => i.Source is PriceSource.Yahoo or PriceSource.TwelveData).ToList();
        var series = (quoted.Count == 0 ? [] : await history.GetAsync(quoted, range, cancellationToken).ConfigureAwait(false))
            .ToDictionary(s => s.InstrumentId);
        var estimatedBefore = await AddBullionAsync(heldInstruments.Where(i => i.IsBullion).ToList(), range, series, cancellationToken).ConfigureAwait(false);

        // No history anywhere: the price of the last trade (or the last price entered), so the position still counts.
        var atTradePrice = new List<string>();
        foreach (var instrument in heldInstruments.Where(i => !series.ContainsKey(i.Id) && (i.Source == PriceSource.None || i.IsBullion)))
        {
            series[instrument.Id] = TradePrices(instrument, held.Where(h => h.InstrumentId == instrument.Id));
            atTradePrice.Add(instrument.QuoteSymbol);
        }

        var missing = held.Select(h => byId[h.InstrumentId]).Distinct()
            .Where(i => series.GetValueOrDefault(i.Id) is not { Closes.Count: > 0 })
            .Select(i => i.QuoteSymbol)
            .ToList();
        var charted = held.Where(h => series.GetValueOrDefault(h.InstrumentId) is { Closes.Count: > 0 }).ToList();
        var days = charted.SelectMany(h => series[h.InstrumentId].Closes.Select(c => c.Day)).Distinct().Order().ToList();

        var points = new List<PortfolioDay>();
        foreach (var day in days)
        {
            var endOfDay = EndOf(day);
            decimal value = 0m, invested = 0m;
            foreach (var h in charted)
            {
                var units = h.QuantityAt(endOfDay);
                if (units == 0m)
                {
                    continue;
                }

                // Markets close on different days: carry the last close forward over holidays.
                var close = series[h.InstrumentId].Closes.LastOrDefault(c => c.Day <= day);
                if (close == default)
                {
                    close = series[h.InstrumentId].Closes[0];
                }

                value += units * close.Close;
                invested += h.CostBasis(baseCurrency.Value, endOfDay).Amount;
            }

            if (invested != 0m || value != 0m)
            {
                points.Add(new PortfolioDay(day, decimal.Round(value, 2), decimal.Round(invested, 2)));
            }
        }

        return new PortfolioHistory(baseCurrency.Code, points, missing, estimatedBefore, atTradePrice, otherCurrency);
    }

    /// <summary>
    /// The last day (from the previous close) or the last five trading days, at the times the exchanges give prices.
    /// Bars, coins and positions without a quote count at their last known price: they move once a day at most.
    /// </summary>
    private async Task<PortfolioHistory> WithinAsync(HistoryRange range, List<Holding> held, List<Instrument> heldInstruments, List<string> otherCurrency, CancellationToken cancellationToken)
    {
        var quoted = heldInstruments.Where(i => i.Source is PriceSource.Yahoo or PriceSource.TwelveData && !i.IsBullion).ToList();
        var series = (quoted.Count == 0 ? [] : await intraday.GetAsync(quoted, range, cancellationToken).ConfigureAwait(false))
            .Where(s => s.Points.Count > 0)
            .ToDictionary(s => s.InstrumentId, s => s.Points.OrderBy(p => p.At).ToList());
        var missing = quoted.Where(i => !series.ContainsKey(i.Id)).Select(i => i.QuoteSymbol).ToList();
        var flat = heldInstruments.Where(i => !series.ContainsKey(i.Id) && !missing.Contains(i.QuoteSymbol))
            .ToDictionary(i => i.Id, i => i.LastPrice ?? held.Where(h => h.InstrumentId == i.Id).SelectMany(h => h.Lots).OrderBy(l => l.TradedAt).LastOrDefault()?.UnitPrice ?? 0m);
        var times = series.Values.SelectMany(s => s.Select(p => p.At)).Distinct().Order().ToList();
        if (times.Count == 0)
        {
            return new PortfolioHistory(baseCurrency.Code, [], missing, OtherCurrency: otherCurrency);
        }

        DateTimeOffset? before = null;
        if (range == HistoryRange.Day)
        {
            // The source gives several days; the chart is the latest one, compared with the close before it.
            var lastDay = LocalDay(times[^1]);
            var start = times.FindIndex(t => LocalDay(t) == lastDay);
            before = start > 0 ? times[start - 1] : null;
            times = times[start..];
        }

        PortfolioDay At(DateTimeOffset moment)
        {
            decimal value = 0m, invested = 0m;
            foreach (var h in held.Where(h => series.ContainsKey(h.InstrumentId) || flat.ContainsKey(h.InstrumentId)))
            {
                var units = h.QuantityAt(moment);
                if (units == 0m)
                {
                    continue;
                }

                // Exchanges open at different times: the last price seen by then, else the first of the range.
                var price = series.TryGetValue(h.InstrumentId, out var points)
                    ? points[Math.Max(points.FindLastIndex(p => p.At <= moment), 0)].Price
                    : flat[h.InstrumentId];
                value += units * price;
                invested += h.CostBasis(baseCurrency.Value, moment).Amount;
            }

            return new PortfolioDay(LocalDay(moment), decimal.Round(value, 2), decimal.Round(invested, 2)) { At = moment };
        }

        var flatNames = heldInstruments.Where(i => flat.ContainsKey(i.Id)).Select(i => i.QuoteSymbol).ToList();
        return new PortfolioHistory(baseCurrency.Code, [.. times.Select(At)], missing, AtTradePrice: flatNames, OtherCurrency: otherCurrency, Before: before is { } b ? At(b) : null);
    }

    private DateOnly LocalDay(DateTimeOffset moment) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(moment, timeZone).DateTime);

    /// <summary>Each trade's price from its day on, and today the last price known (a trade's or one entered by hand).</summary>
    private PriceSeries TradePrices(Instrument instrument, IEnumerable<Holding> holdingsOfIt)
    {
        var trades = holdingsOfIt.SelectMany(h => h.Lots)
            .OrderBy(l => l.TradedAt)
            .GroupBy(l => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(l.TradedAt, timeZone).DateTime))
            .Select(g => (Day: g.Key, Close: g.Last().UnitPrice))
            .ToList();
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var lastKnown = instrument.LastPrice ?? (trades.Count > 0 ? trades[^1].Close : 0m);
        if (lastKnown > 0m && (trades.Count == 0 || trades[^1].Day < today))
        {
            trades.Add((today, lastKnown));
        }

        return new PriceSeries(instrument.Id, trades, null);
    }

    /// <summary>Adds the bars' and coins' series; returns the earliest day before which some of them are estimated.</summary>
    private async Task<DateOnly?> AddBullionAsync(List<Instrument> bullion, HistoryRange range, Dictionary<Guid, PriceSeries> series, CancellationToken cancellationToken)
    {
        if (bullion.Count == 0)
        {
            return null;
        }

        // In-memory instruments for the exchange prices; they are never stored.
        var metals = bullion.Select(BullionHistory.MetalSymbol).OfType<string>().Distinct()
            .ToDictionary(s => s, s => new Instrument(Guid.NewGuid(), s, s, Currency.Usd, InstrumentType.Etf));
        var euroDollar = new Instrument(Guid.NewGuid(), BullionHistory.EuroDollarSymbol, BullionHistory.EuroDollarSymbol, Currency.Usd, InstrumentType.Etf);
        var spots = metals.Count == 0 ? []
            : (await history.GetAsync([.. metals.Values, euroDollar], range, cancellationToken).ConfigureAwait(false)).ToDictionary(s => s.InstrumentId);
        var rate = spots.GetValueOrDefault(euroDollar.Id)?.Closes ?? [];
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

        DateOnly? estimatedBefore = null;
        foreach (var instrument in bullion)
        {
            var spotEuro = BullionHistory.MetalSymbol(instrument) is { } symbol && spots.GetValueOrDefault(metals[symbol].Id) is { } metal
                ? BullionHistory.InEuro(metal.Closes, rate)
                : [];
            if (BullionHistory.Build(instrument, spotEuro, today) is { } built)
            {
                series[instrument.Id] = built.Series;
                if (built.EstimatedBefore is { } day && (estimatedBefore is null || day > estimatedBefore))
                {
                    estimatedBefore = day;
                }
            }
        }

        return estimatedBefore;
    }

    private DateTimeOffset EndOf(DateOnly day)
    {
        var local = day.ToDateTime(new TimeOnly(23, 59, 59));
        return new DateTimeOffset(local, timeZone.GetUtcOffset(local));
    }
}
