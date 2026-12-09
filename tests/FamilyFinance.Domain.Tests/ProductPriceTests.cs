using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Receipts;

namespace FamilyFinance.Domain.Tests;

public sealed class ProductPriceTests
{
    [Theory]
    [InlineData("Минерална вода Девин 1.5 л", QuantityUnit.Litre, 1.5)]
    [InlineData("Сметана President 35.1% 500 мл", QuantityUnit.Litre, 0.5)]
    [InlineData("Сирене Шопско 120 гр", QuantityUnit.Kilogram, 0.12)]
    [InlineData("Ягоди 500 г", QuantityUnit.Kilogram, 0.5)]
    [InlineData("Храна за куче 10 кг", QuantityUnit.Kilogram, 10)]
    [InlineData("Бира 6×0,5 л", QuantityUnit.Litre, 0.5)]
    [InlineData("Яйца L 10 бр", QuantityUnit.Piece, 1)]
    [InlineData("Сметана 35.1%", QuantityUnit.Piece, 1)]
    [InlineData("Кроасан с масло", QuantityUnit.Piece, 1)]
    public void Size_IsReadFromTheName(string name, QuantityUnit unit, decimal amount) =>
        Assert.Equal(new ProductSize(unit, amount), ProductSize.Parse(name));

    private static ReceiptLine Line(decimal qty, QuantityUnit unit, decimal total)
    {
        var receipt = new Receipt(Guid.NewGuid(), "Shop", DateTimeOffset.UnixEpoch, Money.Eur(100m), Ownership.Shared);
        return receipt.AddLine("x", qty, unit, Money.Eur(total / qty), Money.Eur(total));
    }

    [Fact]
    public void PackagedProduct_IsPricedPerLitre()
    {
        var water = Product.ForLine(Guid.NewGuid(), "Вода Девин 1.5 л", "напитки", QuantityUnit.Piece);

        // 6 bottles for 3.54 → 0.59 each → 0.3933 per litre.
        Assert.Equal(0.3933m, water.PricePerUnit(Line(6m, QuantityUnit.Piece, 3.54m)));
    }

    [Fact]
    public void WeighedLine_IsPricedPerKilogram_AfterDiscount()
    {
        var carrots = Product.ForLine(Guid.NewGuid(), "Моркови", "зеленчуци", QuantityUnit.Kilogram);

        Assert.Equal(QuantityUnit.Kilogram, carrots.ComparableUnit);
        Assert.Equal(1.25m, carrots.PricePerUnit(Line(0.4m, QuantityUnit.Kilogram, 0.50m)));
    }

    [Fact]
    public void ProductWithoutSize_IsPricedPerPiece() =>
        Assert.Equal(0.49m, Product.ForLine(Guid.NewGuid(), "Кроасан", "хляб", QuantityUnit.Piece).PricePerUnit(Line(2m, QuantityUnit.Piece, 0.98m)));
}
