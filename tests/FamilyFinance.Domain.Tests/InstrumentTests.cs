using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Investments;

namespace FamilyFinance.Domain.Tests;

public sealed class InstrumentTests
{
    [Theory]
    [InlineData("IE00B5BMR087")] // SXR8 - iShares Core S&P 500
    [InlineData("LU0908500753")] // LYP6 - Amundi Stoxx Europe 600
    [InlineData("IE00BFMXXD54")] // VUAA - Vanguard S&P 500 Acc
    public void ValidIsin_IsAccepted(string isin)
    {
        Assert.Equal(isin, Instrument.ValidateIsin(isin.ToLowerInvariant()));
    }

    [Theory]
    [InlineData("IE00B5BMR088")] // wrong check digit
    [InlineData("IE00B5BMR08")]
    [InlineData("1E00B5BMR087")]
    public void InvalidIsin_IsRejected(string isin)
    {
        Assert.Throws<DomainException>(() => Instrument.ValidateIsin(isin));
    }

    [Theory]
    [InlineData("ADS", "EUR")] // Adidas without its exchange: Yahoo reads it as a US ticker
    [InlineData("sap", "EUR")]
    [InlineData("VOD", "GBP")]
    public void YahooPlainTicker_InAnotherCurrencyThanDollars_IsRejected(string symbol, string currency)
    {
        var error = Assert.Throws<DomainException>(() => Instrument.EnsureYahooSymbolFits(symbol, new Currency(currency)));

        Assert.Contains($"{symbol.ToUpperInvariant()}.DE", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ADS.DE", "EUR")]
    [InlineData("AAPL", "USD")]
    [InlineData("BTC-EUR", "EUR")]
    [InlineData("GC=F", "USD")]
    public void YahooSymbol_WithExchangeOrInDollars_IsAccepted(string symbol, string currency)
    {
        Instrument.EnsureYahooSymbolFits(symbol, new Currency(currency));
    }

    [Fact]
    public void Holding_TracksQuantityAndInvestedAmount()
    {
        var holding = new Holding(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        holding.Buy(DateTimeOffset.Now, 0.37980933m, 230.42m, Money.Eur(0m));
        holding.Buy(DateTimeOffset.Now, 0.92971364m, 94.12m, Money.Eur(0m));

        Assert.Equal(1.30952297m, holding.Quantity);
        Assert.Throws<DomainException>(() => holding.Sell(DateTimeOffset.Now, 2m, 1m, Money.Eur(0m)));
    }
}

public sealed class HoldingCostTests
{
    private static readonly DateTimeOffset Day = new(2026, 11, 2, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CostBasis_UsesAverageCost_ThroughSales()
    {
        var holding = new Holding(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        holding.Buy(Day, 10m, 100m, Money.Eur(2m));
        holding.Buy(Day.AddDays(1), 10m, 120m, Money.Eur(2m));
        holding.Sell(Day.AddDays(2), 5m, 130m, Money.Eur(1m));

        // 2 204 € for 20 units → 110.20 each; 15 left cost 1 653 €; sale 650 € − 1 € fee − 551 € cost = 98 € profit.
        Assert.Equal(Money.Eur(1653m), holding.CostBasis(Currency.Eur));
        Assert.Equal(110.2m, holding.AveragePrice(Currency.Eur));
        Assert.Equal(Money.Eur(98m), holding.Realized(Currency.Eur));
    }

    [Fact]
    public void UnitPrice_KeepsAllDecimals_LikeTheBrokersBasis()
    {
        var holding = new Holding(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        holding.Buy(Day, 40m, 6.127m, Money.Eur(1.25m));
        holding.Buy(Day, 6.4201m, 38.940187069m, Money.Eur(1.25m));

        // 245.08 + 1.25 and 250.00 + 1.25 - rounding the unit price to cents would give 246.45.
        Assert.Equal(Money.Eur(497.58m), holding.CostBasis(Currency.Eur));
    }

    [Fact]
    public void RemoveLot_RefusesWhenSalesWouldExceedPurchases()
    {
        var holding = new Holding(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        holding.Buy(Day, 2m, 10m, Money.Eur(0m));
        holding.Sell(Day.AddDays(1), 1m, 12m, Money.Eur(0m));

        Assert.Throws<DomainException>(() => holding.RemoveLot(holding.Lots[0]));
        Assert.Equal(1m, holding.Quantity);
    }

    [Theory]
    [InlineData("sxr8.de", "SXR8", "XETRA")]
    [InlineData("SMH.MI", "SMH", "BORSA ITALIANA")]
    [InlineData("BTC/EUR", "BTC/EUR", "")]
    public void Instrument_ReadsTickerAndExchangeFromSymbol(string symbol, string ticker, string exchange)
    {
        var instrument = new Instrument(Guid.NewGuid(), symbol, "Test", Currency.Eur, InstrumentType.Etf);

        Assert.Equal((ticker, exchange), (instrument.Ticker, instrument.Exchange));
    }
}

public sealed class InstrumentPriceTests
{
    [Fact]
    public void RecordPrice_KeepsTheNewest()
    {
        var i = new Instrument(Guid.NewGuid(), "SXR8.DE", "S&P 500", Currency.Eur, InstrumentType.Etf);
        var now = new DateTimeOffset(2026, 11, 26, 17, 0, 0, TimeSpan.Zero);

        i.RecordPrice(600m, now);
        i.RecordPrice(590m, now.AddHours(-1));

        Assert.Equal((600m, now), (i.LastPrice!.Value, i.LastPriceAt!.Value));
        Assert.Throws<DomainException>(() => i.RecordPrice(0m, now));
    }
}

public sealed class SalesAndMarketsTests
{
    [Theory]
    [InlineData("SXR8.DE", true)]
    [InlineData("SMH.MI", true)]
    [InlineData("DEFS.PA", true)]
    [InlineData("VUSA.L", false)]
    [InlineData("AAPL", false)]
    [InlineData("CSPX.SW", false)]
    public void EuRegulatedMarket_IsReadFromThePriceSymbol(string symbol, bool expected) =>
        Assert.Equal(expected, new FamilyFinance.Domain.Investments.Instrument(Guid.NewGuid(), symbol, "X", FamilyFinance.Domain.Common.Currency.Eur, FamilyFinance.Domain.Investments.InstrumentType.Etf).IsOnEuRegulatedMarket);

    [Fact]
    public void ASale_IsValuedAtTheWeightedAverageCost_WithoutFees()
    {
        var holding = new FamilyFinance.Domain.Investments.Holding(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var fee = FamilyFinance.Domain.Common.Money.Eur(1.25m);
        holding.Buy(new DateTimeOffset(2026, 1, 5, 10, 0, 0, TimeSpan.Zero), 10m, 100m, fee);
        holding.Buy(new DateTimeOffset(2026, 2, 5, 10, 0, 0, TimeSpan.Zero), 10m, 120m, fee);
        holding.Sell(new DateTimeOffset(2026, 3, 5, 10, 0, 0, TimeSpan.Zero), 5m, 130m, fee);
        holding.Sell(new DateTimeOffset(2026, 4, 5, 10, 0, 0, TimeSpan.Zero), 5m, 100m, fee);

        var sales = holding.Sales();

        Assert.Equal([(650m, 550m, 100m), (500m, 550m, -50m)], sales.Select(s => (s.SalePrice, s.AcquisitionPrice, s.Result)));
    }

    [Fact]
    public void ATradeLinkedToItsTransfer_KeepsTheLinkWhenCorrected()
    {
        var transfer = Guid.NewGuid();
        var holding = new Holding(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        holding.Buy(new DateTimeOffset(2026, 12, 4, 14, 0, 0, TimeSpan.Zero), 0.2039m, 735.50m, Money.Eur(0m), transfer);
        holding.Buy(new DateTimeOffset(2026, 11, 4, 14, 0, 0, TimeSpan.Zero), 1m, 700m, Money.Eur(0m));

        holding.ReplaceLot(holding.LotFor(transfer)!, new DateTimeOffset(2026, 12, 4, 14, 0, 0, TimeSpan.Zero), 0.2m, 750m, Money.Eur(0m), isSale: false);

        Assert.Equal((0.2m, 750m), (holding.LotFor(transfer)!.Quantity, holding.LotFor(transfer)!.UnitPrice));
        Assert.Null(holding.LotFor(Guid.NewGuid()));
    }
}
