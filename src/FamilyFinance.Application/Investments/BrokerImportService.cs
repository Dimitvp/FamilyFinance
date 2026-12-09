using FamilyFinance.Application.Abstractions;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Investments;

namespace FamilyFinance.Application.Investments;

/// <param name="QuoteSymbol">Symbol for live prices (SXR8.DE); empty when the exchange is unknown and the user must type it.</param>
/// <param name="AccountId">Suggested account: the one named like the ticker (Money Manager keeps one per ETF), else the brokerage.</param>
/// <param name="NewTrades">Trades not in the app yet; already imported ones are skipped.</param>
public sealed record BrokerImportRow(
    string Symbol,
    string Currency,
    string Name,
    string? Isin,
    string QuoteSymbol,
    bool InstrumentExists,
    Guid? AccountId,
    int Trades,
    int NewTrades,
    decimal Quantity,
    decimal? BrokerQuantity = null)
{
    /// <summary>The trades do not add up to what IBKR holds: the statement period probably misses older trades.</summary>
    public bool DisagreesWithBroker => BrokerQuantity is { } held && held != Quantity;
}

public sealed record BrokerImportChoice(string Symbol, string QuoteSymbol, Guid AccountId);

public sealed record BrokerImportResult(int Added, int AlreadyThere);

/// <summary>Brings trades from a broker's statement into the positions; importing the same statement twice adds nothing.</summary>
public sealed class BrokerImportService(
    IInstrumentRepository instruments,
    IHoldingRepository holdings,
    IAccountRepository accounts,
    IUnitOfWork unitOfWork)
{
    public async Task<IReadOnlyList<BrokerImportRow>> PreviewAsync(BrokerStatement statement, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(statement);
        var known = await instruments.ListAsync(cancellationToken).ConfigureAwait(false);
        var allAccounts = await accounts.ListAsync(cancellationToken).ConfigureAwait(false);
        var allHoldings = await holdings.ListAsync(cancellationToken).ConfigureAwait(false);
        var brokerage = BrokerageFor(statement.Broker, allAccounts);

        return statement.Trades
            .GroupBy(t => (t.Symbol, t.Currency))
            .OrderBy(g => g.Key.Symbol, StringComparer.Ordinal)
            .Select(g =>
            {
                var info = statement.Instruments.GetValueOrDefault(g.Key.Symbol);
                var existing = Match(known, g.Key.Symbol, g.Key.Currency, info?.Isin);
                var account = allAccounts.FirstOrDefault(a => string.Equals(a.Name.Trim(), g.Key.Symbol, StringComparison.OrdinalIgnoreCase)) ?? brokerage;
                var holding = existing is null || account is null ? null : allHoldings.FirstOrDefault(h => h.AccountId == account.Id && h.InstrumentId == existing.Id);
                var suffix = IbkrStatementParser.YahooSuffix(info?.ListingExchange)
                    ?? (info?.Isin?.StartsWith("US", StringComparison.Ordinal) == true ? string.Empty : null); // a US share trades under its ticker
                return new BrokerImportRow(
                    g.Key.Symbol,
                    g.Key.Currency,
                    existing?.Name ?? info?.Description ?? g.Key.Symbol,
                    existing?.Isin ?? info?.Isin,
                    existing?.QuoteSymbol ?? (suffix is null ? string.Empty : g.Key.Symbol + suffix),
                    existing is not null,
                    account?.Id,
                    g.Count(),
                    g.Count(t => holding is null || !Contains(holding, t)),
                    g.Sum(t => t.Quantity),
                    statement.Positions?.GetValueOrDefault(g.Key.Symbol)?.Quantity);
            })
            .ToList();
    }

    public async Task<BrokerImportResult> ImportAsync(BrokerStatement statement, IReadOnlyList<BrokerImportChoice> choices, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(choices);
        var known = (await instruments.ListAsync(cancellationToken).ConfigureAwait(false)).ToList();
        int added = 0, skipped = 0;
        foreach (var choice in choices)
        {
            var trades = statement.Trades.Where(t => t.Symbol == choice.Symbol).OrderBy(t => t.TradedAt).ToList();
            if (trades.Count == 0)
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(choice.QuoteSymbol))
            {
                throw new DomainException($"Въведи символ с борсата за {choice.Symbol} (напр. {choice.Symbol}.DE).");
            }

            var currency = new Currency(trades[0].Currency);
            var info = statement.Instruments.GetValueOrDefault(choice.Symbol);
            var instrument = known.FirstOrDefault(i => string.Equals(i.QuoteSymbol, choice.QuoteSymbol.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? Match(known, choice.Symbol, currency.Code, info?.Isin);
            if (instrument is null)
            {
                instrument = new Instrument(Guid.NewGuid(), choice.QuoteSymbol, info?.Description ?? choice.Symbol, currency, InstrumentType.Etf, ValidIsinOrNull(info?.Isin));
                instruments.Add(instrument);
                known.Add(instrument);
            }

            var holding = await holdings.FindAsync(choice.AccountId, instrument.Id, cancellationToken).ConfigureAwait(false);
            if (holding is null)
            {
                holding = new Holding(Guid.NewGuid(), choice.AccountId, instrument.Id);
                holdings.Add(holding);
            }

            foreach (var t in trades)
            {
                if (Contains(holding, t))
                {
                    skipped++;
                    continue;
                }

                var price = t.Price;
                var fees = new Money(t.Fees, currency);
                if (t.Quantity < 0m)
                {
                    holding.Sell(t.TradedAt, -t.Quantity, price, fees);
                }
                else
                {
                    holding.Buy(t.TradedAt, t.Quantity, price, fees);
                }

                added++;
            }
        }

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new BrokerImportResult(added, skipped);
    }

    /// <summary>Where the broker's money goes when no row says otherwise (e.g. a dividend of a symbol not traded in the period).</summary>
    public async Task<Guid?> BrokerageIdAsync(string broker, CancellationToken cancellationToken) =>
        BrokerageFor(broker, await accounts.ListAsync(cancellationToken).ConfigureAwait(false))?.Id;

    /// <summary>The brokerage account named after the broker ("Interactive Brokers", "IBKR", "Trading 212"), else the first one.</summary>
    public static Account? BrokerageFor(string broker, IReadOnlyList<Account> accounts)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        string[] names = broker == BrokerStatement.Trading212 ? ["trading 212", "trading212", "t212"] : ["interactive", "ibkr"];
        var brokerages = accounts.Where(a => a.Type == AccountType.Brokerage && !a.IsArchived).ToList();
        return brokerages.FirstOrDefault(a => names.Any(n => a.Name.Contains(n, StringComparison.OrdinalIgnoreCase))) ?? brokerages.FirstOrDefault();
    }

    /// <summary>
    /// The same fund in the same currency: one ISIN trades on several exchanges and in several currencies (CSPX in USD
    /// in London, SXR8 in EUR in Frankfurt), and a position keeps one currency.
    /// </summary>
    private static Instrument? Match(IEnumerable<Instrument> known, string symbol, string currency, string? isin) =>
        known.FirstOrDefault(i => isin is not null && string.Equals(i.Isin, isin, StringComparison.OrdinalIgnoreCase) && i.Currency.Code == currency)
        ?? known.FirstOrDefault(i => string.Equals(i.Ticker, symbol, StringComparison.OrdinalIgnoreCase) && i.Currency.Code == currency);

    /// <summary>A trade is already in when a lot has the same time, quantity and price.</summary>
    private static bool Contains(Holding holding, BrokerTrade t) =>
        holding.Lots.Any(l => l.TradedAt == t.TradedAt && l.Quantity == t.Quantity && l.UnitPrice == t.Price);

    private static string? ValidIsinOrNull(string? isin)
    {
        if (isin is null)
        {
            return null;
        }

        try
        {
            return Instrument.ValidateIsin(isin);
        }
        catch (DomainException)
        {
            return null;
        }
    }
}
