using FamilyFinance.Application.Reports;

namespace FamilyFinance.Application.Tests.Reports;

public sealed class ReceiptAllocatorTests
{
    private static readonly Guid Food = Guid.NewGuid();
    private static readonly Guid Drinks = Guid.NewGuid();

    [Fact]
    public void NoLineCountsElsewhere_OnePartInTheOwnCategory()
    {
        var parts = ReceiptAllocator.Allocate(10m, Food, [new(6m, null), new(4m, Food)]);

        Assert.Equal([new AllocatedPart(Food, 10m, false)], parts);
    }

    [Fact]
    public void ADiscountOnTheReceipt_IsSpreadByShare_AndThePartsAddUpToThePayment()
    {
        // Lines 6 + 4 = 10, but 9 was paid (a 10 % discount at the till): drinks get 40 % of 9.
        var parts = ReceiptAllocator.Allocate(9m, Food, [new(6m, null), new(4m, Drinks)]);

        Assert.Equal([new AllocatedPart(Food, 5.40m, false), new AllocatedPart(Drinks, 3.60m, true)], parts);
        Assert.Equal(9m, parts.Sum(p => p.Amount));
    }

    [Fact]
    public void EveryLineElsewhere_NothingIsLeftInTheOwnCategory()
    {
        var parts = ReceiptAllocator.Allocate(3.33m, Food, [new(1m, Drinks), new(2m, Drinks)]);

        Assert.Equal([new AllocatedPart(Drinks, 3.33m, true)], parts);
    }

    [Fact]
    public void AReceiptWithNoPositiveTotal_IsLeftAlone()
    {
        var parts = ReceiptAllocator.Allocate(5m, Food, [new(2m, Drinks), new(-2m, null)]);

        Assert.Equal([new AllocatedPart(Food, 5m, false)], parts);
    }
}
