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
        Assert.Equal(0.3933m, Price(water, Line(6m, QuantityUnit.Piece, 3.54m)));
    }

    [Fact]
    public void WeighedLine_IsPricedPerKilogram_AfterDiscount()
    {
        var carrots = Product.ForLine(Guid.NewGuid(), "Моркови", "зеленчуци", QuantityUnit.Kilogram);

        Assert.Equal(QuantityUnit.Kilogram, carrots.ComparableUnit);
        Assert.Equal(1.25m, Price(carrots, Line(0.4m, QuantityUnit.Kilogram, 0.50m)));
    }

    [Fact]
    public void ProductWithoutSize_IsPricedPerPiece() =>
        Assert.Equal(0.49m, Price(Product.ForLine(Guid.NewGuid(), "Кроасан", "хляб", QuantityUnit.Piece), Line(2m, QuantityUnit.Piece, 0.98m)));

    [Theory]
    [InlineData("Краставици", QuantityUnit.Kilogram, QuantityUnit.Piece, 2, 1.20, 0.60, QuantityUnit.Piece)] // weighed goods bought by the piece
    [InlineData("Лимон", QuantityUnit.Piece, QuantityUnit.Kilogram, 0.5, 1.50, 3.00, QuantityUnit.Kilogram)] // and the other way round
    [InlineData("Захар 1 кг", QuantityUnit.Piece, QuantityUnit.Piece, 2, 2.40, 1.20, QuantityUnit.Kilogram)] // a 1 kg pack is per kg
    [InlineData("Наливна бира 0.5 л", QuantityUnit.Litre, QuantityUnit.Litre, 1, 4.00, 4.00, QuantityUnit.Litre)] // already in litres, not divided again
    public void PriceIsInTheUnitOfTheLine(string name, QuantityUnit firstUnit, QuantityUnit unit, decimal quantity, decimal total, decimal price, QuantityUnit priceUnit)
    {
        var product = Product.ForLine(Guid.NewGuid(), name, "храна", firstUnit);

        Assert.Equal(new ComparablePrice(price, priceUnit), product.PriceOf(Line(quantity, unit, total), total));
    }

    [Theory]
    [InlineData(QuantityUnit.Piece)] // as imported
    [InlineData(QuantityUnit.Litre)] // as read from a photo
    public void Fuel_IsPricedPerLitre(QuantityUnit unit)
    {
        var petrol = new Product(Guid.NewGuid(), "Бензин 95", "гориво", QuantityUnit.Piece);

        Assert.True(petrol.IsFuel);
        Assert.Equal(new ComparablePrice(1.50m, QuantityUnit.Litre), petrol.PriceOf(Line(40m, unit, 60m), 60m));
    }

    private static decimal Price(Product product, ReceiptLine line) => product.PriceOf(line, line.LineTotal.Amount).Amount;
}
