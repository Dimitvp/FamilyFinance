using FamilyFinance.Application.Assets;
using FamilyFinance.Domain.Investments;
using FamilyFinance.Infrastructure.Prices;
using PriceTicker.Core.Quotes;

namespace FamilyFinance.Infrastructure.Tests;

/// <summary>A gold bar held in an account is priced at the best dealer buyback, without asking the quote providers.</summary>
public sealed class BullionMarketPricesTests
{
    private sealed class NoQuotes : IQuoteService
    {
        public int Calls { get; private set; }

        public Task<IReadOnlyList<QuoteResult>> GetQuotesAsync(IReadOnlyList<PriceTicker.Core.Instruments.Instrument> instruments, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<QuoteResult>>([]);
        }
    }

    private static GoldValuationTests.FixedPrices Dealers(params DealerPrice[] prices) => new(prices);

    private static Instrument Bar()
    {
        var bar = new Instrument(Guid.NewGuid(), "VALCAMBI10G", "Злато 10 г Valcambi", FamilyFinance.Domain.Common.Currency.Eur, InstrumentType.PhysicalGold, null, PriceSource.BullionBuyback);
        bar.UsePricePages(FamilyFinance.Domain.Common.PricePages.Valcambi10Grams);
        return bar;
    }

    private static string Tavex => FamilyFinance.Domain.Common.PricePages.Valcambi10Grams[0];

    private static string Igold => FamilyFinance.Domain.Common.PricePages.Valcambi10Grams[1];

    [Fact]
    public async Task BarsGetTheBestBuyback()
    {
        var quotes = new NoQuotes();
        var bar = Bar();

        var result = await new PriceTickerMarketPrices(quotes, Dealers(
            new DealerPrice(Tavex, "Tavex", 1148m, 1117m, null, null),
            new DealerPrice(Igold, "igold", 1147.64m, 1121.56m, null, null))).GetAsync([bar], default);

        var quote = Assert.Single(result);
        Assert.Equal((bar.Id, 1121.56m, "EUR"), (quote.InstrumentId, quote.Price, quote.Currency));
        Assert.Equal(0, quotes.Calls);
    }

    [Fact]
    public async Task WithoutDealerPrices_TheProblemIsReported()
    {
        var quote = Assert.Single(await new PriceTickerMarketPrices(new NoQuotes(), Dealers(
                new DealerPrice(Tavex, "Tavex", null, null, null, "няма връзка"),
                new DealerPrice(Igold, "igold", null, null, null, "страницата не отговаря")))
            .GetAsync([Bar()], default));

        Assert.Null(quote.Price);
        Assert.Contains("igold: страницата не отговаря", quote.Problem, StringComparison.Ordinal);
    }
}
