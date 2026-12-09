using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Law;
using FamilyFinance.Domain.Pensions;

namespace FamilyFinance.Domain.Tests;

public sealed class ServiceBuyBackTests
{
    private static readonly BuyBackRates From2026August = new(620.20m, 0.148m);

    [Fact]
    public void For_PricesTheMissingMonths_AndHowManyPensionsThatIs()
    {
        var b = ServiceBuyBack.For(20, 815m, From2026August);

        Assert.True(b.Allowed);
        Assert.Equal(91.79m, b.CostPerMonth); // 14.8 % of 620.20
        Assert.Equal(1835.80m, b.Cost);
        Assert.Equal(2.3m, b.PaybackMonths);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(60, true)]
    [InlineData(61, false)]
    public void Allowed_UpToFiveYears(int missing, bool allowed) => Assert.Equal(allowed, ServiceBuyBack.For(missing, 800m, From2026August).Allowed);
}

public sealed class StatutoryRatesTests
{
    [Theory]
    [InlineData(2026, 3, 1, 550.66)]
    [InlineData(2026, 8, 1, 620.20)]
    [InlineData(2027, 5, 1, 620.20)]
    [InlineData(2025, 5, 1, 550.66)]
    public void InForce_IsTheLatestSetThatHasStarted_OrTheEarliestBeforeAny(int year, int month, int day, decimal minimum) =>
        Assert.Equal(minimum, StatutoryRates.InForce(StatutoryRates.BulgariaDefaults(), new DateOnly(year, month, day))!.MinimumInsurableIncome);

    [Fact]
    public void Rates_AreFractions_AndTheMaximumIsAboveTheMinimum()
    {
        Assert.Throws<DomainException>(() => new StatutoryRates(Guid.NewGuid(), default, 600m, 14.8m, 0.1378m, 0.1m, 2300m));
        Assert.Throws<DomainException>(() => new StatutoryRates(Guid.NewGuid(), default, 600m, 0.148m, 0.1378m, 0.1m, 500m));
    }
}
