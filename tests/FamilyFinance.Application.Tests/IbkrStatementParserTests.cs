using FamilyFinance.Application.Investments;

namespace FamilyFinance.Application.Tests;

public sealed class IbkrStatementParserTests
{
    // Layout of IBKR's Activity Statement CSV; the numbers are made up.
    internal const string Sample = """
        Statement,Header,Field Name,Field Value
        Statement,Data,Title,Activity Statement
        Trades,Header,DataDiscriminator,Asset Category,Currency,Symbol,Date/Time,Quantity,T. Price,C. Price,Proceeds,Comm/Fee,Basis,Realized P/L,MTM P/L,Code
        Trades,Data,Order,Stocks,EUR,SXR8,"2026-05-14, 04:42:36",0.5,600,601,-300,-1.25,301.25,0,0.5,FP;O
        Trades,Data,Order,Stocks,EUR,SXR8,"2026-06-11, 06:29:28",0.25,620.5,621,-155.13,-1.25,156.38,0,0.12,FP;O
        Trades,SubTotal,,Stocks,EUR,SXR8,,0.75,,,-455.13,-2.5,457.63,0,0.62,
        Trades,Data,Order,Stocks,EUR,DEFS,"2026-07-06, 06:42:07",40,6.1,6.2,-244,-1.25,245.25,0,4,O
        Trades,Data,Order,Stocks,EUR,DEFS,"2026-08-01, 10:00:00",-10,6.5,6.5,65,-1.25,-61.31,2.44,0,C
        Trades,Data,Order,Forex,USD,EUR.USD,"2026-05-14, 04:40:00","1,000",1.08,1.08,-1080,0,,0,0,
        Trades,Total,,Stocks,EUR,,,,,,-634.13,-5,,,,
        Financial Instrument Information,Header,Asset Category,Symbol,Description,Conid,Security ID,Listing Exch,Multiplier,Type,Code
        Financial Instrument Information,Data,Stocks,DEFS,"AMUNDI STOXX EUROPE DEFENSE",123,LU3038520774,SBF,1,ETF,
        Financial Instrument Information,Data,Stocks,SXR8,ISHARES CORE S&P 500,456,IE00B5BMR087,IBIS2,1,ETF,
        """;

    [Fact]
    public void Parse_ReadsStockOrders_SkipsSubtotalsAndForex()
    {
        var statement = IbkrStatementParser.Parse(new StringReader(Sample), TimeZoneInfo.FindSystemTimeZoneById("America/New_York"));

        Assert.Equal(4, statement.Trades.Count);
        var first = statement.Trades[0];
        Assert.Equal(("SXR8", "EUR", 0.5m, 600m, 1.25m), (first.Symbol, first.Currency, first.Quantity, first.Price, first.Fees));
        Assert.Equal(new DateTimeOffset(2026, 5, 14, 8, 42, 36, TimeSpan.Zero), first.TradedAt.ToUniversalTime());
        Assert.Equal(-10m, statement.Trades[3].Quantity);
        Assert.Equal(("LU3038520774", "SBF"), (statement.Instruments["DEFS"].Isin, statement.Instruments["DEFS"].ListingExchange));
    }

    [Fact]
    public void Parse_OneDayStatementWithoutTrades_AsksForALongerPeriod()
    {
        const string oneDay = """
            Statement,Header,Field Name,Field Value
            Statement,Data,Period,"November 25, 2026"
            Open Positions,Header,DataDiscriminator,Asset Category,Currency,Symbol,Quantity,Mult,Cost Price,Cost Basis,Close Price,Value,Unrealized P/L,Code
            Open Positions,Data,Summary,Stocks,EUR,SXR8,0.75,1,610.17,457.63,620,465,7.37,
            """;

        var error = Assert.Throws<FormatException>(() => IbkrStatementParser.Parse(new StringReader(oneDay), TimeZoneInfo.Utc));

        Assert.Contains("November 25, 2026", error.Message, StringComparison.Ordinal);
        Assert.Contains("Year to Date", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_ReadsOpenPositions_ToCheckTheTradesAgainst()
    {
        var statement = IbkrStatementParser.Parse(new StringReader(Sample + "\nOpen Positions,Header,DataDiscriminator,Asset Category,Currency,Symbol,Quantity,Mult,Cost Price,Cost Basis,Close Price,Value,Unrealized P/L,Code\nOpen Positions,Data,Summary,Stocks,EUR,SXR8,0.75,1,610.17,457.63,620,465,7.37,\n"), TimeZoneInfo.Utc);

        Assert.Equal((0.75m, 457.63m), (statement.Positions!["SXR8"].Quantity, statement.Positions["SXR8"].CostBasis));
    }

    [Fact]
    public void Parse_WithoutTradesSection_SaysWhatToDownload()
    {
        var error = Assert.Throws<FormatException>(() => IbkrStatementParser.Parse(new StringReader("Statement,Header,Field Name\n"), TimeZoneInfo.Utc));
        Assert.Contains("CSV", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("IBIS2", ".DE")]
    [InlineData("BVME.ETF", ".MI")]
    [InlineData("SBF", ".PA")]
    [InlineData("AEB", ".AS")]
    [InlineData("NASDAQ", "")]
    [InlineData("PINK", null)]
    public void YahooSuffix_ForListingExchange(string exchange, string? suffix)
    {
        Assert.Equal(suffix, IbkrStatementParser.YahooSuffix(exchange));
    }
}

public sealed class IbkrDividendParsingTests
{
    [Fact]
    public void Dividends_AreMatchedWithTheirWithholdingTax_AndTotalsAreSkipped()
    {
        const string csv = """
            Statement,Header,Field Name,Field Value
            Statement,Data,Period,"January 1, 2026 - December 3, 2026"
            Trades,Header,DataDiscriminator,Asset Category,Currency,Symbol,Date/Time,Quantity,T. Price,Comm/Fee
            Dividends,Header,Currency,Date,Description,Amount
            Dividends,Data,USD,2026-03-25,VWRL(IE00B3RBWM25) Cash Dividend USD 0.40 per Share (Ordinary Dividend),12.00
            Dividends,Data,USD,2026-06-25,KO(US1912161007) Cash Dividend USD 0.51 per Share (Ordinary Dividend),5.10
            Dividends,Data,Total,,,17.10
            Withholding Tax,Header,Currency,Date,Description,Amount,Code
            Withholding Tax,Data,USD,2026-06-25,KO(US1912161007) Cash Dividend USD 0.51 per Share - US Tax,-0.51,
            Withholding Tax,Data,Total,,,-0.51,
            """;

        var statement = IbkrStatementParser.Parse(new StringReader(csv), TimeZoneInfo.Utc);

        Assert.Equal(
            [("VWRL", "IE00B3RBWM25", 12.00m, 0m), ("KO", "US1912161007", 5.10m, 0.51m)],
            statement.Dividends!.Select(d => (d.Symbol, d.Isin, d.Gross, d.Withheld)));
        Assert.Equal(new DateOnly(2026, 6, 25), statement.Dividends![1].PaidOn);
    }
}
