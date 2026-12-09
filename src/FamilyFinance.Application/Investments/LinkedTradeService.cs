using FamilyFinance.Application.Abstractions;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Investments;

namespace FamilyFinance.Application.Investments;

/// <summary>A purchase (or sale) entered together with the transfer that moved its money.</summary>
/// <param name="AccountId">The account that holds the position: where the money went for a purchase.</param>
public sealed record LinkedTradeInput(Guid AccountId, Guid InstrumentId, bool IsSale, DateTimeOffset TradedAt, decimal Quantity, decimal PricePerUnit, decimal Fees);

/// <summary>The trade linked to a transfer, for its editor.</summary>
public sealed record LinkedTrade(Guid AccountId, Guid InstrumentId, bool IsSale, decimal Quantity, decimal PricePerUnit, decimal Fees);

/// <summary>
/// Keeps a transfer and the trade it paid for together: one entry in „Транзакции“ moves the money and adds (or removes)
/// the units in „Инвестиции“. Optional — a trade can still be entered on its own, and a transfer without one stays cash.
/// The link is the transfer's id on the trade, so it travels with the position.
/// </summary>
public sealed class LinkedTradeService(IHoldingRepository holdings, IInstrumentRepository instruments, IAccountRepository accounts, IUnitOfWork unitOfWork)
{
    public async Task<LinkedTrade?> FindAsync(Guid transactionId, CancellationToken cancellationToken)
    {
        foreach (var holding in await holdings.ListAsync(cancellationToken).ConfigureAwait(false))
        {
            if (holding.LotFor(transactionId) is { } lot)
            {
                return new LinkedTrade(holding.AccountId, holding.InstrumentId, lot.Quantity < 0m, Math.Abs(lot.Quantity), lot.UnitPrice, lot.Fees.Amount);
            }
        }

        return null;
    }

    /// <summary>
    /// Accounts that can take a linked trade: brokerages, and any account that already holds a position (an account per
    /// ETF, as in Money Manager), each with the instruments it holds, most recently traded first.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<Guid>>> InvestmentAccountsAsync(CancellationToken cancellationToken)
    {
        var held = (await holdings.ListAsync(cancellationToken).ConfigureAwait(false))
            .Where(h => h.Lots.Count > 0)
            .GroupBy(h => h.AccountId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<Guid>)[.. g.OrderByDescending(h => h.Lots.Max(l => l.TradedAt)).Select(h => h.InstrumentId)]);
        foreach (var account in await accounts.ListAsync(cancellationToken).ConfigureAwait(false))
        {
            if (account.Type == Domain.Accounts.AccountType.Brokerage && !held.ContainsKey(account.Id))
            {
                held[account.Id] = [];
            }
        }

        return held;
    }

    /// <summary>Replaces the trade linked to <paramref name="transactionId"/> with <paramref name="trade"/>; null removes it.</summary>
    /// <exception cref="DomainException">The change would leave more sold than bought, or the price is not positive.</exception>
    public async Task SaveAsync(Guid transactionId, LinkedTradeInput? trade, CancellationToken cancellationToken)
    {
        var all = await holdings.ListAsync(cancellationToken).ConfigureAwait(false);
        var previous = all.FirstOrDefault(h => h.LotFor(transactionId) is not null);
        previous?.RemoveLot(previous.LotFor(transactionId)!);

        if (trade is not null)
        {
            await AddAsync(transactionId, trade, all, cancellationToken).ConfigureAwait(false);
        }

        if (previous is { Lots.Count: 0 })
        {
            holdings.Remove(previous); // a position left with no trades goes, as when its last trade is deleted
        }

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task AddAsync(Guid transactionId, LinkedTradeInput trade, IReadOnlyList<Holding> all, CancellationToken cancellationToken)
    {
        _ = await accounts.GetAsync(trade.AccountId, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Account", trade.AccountId);
        var instrument = await instruments.GetAsync(trade.InstrumentId, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Instrument", trade.InstrumentId);
        var holding = all.FirstOrDefault(h => h.AccountId == trade.AccountId && h.InstrumentId == trade.InstrumentId);
        if (holding is null)
        {
            holding = new Holding(Guid.NewGuid(), trade.AccountId, trade.InstrumentId);
            holdings.Add(holding);
        }

        var fees = new Money(trade.Fees, instrument.Currency);
        if (trade.IsSale)
        {
            holding.Sell(trade.TradedAt, trade.Quantity, trade.PricePerUnit, fees, transactionId);
        }
        else
        {
            holding.Buy(trade.TradedAt, trade.Quantity, trade.PricePerUnit, fees, transactionId);
        }
    }
}
