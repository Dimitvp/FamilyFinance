using FamilyFinance.Application.Investments;
using FamilyFinance.Domain.Investments;
using PriceTicker.Core.Bullion;
using PriceTicker.Core.Quotes;

namespace FamilyFinance.Infrastructure.Prices;

/// <summary>Live prices through the providers of the PriceTicker widget (shared as a git submodule).</summary>
internal sealed class PriceTickerMarketPrices(IQuoteService quotes, Application.Assets.IBullionPrices bullion) : IMarketPrices
{
    public async Task<IReadOnlyList<MarketQuote>> GetAsync(IReadOnlyList<Instrument> instruments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(instruments);
        var result = new List<MarketQuote>();
        var bars = instruments.Where(i => i.Source == PriceSource.BullionBuyback).ToList();
        if (bars.Count > 0)
        {
            result.AddRange(await BuybackAsync(bars, cancellationToken).ConfigureAwait(false));
        }

        var requests = instruments.Where(i => i.Source is PriceSource.Yahoo or PriceSource.TwelveData).Select(TickerInstruments.From).ToList();
        if (requests.Count > 0)
        {
            var results = await quotes.GetQuotesAsync(requests, cancellationToken).ConfigureAwait(false);
            result.AddRange(results.Select(ToQuote));
        }

        return result;
    }

    /// <summary>Every bullion instrument gets the best buyback among its product pages today (in euro).</summary>
    private async Task<IEnumerable<MarketQuote>> BuybackAsync(List<Instrument> bars, CancellationToken cancellationToken)
    {
        var byPage = (await bullion.PricesAsync(bars.SelectMany(i => i.PricePages), cancellationToken).ConfigureAwait(false))
            .ToDictionary(p => p.Page, StringComparer.OrdinalIgnoreCase);
        return bars.Select(i =>
        {
            var dealers = i.PricePages.Select(p => byPage[p]).ToList();
            var best = Application.Assets.GoldValuationService.BestBuyback(dealers);
            var problem = best is null
                ? dealers.Count == 0 ? "Няма страница на продукта при търговец." : "Няма цена: " + string.Join("; ", dealers.Select(p => $"{p.Dealer}: {p.Problem}"))
                : null;
            return new MarketQuote(i.Id, best?.Buyback, null, best is null ? null : "EUR", best?.AsOf ?? DateTimeOffset.Now, problem);
        });
    }

    private static MarketQuote ToQuote(QuoteResult result)
    {
        var id = Guid.ParseExact(result.Instrument.Id, "N");
        return result switch
        {
            QuoteAvailable { Quote: var q } => new MarketQuote(id, q.Price, q.PreviousClose, q.Currency, q.AsOf, null),
            QuoteUnavailable u => new MarketQuote(id, null, null, null, null, u.Reason),
            _ => new MarketQuote(id, null, null, null, null, "Няма цена."),
        };
    }
}
