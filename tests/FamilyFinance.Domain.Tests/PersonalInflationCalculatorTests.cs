using FamilyFinance.Domain.Inflation;
using FamilyFinance.Domain.Receipts;

namespace FamilyFinance.Domain.Tests;

public sealed class PersonalInflationCalculatorTests
{
    private static readonly PricedProduct Bread = new(Guid.NewGuid(), QuantityUnit.Piece);
    private static readonly PricedProduct Milk = new(Guid.NewGuid(), QuantityUnit.Litre);
    private static readonly PricedProduct OneOff = new(Guid.NewGuid(), QuantityUnit.Piece);

    private readonly PersonalInflationCalculator _calculator = new();

    [Fact]
    public void NoObservations_ReturnsEmpty()
    {
        Assert.Empty(_calculator.Calculate([]));
    }

    [Fact]
    public void WeightsPriceChangeBySpendInBothMonths()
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
        Assert.Equal(107.50m, result[1].Index); // bread is 75 % of the spending before and 77 % after: 1.10 ^ 0.759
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

    [Fact]
    public void StockingUpDuringAPromotion_LeavesNoTrace_OnceThePriceIsBack()
    {
        PriceObservation[] observations =
        [
            new(Milk, new DateOnly(2026, 4, 3), 10m, 10m),
            new(Bread, new DateOnly(2026, 4, 3), 1m, 10m),
            new(Milk, new DateOnly(2026, 5, 3), 7m, 28m), // four at the lower price
            new(Bread, new DateOnly(2026, 5, 3), 1m, 10m),
            new(Milk, new DateOnly(2026, 6, 3), 10m, 10m),
            new(Bread, new DateOnly(2026, 6, 3), 1m, 10m),
        ];

        var result = _calculator.Calculate(observations);

        Assert.True(result[1].Index < 100m);
        Assert.Equal(100m, result[2].Index);
    }

    [Fact]
    public void ProductBoughtEveryOtherMonth_IsComparedWithItsLastKnownPrice()
    {
        PriceObservation[] observations =
        [
            new(Milk, new DateOnly(2026, 4, 3), 8m, 8m),
            new(Bread, new DateOnly(2026, 5, 3), 1m, 1m),
            new(Milk, new DateOnly(2026, 6, 3), 10m, 10m),
        ];

        var june = _calculator.Calculate(observations)[2];

        Assert.Equal((125m, 25m, 1), (june.Index, june.MonthOverMonthChangePercent, june.ComparedProducts));
    }

    [Fact]
    public void PricesOfOneProductInDifferentUnits_AreNotCompared()
    {
        PriceObservation[] observations =
        [
            new(Bread with { Unit = QuantityUnit.Kilogram }, new DateOnly(2026, 4, 3), 3m, 3m),
            new(Bread, new DateOnly(2026, 5, 3), 0.60m, 1.20m),
        ];

        Assert.Equal(100m, _calculator.Calculate(observations)[1].Index);
    }

    [Fact]
    public void APriceMoreThanTwiceTheLastOne_IsTakenForAnotherThing()
    {
        PriceObservation[] observations =
        [
            new(Bread, new DateOnly(2026, 4, 3), 1m, 10m),
            new(OneOff, new DateOnly(2026, 4, 3), 0.55m, 1.10m),
            new(Bread, new DateOnly(2026, 5, 3), 1.10m, 11m),
            new(OneOff, new DateOnly(2026, 5, 3), 1.99m, 3.98m),
        ];

        var may = _calculator.Calculate(observations)[1];

        Assert.Equal((110m, 1), (may.Index, may.ComparedProducts));
    }
}
