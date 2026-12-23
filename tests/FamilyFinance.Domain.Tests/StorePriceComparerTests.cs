using FamilyFinance.Domain.Receipts;

namespace FamilyFinance.Domain.Tests;

public sealed class StorePriceComparerTests
{
    private static readonly PricedProduct Coffee = new(Guid.NewGuid(), QuantityUnit.Piece);
    private static readonly DateOnly April = new(2026, 4, 1);

    private readonly StorePriceComparer _comparer = new();

    private static StorePurchase Buy(string store, DateOnly date, decimal price, decimal units = 1m) => new(store, Coffee, date, price, price * units);

    private decimal IndexOf(string store, params StorePurchase[] purchases) =>
        decimal.Round(_comparer.Compare(purchases).Single(s => s.Store == store).Index, 1);

    [Fact]
    public void ComparesWhatWasPaid_WithTheSameQuantitiesElsewhere()
    {
        StorePurchase[] purchases = [Buy("Lidl", April, 8m, units: 2m), Buy("Billa", April, 10m)];

        var lidl = _comparer.Compare(purchases).Single(s => s.Store == "Lidl");

        Assert.Equal((16m, 20m, 1), (lidl.Paid, lidl.Elsewhere, lidl.Purchases));
        Assert.Equal(80m, lidl.Index);
        Assert.Equal(new StoreProductComparison(Coffee, 8m, 10m), Assert.Single(lidl.Products));
    }

    [Fact]
    public void ChangingPrices_WithTheSameAverage_AreNotDearer() =>
        Assert.Equal(100m, IndexOf("A", Buy("A", April, 0.60m), Buy("A", April, 1.40m), Buy("B", April, 1.00m)));

    [Fact]
    public void AStoreVisitedOften_IsNotComparedWithItself()
    {
        var often = Enumerable.Range(0, 9).Select(d => Buy("A", April.AddDays(d), 1.00m));

        Assert.Equal(125m, IndexOf("A", [.. often, Buy("B", April, 0.80m)]));
    }

    [Fact]
    public void AnotherStoreVisitedOften_CountsOnce() =>
        Assert.Equal(100m, IndexOf("A", Buy("A", April, 2m), Buy("B", April, 1m), Buy("B", April, 1m), Buy("B", April, 1m), Buy("C", April, 3m)));

    [Theory]
    [InlineData(StorePriceComparer.WindowDays, 2)]
    [InlineData(StorePriceComparer.WindowDays + 1, 0)]
    public void OnlyPurchasesAroundTheSameDays_AreCompared(int daysApart, int storesCompared) =>
        Assert.Equal(storesCompared, _comparer.Compare([Buy("A", April, 1.00m), Buy("B", April.AddDays(daysApart), 1.10m)]).Count);

    [Fact]
    public void PricesInDifferentUnits_AreNotCompared() =>
        Assert.Empty(_comparer.Compare([Buy("A", April, 3m), Buy("B", April, 0.60m) with { Product = Coffee with { Unit = QuantityUnit.Kilogram } }]));

    [Fact]
    public void AStoreWithAPriceMoreThanTwiceAsHigh_IsNotCompared()
    {
        StorePurchase[] purchases = [Buy("Lidl", April, 0.50m), Buy("Fantastico", April, 1.99m), Buy("Billa", April, 1.00m)];

        var lidl = _comparer.Compare(purchases).Single(s => s.Store == "Lidl");

        Assert.Equal((0.50m, 1.00m), (lidl.Paid, lidl.Elsewhere)); // only Billa
    }
}
