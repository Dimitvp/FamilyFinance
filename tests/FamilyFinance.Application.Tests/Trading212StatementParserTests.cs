using FamilyFinance.Application.Investments;

namespace FamilyFinance.Application.Tests;

public sealed class Trading212StatementParserTests
{
    private const string History = """
        Action,Time,ISIN,Ticker,Name,No. of shares,Price / share,Currency (Price / share),Exchange rate,Result,Currency (Result),Total,Currency (Total),Withholding tax,Currency (Withholding tax),Notes,ID,Currency conversion fee,Currency (Currency conversion fee)
        Deposit,2026-01-05 09:00:00,,,,,,,,,,500.00,EUR,,,,abc,,
        Market buy,2026-01-06 15:31:02,IE00B5BMR087,CSPX,iShares Core S&P 500,0.5,520.10,USD,1.08,,,240.80,EUR,,,,EOF1,0.36,EUR
        Limit sell,2026-02-10 16:02:44.512,IE00B5BMR087,CSPX,iShares Core S&P 500,0.1,530.00,USD,1.09,1.20,EUR,48.62,EUR,,,,EOF2,0.07,EUR
        Dividend (Ordinary),2026-03-15 10:00:00,US1912161007,KO,Coca-Cola,10,0.4335,USD,1.09,,,3.98,EUR,0.77,USD,,,,
        Interest on cash,2026-03-31 00:00:00,,,,,,,,,,0.42,EUR,,,,,,
        """;

    [Fact]
    public void BuysAndSells_BecomeTrades_AndCashLinesAreSkipped()
    {
        var statement = Trading212StatementParser.Parse(new StringReader(History));

        Assert.Equal(BrokerStatement.Trading212, statement.Broker);
        Assert.Equal([("CSPX", 0.5m, 520.10m, "USD"), ("CSPX", -0.1m, 530.00m, "USD")], statement.Trades.Select(t => (t.Symbol, t.Quantity, t.Price, t.Currency)));
        Assert.Equal(new DateTimeOffset(2026, 2, 10, 16, 2, 44, 512, TimeSpan.Zero), statement.Trades[1].TradedAt);
        Assert.Equal("IE00B5BMR087", statement.Instruments["CSPX"].Isin);
    }

    [Fact]
    public void ADividend_IsTheNetPerSharePlusTheTaxKept()
    {
        var dividend = Assert.Single(Trading212StatementParser.Parse(new StringReader(History)).Dividends!);

        // 10 × 0.4335 = 4.34 net, plus 0.77 kept in the US
        Assert.Equal(("KO", "USD", 5.11m, 0.77m, new DateOnly(2026, 3, 15)), (dividend.Symbol, dividend.Currency, dividend.Gross, dividend.Withheld, dividend.PaidOn));
    }

    [Fact]
    public void BrokerStatements_TellTheTwoBrokersApart()
    {
        using var t212 = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(History));
        Assert.Equal(BrokerStatement.Trading212, BrokerStatements.Read(t212).Broker);

        using var other = new MemoryStream("Date,Amount\n2026-01-01,1\n"u8.ToArray());
        Assert.Throws<FormatException>(() => BrokerStatements.Read(other));
    }
}
