using FamilyFinance.Domain.Investments;
using PriceTicker.Infrastructure.TwelveData;
using PriceTicker.Infrastructure.Yahoo;
using TickerInstrument = PriceTicker.Core.Instruments.Instrument;

namespace FamilyFinance.Infrastructure.Prices;

/// <summary>Our instrument as the PriceTicker providers know it; the id round-trips as the Guid in "N" format.</summary>
internal static class TickerInstruments
{
    public static TickerInstrument From(Instrument i) => new(
        i.Id.ToString("N"),
        i.Name,
        i.QuoteSymbol,
        i.Source == PriceSource.TwelveData ? TwelveDataProvider.ProviderKey : YahooChartProvider.ProviderKey,
        PriceTicker.Core.Instruments.Isin.TryParse(i.Isin, out var isin) ? isin : null);
}
