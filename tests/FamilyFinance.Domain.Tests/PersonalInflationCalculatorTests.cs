using FamilyFinance.Domain.Inflation;

namespace FamilyFinance.Domain.Tests;

public sealed class PersonalInflationCalculatorTests
{
    private static readonly Guid Bread = Guid.NewGuid();
    private static readonly Guid Milk = Guid.NewGuid();
    private static readonly Guid OneOff = Guid.NewGuid();

    private readonly PersonalInflationCalculator _calculator = new();

    [Fact]
    public void NoObservations_ReturnsEmpty()
    {
        Assert.Empty(_calculator.Calculate([]));
    }

    [Fact]
    public void WeightsPriceChangeBySpendInPreviousMonth()
    {
        // April: 30 € on bread at 1.00, 10 € on milk at 2.00. May: bread +10 %, milk unchanged.
        PriceObservation[] observations =
        [
            new(Bread, new DateOnly(2026, 4, 3), 1.00m, 30m),
            new(Milk, new DateOnly(2026, 4, 5), 2.00m, 10m),
            new(Bread, new DateOnly(2026, 5, 3), 1.10m, 33m),
            new(Milk, new DateOnly(2026, 5, 5), 2.00m, 10m),
        ];

        var result = _calculator.Calculate(observations);

        Assert.Equal(100m, result[0].Index);
        Assert.Equal(107.50m, result[1].Index); // 0.75 × 1.10 + 0.25 × 1.00 = 1.075
        Assert.Equal(7.50m, result[1].MonthOverMonthChangePercent);
        Assert.Equal(2, result[1].ComparedProducts);
    }

    [Fact]
    public void ProductBoughtInOnlyOneMonth_DoesNotAffectIndex()
    {
        PriceObservation[] observations =
        [
            new(Bread, new DateOnly(2026, 4, 3), 1.00m, 10m),
            new(OneOff, new DateOnly(2026, 4, 3), 500m, 500m),
            new(Bread, new DateOnly(2026, 5, 3), 1.00m, 10m),
        ];

        Assert.Equal(100m, _calculator.Calculate(observations)[1].Index);
    }

    [Fact]
    public void MonthWithoutOverlap_CarriesIndexForward()
    {
        PriceObservation[] observations =
        [
            new(Bread, new DateOnly(2026, 4, 3), 1.00m, 10m),
            new(Bread, new DateOnly(2026, 5, 3), 1.20m, 12m),
            new(Milk, new DateOnly(2026, 6, 3), 2.00m, 2m),
        ];

        var result = _calculator.Calculate(observations);

        Assert.Equal(120m, result[2].Index);
        Assert.Equal(0, result[2].ComparedProducts);
    }
}
