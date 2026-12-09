using FamilyFinance.Domain.Common;

namespace FamilyFinance.Domain.Currencies;

/// <summary>
/// A currency the household uses besides its base currency and the rate its amounts are converted by, set by hand
/// as in Money Manager ("1 EUR = 5.09 RON"). A card payment's real bank rate differs by a few cents each time,
/// so a single transaction can still carry the base amount the bank actually charged.
/// </summary>
public sealed class CurrencyRate : Entity
{
    public CurrencyRate(Guid id, Currency currency, decimal unitsPerBase, DateOnly updatedOn)
        : base(id)
    {
        Currency = currency;
        Change(unitsPerBase, updatedOn);
    }

    private CurrencyRate()
        : base(Guid.NewGuid())
    {
    }

    public Currency Currency { get; private set; }

    /// <summary>How many units of the currency one unit of the base currency buys (5.09 RON for a euro).</summary>
    public decimal UnitsPerBase { get; private set; }

    public DateOnly UpdatedOn { get; private set; }

    public void Change(decimal unitsPerBase, DateOnly updatedOn)
    {
        UnitsPerBase = Guard.Positive(unitsPerBase, nameof(unitsPerBase));
        UpdatedOn = updatedOn;
    }

    /// <summary>The base-currency value of an amount in this currency, to the cent.</summary>
    public Money ToBase(Money amount, Currency baseCurrency)
    {
        if (amount.Currency != Currency)
        {
            throw new DomainException($"Курсът е за {Currency}, а сумата е в {amount.Currency}.");
        }

        return new Money(decimal.Round(amount.Amount / UnitsPerBase, 2, MidpointRounding.AwayFromZero), baseCurrency);
    }

    /// <summary>The amount in this currency worth the given base-currency amount.</summary>
    public Money FromBase(Money baseAmount) => new(decimal.Round(baseAmount.Amount * UnitsPerBase, 2, MidpointRounding.AwayFromZero), Currency);
}
