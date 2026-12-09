using FamilyFinance.Domain.Investments;

namespace FamilyFinance.Application.Investments;

/// <summary>
/// Daily prices of a bar or coin for the chart. Dealers publish only today's buyback, so the app keeps the ones it
/// read (<see cref="Instrument.DailyPrices"/>); before the first of them the price is estimated from the metal's
/// exchange price in euro, scaled so that on the first known day it equals the buyback. That assumes the dealer's
/// price moves with the exchange — close, but an estimate.
/// </summary>
public static class BullionHistory
{
    /// <summary>Gold futures (USD per ounce) at Yahoo.</summary>
    public const string GoldSymbol = "GC=F";

    /// <summary>Silver futures (USD per ounce) at Yahoo.</summary>
    public const string SilverSymbol = "SI=F";

    /// <summary>US dollars per euro at Yahoo.</summary>
    public const string EuroDollarSymbol = "EURUSD=X";

    public static string? MetalSymbol(Instrument instrument) => instrument.Type switch
    {
        InstrumentType.PhysicalGold => GoldSymbol,
        InstrumentType.PhysicalSilver => SilverSymbol,
        _ => null,
    };

    /// <summary>The metal in euro per ounce, day by day: futures ÷ EUR/USD, each carried over days without a close.</summary>
    public static IReadOnlyList<(DateOnly Day, decimal Close)> InEuro(IReadOnlyList<(DateOnly Day, decimal Close)> metalUsd, IReadOnlyList<(DateOnly Day, decimal Close)> usdPerEuro)
    {
        if (metalUsd.Count == 0 || usdPerEuro.Count == 0)
        {
            return [];
        }

        return [.. metalUsd
            .Select(m => (m.Day, Rate: usdPerEuro.LastOrDefault(r => r.Day <= m.Day) is { Close: > 0m } rate ? rate.Close : usdPerEuro[0].Close, m.Close))
            .Where(x => x.Rate > 0m)
            .Select(x => (x.Day, decimal.Round(x.Close / x.Rate, 4)))];
    }

    /// <param name="spotEuro">The metal in euro by day; empty when it couldn't be read.</param>
    /// <returns>The series for the chart and the first day of real buybacks (days before it are estimated), or null when nothing is known.</returns>
    public static (PriceSeries Series, DateOnly? EstimatedBefore)? Build(Instrument instrument, IReadOnlyList<(DateOnly Day, decimal Close)> spotEuro, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(instrument);
        ArgumentNullException.ThrowIfNull(spotEuro);
        var observed = instrument.DailyPrices.Select(p => (p.Day, Close: p.Price)).ToList();
        if (observed.Count == 0 && instrument.LastPrice is { } last)
        {
            observed.Add((instrument.LastPriceAt is { } at ? DateOnly.FromDateTime(at.Date) : today, last));
        }

        if (observed.Count == 0)
        {
            return null;
        }

        var anchor = observed[0];
        var spotOnAnchor = spotEuro.LastOrDefault(s => s.Day <= anchor.Day);
        if (spotOnAnchor == default || spotOnAnchor.Close <= 0m)
        {
            return (new PriceSeries(instrument.Id, observed, null), null);
        }

        var ratio = anchor.Close / spotOnAnchor.Close;
        var estimated = spotEuro.Where(s => s.Day < anchor.Day).Select(s => (s.Day, decimal.Round(s.Close * ratio, 2)));
        return (new PriceSeries(instrument.Id, [.. estimated.Concat(observed)], null), anchor.Day);
    }
}
