namespace FamilyFinance.Application.Investments;

/// <summary>One executed order; a negative quantity is a sale.</summary>
public sealed record BrokerTrade(string Symbol, string Currency, DateTimeOffset TradedAt, decimal Quantity, decimal Price, decimal Fees);

/// <summary>What the broker knows about a symbol; <paramref name="ListingExchange"/> in IBKR's naming (IBIS, LSE…), when known.</summary>
public sealed record BrokerInstrument(string Symbol, string? Description, string? Isin, string? ListingExchange);

/// <summary>What the broker says is held at the end of the period, to check the import against.</summary>
public sealed record BrokerPosition(string Symbol, decimal Quantity, decimal CostBasis);

/// <summary>A dividend paid, with the tax kept at source for the same payment.</summary>
public sealed record BrokerDividend(string Symbol, string? Isin, string Currency, DateOnly PaidOn, decimal Gross, decimal Withheld);

/// <summary>A broker's statement, read by a parser for that broker (IBKR, Trading 212): what the import needs from it.</summary>
/// <param name="Broker">The broker's name, for the dialog and to pick its account.</param>
public sealed record BrokerStatement(
    string Broker,
    IReadOnlyList<BrokerTrade> Trades,
    IReadOnlyDictionary<string, BrokerInstrument> Instruments,
    IReadOnlyDictionary<string, BrokerPosition>? Positions = null,
    string? Period = null,
    IReadOnlyList<BrokerDividend>? Dividends = null)
{
    public const string Ibkr = "Interactive Brokers";
    public const string Trading212 = "Trading 212";
}
