using FamilyFinance.Domain.Common;

namespace FamilyFinance.Domain.Investments;

/// <summary>
/// One purchase (or sale, with negative quantity) of an instrument. The unit price keeps all its decimals
/// (IBKR fills fractional orders at prices like 38.940187069); only money totals are rounded to cents.
/// </summary>
/// <param name="TransactionId">The transfer that brought the money for this purchase (or took the sale's money away),
/// when the two were entered as one; the transfer's editor shows and changes the trade with it.</param>
public sealed record Lot(DateTimeOffset TradedAt, decimal Quantity, decimal UnitPrice, Money Fees, Guid? TransactionId = null)
{
    public Currency Currency => Fees.Currency;

    /// <summary>Cash paid (positive) or received (negative) including fees.</summary>
    public Money CashFlow => new Money(UnitPrice * Quantity, Currency) + Fees;
}

/// <summary>
/// One sale with its result for the tax return: the sale price minus the acquisition price of the units sold, both
/// without broker fees (НАП: commissions are not deducted). The acquisition price is the weighted average of the
/// purchases held at the time, as ЗДДФЛ allows when the sold lots cannot be told apart.
/// </summary>
public sealed record RealizedSale(DateTimeOffset SoldAt, decimal Quantity, decimal SalePrice, decimal AcquisitionPrice)
{
    public decimal Result => SalePrice - AcquisitionPrice;
}

/// <summary>Position in one instrument inside one brokerage account (IBKR, Revolut...).</summary>
public sealed class Holding : Entity
{
    private readonly List<Lot> _lots = [];

    public Holding(Guid id, Guid accountId, Guid instrumentId)
        : base(id)
    {
        AccountId = accountId;
        InstrumentId = instrumentId;
    }

    private Holding()
    {
    }

    public Guid AccountId { get; private set; }

    public Guid InstrumentId { get; private set; }

    public IReadOnlyList<Lot> Lots => _lots;

    public decimal Quantity => _lots.Sum(l => l.Quantity);

    public bool IsClosed => Quantity == 0m;

    /// <summary>Units held at <paramref name="asOf"/>.</summary>
    public decimal QuantityAt(DateTimeOffset asOf) => _lots.Where(l => l.TradedAt <= asOf).Sum(l => l.Quantity);

    public DateTimeOffset? FirstTradeAt => _lots.Count == 0 ? null : _lots.Min(l => l.TradedAt);

    /// <summary>
    /// Cost of the units still held (average-cost method): purchases with fees add to it, a sale removes
    /// the sold units at the average cost of that moment.
    /// </summary>
    public Money CostBasis(Currency currency) => CostBasis(currency, DateTimeOffset.MaxValue);

    /// <summary>Cost of what was held at the end of <paramref name="asOf"/> (trades after it are ignored).</summary>
    public Money CostBasis(Currency currency, DateTimeOffset asOf)
    {
        var cost = 0m;
        var units = 0m;
        foreach (var lot in _lots.Where(l => l.TradedAt <= asOf).OrderBy(l => l.TradedAt))
        {
            if (lot.Quantity > 0m)
            {
                cost += lot.CashFlow.Amount;
                units += lot.Quantity;
            }
            else
            {
                cost -= units == 0m ? 0m : cost / units * -lot.Quantity;
                units += lot.Quantity;
            }
        }

        return new Money(decimal.Round(cost, 2), currency);
    }

    /// <summary>Each sale with its sale and acquisition price, oldest first (see <see cref="RealizedSale"/>).</summary>
    public IReadOnlyList<RealizedSale> Sales()
    {
        var sales = new List<RealizedSale>();
        var cost = 0m;
        var units = 0m;
        foreach (var lot in _lots.OrderBy(l => l.TradedAt))
        {
            if (lot.Quantity > 0m)
            {
                cost += lot.Quantity * lot.UnitPrice;
                units += lot.Quantity;
                continue;
            }

            var sold = -lot.Quantity;
            var acquisition = units == 0m ? 0m : cost / units * sold;
            sales.Add(new RealizedSale(lot.TradedAt, sold, decimal.Round(sold * lot.UnitPrice, 2), decimal.Round(acquisition, 2)));
            cost -= acquisition;
            units -= sold;
        }

        return sales;
    }

    /// <summary>Average price paid per unit still held, fees included; null when nothing is held.</summary>
    public decimal? AveragePrice(Currency currency) => Quantity == 0m ? null : CostBasis(currency).Amount / Quantity;

    /// <summary>Profit already taken by sales (proceeds minus the average cost of what was sold).</summary>
    public Money Realized(Currency currency) => CostBasis(currency) - Invested(currency);

    public void RemoveLot(Lot lot)
    {
        if (!_lots.Remove(lot))
        {
            throw new DomainException("Тази сделка не е в позицията.");
        }

        if (_lots.Sum(l => l.Quantity) < 0m)
        {
            _lots.Add(lot);
            throw new DomainException("Без тази покупка продажбите стават повече от купеното.");
        }
    }

    /// <summary>Corrects one trade in place (date, quantity, price, fees, buy or sell); refused if sales would exceed purchases.</summary>
    public void ReplaceLot(Lot lot, DateTimeOffset tradedAt, decimal quantity, decimal pricePerUnit, Money fees, bool isSale)
    {
        var index = _lots.IndexOf(lot);
        if (index < 0)
        {
            throw new DomainException("Тази сделка не е в позицията.");
        }

        Guard.Positive(quantity, nameof(quantity));
        _lots[index] = new Lot(tradedAt, isSale ? -quantity : quantity, CheckPrice(pricePerUnit), CheckFees(fees), lot.TransactionId);
        if (_lots.Sum(l => l.Quantity) < 0m)
        {
            _lots[index] = lot;
            throw new DomainException("След промяната продажбите стават повече от купеното.");
        }
    }

    /// <summary>Net money put in (purchases + fees − sale proceeds).</summary>
    public Money Invested(Currency currency) =>
        _lots.Aggregate(Money.Zero(currency), (sum, lot) => sum + lot.CashFlow);

    /// <param name="fees">Fees in the instrument's currency; it also sets the currency of the trade.</param>
    /// <param name="transactionId">The transfer entered together with this purchase, if any.</param>
    public void Buy(DateTimeOffset tradedAt, decimal quantity, decimal pricePerUnit, Money fees, Guid? transactionId = null) =>
        _lots.Add(new Lot(tradedAt, Guard.Positive(quantity, nameof(quantity)), CheckPrice(pricePerUnit), CheckFees(fees), transactionId));

    /// <summary>The trade entered together with <paramref name="transactionId"/>, if it is in this position.</summary>
    public Lot? LotFor(Guid transactionId) => _lots.FirstOrDefault(l => l.TransactionId == transactionId);

    public void Sell(DateTimeOffset tradedAt, decimal quantity, decimal pricePerUnit, Money fees, Guid? transactionId = null)
    {
        Guard.Positive(quantity, nameof(quantity));
        if (quantity > Quantity)
        {
            throw new DomainException($"Cannot sell {quantity}; only {Quantity} held.");
        }

        _lots.Add(new Lot(tradedAt, -quantity, CheckPrice(pricePerUnit), CheckFees(fees), transactionId));
    }

    private static decimal CheckPrice(decimal price) =>
        price > 0m ? price : throw new DomainException("Цената трябва да е по-голяма от нула.");

    private static Money CheckFees(Money fees) =>
        fees.Amount >= 0m ? fees : throw new DomainException("Таксите не може да са отрицателни.");
}
