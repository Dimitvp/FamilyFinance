using FamilyFinance.Application.Abstractions;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Investments;

namespace FamilyFinance.Application.Investments;

/// <summary>A new instrument typed in the trade form.</summary>
/// <summary>Where an instrument's price comes from: the source, its symbol there, and for bullion the dealers' pages.</summary>
public sealed record PriceSourceInput(PriceSource Source, string QuoteSymbol, string? PricePages);

/// <param name="PricePages">For bullion: the product's pages at the dealers (igold, Tavex), one per line.</param>
public sealed record NewInstrument(string QuoteSymbol, string Name, string Currency, InstrumentType Type, string? Isin, PriceSource Source, string? PricePages = null);

public sealed record InstrumentOption(Guid Id, string Symbol, string Name, string Currency);

/// <param name="InstrumentId">An existing instrument, or null with <paramref name="NewInstrument"/>.</param>
/// <summary>The new values of a trade being corrected; the account and instrument stay.</summary>
public sealed record TradeChange(DateTimeOffset TradedAt, decimal Quantity, decimal PricePerUnit, decimal Fees, bool IsSale);

/// <param name="TransactionId">The transfer entered together with the trade, if any (see <see cref="LinkedTradeService"/>).</param>
public sealed record TradeInput(
    Guid AccountId,
    Guid? InstrumentId,
    NewInstrument? NewInstrument,
    bool IsSale,
    DateTimeOffset TradedAt,
    decimal Quantity,
    decimal PricePerUnit,
    decimal Fees,
    Guid? TransactionId = null);

/// <summary>Records purchases and sales; a position (holding) is created for the first trade in an account.</summary>
public sealed class InvestmentService(
    IInstrumentRepository instruments,
    IHoldingRepository holdings,
    IAccountRepository accounts,
    IUnitOfWork unitOfWork)
{
    public async Task<IReadOnlyList<InstrumentOption>> InstrumentsAsync(CancellationToken cancellationToken) =>
        (await instruments.ListAsync(cancellationToken).ConfigureAwait(false))
            .OrderBy(i => i.QuoteSymbol, StringComparer.Ordinal)
            .Select(i => new InstrumentOption(i.Id, i.QuoteSymbol, i.Name, i.Currency.Code))
            .ToList();

    /// <summary>The account of the latest trade, so the form opens on the broker used last.</summary>
    public async Task<Guid?> LastUsedAccountAsync(CancellationToken cancellationToken) =>
        (await holdings.ListAsync(cancellationToken).ConfigureAwait(false))
            .Where(h => h.Lots.Count > 0)
            .OrderByDescending(h => h.Lots.Max(l => l.TradedAt))
            .Select(h => (Guid?)h.AccountId)
            .FirstOrDefault();

    public async Task<Guid> RecordTradeAsync(TradeInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        _ = await accounts.GetAsync(input.AccountId, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Account", input.AccountId);
        var instrument = await InstrumentAsync(input, cancellationToken).ConfigureAwait(false);
        var holding = await holdings.FindAsync(input.AccountId, instrument.Id, cancellationToken).ConfigureAwait(false);
        if (holding is null)
        {
            holding = new Holding(Guid.NewGuid(), input.AccountId, instrument.Id);
            holdings.Add(holding);
        }

        var price = input.PricePerUnit;
        var fees = new Money(input.Fees, instrument.Currency);
        if (input.IsSale)
        {
            holding.Sell(input.TradedAt, input.Quantity, price, fees, input.TransactionId);
        }
        else
        {
            holding.Buy(input.TradedAt, input.Quantity, price, fees, input.TransactionId);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return holding.Id;
    }

    /// <summary>Corrects one trade (the n-th lot) of a position: date, quantity, price, fees, buy or sell.</summary>
    public async Task UpdateTradeAsync(Guid holdingId, int lotIndex, TradeChange change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        var holding = await holdings.GetAsync(holdingId, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Holding", holdingId);
        if (lotIndex < 0 || lotIndex >= holding.Lots.Count)
        {
            throw new DomainException("Няма такава сделка.");
        }

        var instrument = await instruments.GetAsync(holding.InstrumentId, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Instrument", holding.InstrumentId);
        holding.ReplaceLot(holding.Lots[lotIndex], change.TradedAt, change.Quantity, change.PricePerUnit, new Money(change.Fees, instrument.Currency), change.IsSale);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Deletes one trade (the n-th lot); a position left with no trades is removed.</summary>
    public async Task DeleteTradeAsync(Guid holdingId, int lotIndex, CancellationToken cancellationToken)
    {
        var holding = await holdings.GetAsync(holdingId, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Holding", holdingId);
        if (lotIndex < 0 || lotIndex >= holding.Lots.Count)
        {
            throw new DomainException("Няма такава сделка.");
        }

        holding.RemoveLot(holding.Lots[lotIndex]);
        if (holding.Lots.Count == 0)
        {
            holdings.Remove(holding);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Where an instrument's price comes from, for the "Цена от" editor.</summary>
    public async Task<PriceSourceInput> GetPriceSourceAsync(string quoteSymbol, CancellationToken cancellationToken)
    {
        var i = await instruments.FindBySymbolAsync(quoteSymbol, cancellationToken).ConfigureAwait(false)
            ?? throw new DomainException($"Няма инструмент {quoteSymbol}.");
        return new PriceSourceInput(i.Source, i.QuoteSymbol, string.Join(Environment.NewLine, i.PricePages));
    }

    /// <summary>Connects an instrument to where its price and history come from; its trades are untouched.</summary>
    public async Task ChangePriceSourceAsync(string quoteSymbol, PriceSourceInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var instrument = await instruments.FindBySymbolAsync(quoteSymbol, cancellationToken).ConfigureAwait(false)
            ?? throw new DomainException($"Няма инструмент {quoteSymbol}.");
        var symbol = input.QuoteSymbol.Trim().ToUpperInvariant();
        if (input.Source == PriceSource.Yahoo)
        {
            Instrument.EnsureYahooSymbolFits(symbol, instrument.Currency);
        }

        if (symbol != instrument.QuoteSymbol && await instruments.FindBySymbolAsync(symbol, cancellationToken).ConfigureAwait(false) is not null)
        {
            throw new DomainException($"Вече има инструмент {symbol} - сделките се записват към него.");
        }

        instrument.ChangePriceSource(input.Source, symbol, Domain.Common.PricePages.Parse(input.PricePages));
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<Instrument> InstrumentAsync(TradeInput input, CancellationToken cancellationToken)
    {
        if (input.InstrumentId is { } id)
        {
            return await instruments.GetAsync(id, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Instrument", id);
        }

        var n = input.NewInstrument ?? throw new DomainException("Избери инструмент или въведи нов.");
        if (string.IsNullOrWhiteSpace(n.QuoteSymbol))
        {
            throw new DomainException("Въведи символ, напр. SXR8.DE.");
        }

        var symbol = n.QuoteSymbol.Trim().ToUpperInvariant();
        if (await instruments.FindBySymbolAsync(symbol, cancellationToken).ConfigureAwait(false) is { } existing)
        {
            return existing;
        }

        var currency = new Currency(n.Currency);
        if (n.Source == PriceSource.Yahoo)
        {
            Instrument.EnsureYahooSymbolFits(symbol, currency);
        }

        var instrument = new Instrument(Guid.NewGuid(), symbol, n.Name, currency, n.Type, n.Isin, n.Source);
        instrument.UsePricePages(Domain.Common.PricePages.Parse(n.PricePages));
        instruments.Add(instrument);
        return instrument;
    }
}
