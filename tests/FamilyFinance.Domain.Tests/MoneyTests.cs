using FamilyFinance.Domain.Common;

namespace FamilyFinance.Domain.Tests;

public sealed class MoneyTests
{
    [Fact]
    public void Add_SameCurrency_SumsAmounts()
    {
        var result = Money.Eur(10.10m) + Money.Eur(0.25m);

        Assert.Equal(Money.Eur(10.35m), result);
    }

    [Fact]
    public void Add_DifferentCurrencies_Throws()
    {
        Assert.Throws<CurrencyMismatchException>(() => Money.Eur(1m) + new Money(1m, Currency.Ron));
    }

    [Fact]
    public void Constructor_RoundsToCents()
    {
        Assert.Equal(31.70m, Money.Eur(95.1m).Divide(3).Amount);
    }

    [Theory]
    [InlineData("eu")]
    [InlineData("")]
    [InlineData("EURO")]
    public void Currency_InvalidCode_Throws(string code)
    {
        Assert.Throws<DomainException>(() => new Currency(code));
    }
}
