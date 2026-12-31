using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Receipts;

namespace FamilyFinance.Domain.Tests;

public sealed class ReceiptDiscountsTests
{
    private static readonly Guid Coffee = Guid.NewGuid();
    private static readonly Guid Bread = Guid.NewGuid();
    private static readonly Guid Discount = Guid.NewGuid();

    private static List<(string Line, decimal Amount)> Discounts(params (Guid Product, string Name, decimal Quantity, decimal Price, decimal Total)[] lines)
    {
        var receipt = new Receipt(Guid.NewGuid(), "Shop", DateTimeOffset.UnixEpoch, Money.Eur(100m), Ownership.Shared);
        foreach (var (product, name, quantity, price, total) in lines)
        {
            receipt.AddLine(name, quantity, QuantityUnit.Piece, Money.Eur(price), Money.Eur(total), product);
        }

        return [.. receipt.Discounts().Select(d => (d.Line.RawName, d.Amount))];
    }

    [Fact]
    public void ALineCheaperThanItsPrice_IsDiscounted() =>
        Assert.Equal([("broccoli", 0.66m)], Discounts((Coffee, "broccoli", 2m, 2.55m, 4.44m), (Bread, "bread", 1m, 2m, 2m)));

    [Fact]
    public void ACentOfRounding_IsNoDiscount() =>
        Assert.Empty(Discounts((Coffee, "weighed", 0.672m, 3.99m, 2.67m)));

    [Fact]
    public void ADiscountOnItsOwnLine_AddsToTheProductAbove() =>
        Assert.Equal([("coffee", 4m)], Discounts((Coffee, "coffee", 1m, 10m, 9m), (Discount, "off", 1m, -3m, -3m)));

    [Fact]
    public void ADiscountBiggerThanTheLineAbove_IsForTheWholeReceipt() =>
        Assert.Equal([("off", 5m)], Discounts((Coffee, "coffee", 1m, 10m, 10m), (Bread, "bread", 1m, 2m, 2m), (Discount, "off", 1m, 5m, -5m)));

    [Fact]
    public void AReturnedProduct_IsNoDiscount() =>
        Assert.Empty(Discounts((Coffee, "coffee", 1m, 10m, 8m), (Bread, "bread", 1m, 2m, 2m), (Coffee, "coffee", 1m, -8m, -8m)));

    [Fact]
    public void AProductMadeFree_IsDiscountedByItsWholePrice() =>
        Assert.Equal([("coffee", 10m)], Discounts((Coffee, "coffee", 1m, 10m, 10m), (Discount, "off", 1m, -10m, -10m)));
}
