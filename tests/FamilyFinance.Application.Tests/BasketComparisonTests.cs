using FamilyFinance.Application.ShopPrices;
using FamilyFinance.Domain.Receipts;

namespace FamilyFinance.Application.Tests;

public sealed class BasketComparisonTests
{
    private static BasketItem Item(string name, params (string Chain, decimal Price)[] prices) =>
        new(name, new CheapestToday(Guid.NewGuid(), name, QuantityUnit.Piece, null, null,
            [.. prices.Select(p => new ChainPrice(p.Chain, p.Chain + " 1", name, p.Price, p.Price, p.Price, false, true, 1))]));

    [Fact]
    public void TheChainWithTheWholeList_ComesBeforeACheaperOneMissingSomething()
    {
        var result = BasketComparer.Compare(
        [
            Item("Мляко", ("Лидл", 1.39m), ("Билла", 1.59m)),
            Item("Хляб", ("Лидл", 1.19m), ("Билла", 1.29m)),
            Item("Кафе", ("Билла", 4.99m)),
        ]);

        Assert.Equal(["Билла", "Лидл"], result.Chains.Select(c => c.Chain));
        Assert.Equal((7.87m, 3), (result.Chains[0].Total, result.Chains[0].Covered));
        Assert.Equal(["Кафе"], result.Chains[1].Missing);
        Assert.Equal(7.57m, result.CheapestMix); // 1,39 + 1,19 + 4,99
    }

    [Fact]
    public void LinesWithoutPrices_AreListedApart()
    {
        var result = BasketComparer.Compare([Item("Мляко", ("Лидл", 1.39m)), new BasketItem("Подарък", null)]);

        Assert.Equal(["Подарък"], result.Unpriced);
        Assert.Equal(1, result.Priced);
    }

    [Fact]
    public void AnotherStoreOfTheSameChain_CountsAtItsLowestPrice()
    {
        var item = new BasketItem("Мляко", new CheapestToday(Guid.NewGuid(), "Мляко", QuantityUnit.Piece, null, null,
        [
            new ChainPrice("Лидл", "Лидл 1", "Мляко", 1.49m, 1.49m, 1.49m, false, true, 1),
            new ChainPrice("Лидл", "Лидл 2", "Мляко", 1.29m, 1.29m, 1.29m, true, true, 1),
        ]));

        Assert.Equal(1.29m, BasketComparer.Compare([item]).Chains.Single().Total);
    }
}
