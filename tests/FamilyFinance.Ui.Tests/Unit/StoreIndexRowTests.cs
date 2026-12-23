using FamilyFinance.Application.Receipts;
using FamilyFinance.Ui.ViewModels.Pages;

namespace FamilyFinance.Ui.Tests.Unit;

public sealed class StoreIndexRowTests
{
    private static StoreIndexRow Row(decimal index, int purchases, bool hasEnoughData) =>
        new(new MerchantPriceIndex("Billa", index, 5, purchases, hasEnoughData), 10m, _ => { });

    [Fact]
    public void AStoreWithEnoughData_ShowsItsPercent()
    {
        var row = Row(92m, 12, hasEnoughData: true);

        Assert.Equal(("−8,0 %", true, false, 96d), (row.Index, row.IsCheaper, row.IsDearer, row.Bar));
        Assert.Equal("5 общи продукта · 12 покупки", row.Detail);
    }

    [Fact]
    public void AStoreWithLittleData_SaysSo_InsteadOfAPercent()
    {
        var row = Row(92m, 6, hasEnoughData: false);

        Assert.Equal(("-", false, false, 0d), (row.Index, row.IsCheaper, row.IsDearer, row.Bar));
        Assert.StartsWith("малко данни", row.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void AStoreAsDearAsTheOthers_IsNeitherCheaperNorDearer()
    {
        var row = Row(100m, 12, hasEnoughData: true);

        Assert.Equal(("0 %", false, false), (row.Index, row.IsCheaper, row.IsDearer));
    }
}
