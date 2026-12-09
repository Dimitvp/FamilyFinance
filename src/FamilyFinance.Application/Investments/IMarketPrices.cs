using FamilyFinance.Domain.Investments;

namespace FamilyFinance.Application.Investments;

/// <param name="Price">Last price; null when it could not be fetched (see <paramref name="Problem"/>).</param>
/// <param name="PreviousClose">Close of the previous session, for the day's change.</param>
public sealed record MarketQuote(Guid InstrumentId, decimal? Price, decimal? PreviousClose, string? Currency, DateTimeOffset? AsOf, string? Problem)
{
    public decimal? DayChangePercent => Price is { } p && PreviousClose is { } c && c > 0m ? (p - c) / c * 100m : null;
}

/// <summary>Live prices for instruments. Never throws for data problems; each quote says what went wrong.</summary>
public interface IMarketPrices
{
    Task<IReadOnlyList<MarketQuote>> GetAsync(IReadOnlyList<Instrument> instruments, CancellationToken cancellationToken);
}
