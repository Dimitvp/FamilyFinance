using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Receipts;

namespace FamilyFinance.Domain.Tests;

public sealed class ReceiptPaidLinesTests
{
    private static readonly Guid Coffee = Guid.NewGuid();
    private static readonly Guid Bread = Guid.NewGuid();
    private static readonly Guid Discount = Guid.NewGuid();

    private static List<decimal> Paid(params (Guid Product, decimal Total)[] lines)
    {
        var receipt = new Receipt(Guid.NewGuid(), "Shop", DateTimeOffset.UnixEpoch, Money.Eur(100m), Ownership.Shared);
        foreach (var (product, total) in lines)
        {
            receipt.AddLine("x", 1m, QuantityUnit.Piece, Money.Eur(Math.Abs(total)), Money.Eur(total), product);
        }

        return [.. receipt.PaidLines().Select(l => l.Paid)];
    }

    [Fact]
    public void ADiscount_IsTakenOffTheLineAbove() =>
        Assert.Equal([7m, 2m], Paid((Coffee, 10m), (Discount, -3m), (Bread, 2m)));

    [Fact]
    public void ADiscountNamedAsItsProduct_IsTakenOffThatProduct() =>
        Assert.Equal([7m, 5m], Paid((Coffee, 10m), (Bread, 5m), (Coffee, -3m)));

    [Fact]
    public void TwoDiscountsInARow_AreBothTakenOff() =>
        Assert.Equal([6m], Paid((Coffee, 10m), (Discount, -3m), (Discount, -1m)));

    [Fact]
    public void ADiscountBiggerThanTheLineAbove_ChangesNoPrice() =>
        Assert.Equal([10m, 2m], Paid((Coffee, 10m), (Bread, 2m), (Discount, -5m)));

    [Fact]
    public void AReturnedProduct_IsLeftOut() =>
        Assert.Equal([2m], Paid((Coffee, 10m), (Bread, 2m), (Coffee, -10m)));

    [Fact]
    public void ADiscountWithNothingAbove_IsIgnored() =>
        Assert.Equal([2m], Paid((Discount, -1m), (Bread, 2m)));
}
