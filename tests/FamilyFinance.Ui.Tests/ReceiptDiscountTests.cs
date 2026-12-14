using Avalonia.Headless.XUnit;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Domain.Receipts;
using FamilyFinance.Ui.ViewModels.Dialogs;

namespace FamilyFinance.Ui.Tests;

/// <summary>Lidl and Kaufland print a discount under the product ("−0,50"): it is typed in the line, and the line costs less.</summary>
public sealed class ReceiptDiscountTests
{
    private static ReceiptLineEditRow Line(string price, string discount, string quantity = "1") =>
        new([], _ => { }) { Product = "Пуешки кренвирши", Quantity = quantity, UnitPrice = price, Discount = discount };

    [Theory]
    [InlineData("0,50")]
    [InlineData("-0,50")]
    [InlineData("−0,50")]
    public void ADiscount_WithOrWithoutItsMinus_LowersTheLine(string discount)
    {
        var line = Line("2,99", discount);

        Assert.Equal(2.49m, line.TotalValue);
        Assert.True(line.TryBuild(out var built, out _));
        Assert.Equal(2.99m, built.UnitPrice);
        Assert.Equal(2.49m, built.Total);
    }

    [Fact]
    public void TwoPieces_TheDiscountIsForTheLine()
    {
        var line = Line("1,20", "0,40", quantity: "2");

        Assert.True(line.TryBuild(out var built, out _));
        Assert.Equal(2.00m, built.Total);
    }

    [Fact]
    public void AReceiptOpenedAgain_ShowsTheDiscountItWasSavedWith()
    {
        var line = ReceiptLineEditRow.From(new ReceiptLineInput("Пуешки кренвирши", 1m, QuantityUnit.Piece, 2.99m, 2.49m), [], _ => { });

        Assert.Equal("0,50", line.Discount.Replace('.', ','));
        Assert.Equal(string.Empty, line.LineTotal);
        Assert.Equal(2.49m, line.TotalValue);
    }

    [Fact]
    public void ADiscountLargerThanThePrice_IsExplained()
    {
        Assert.False(Line("2,99", "3,50").TryBuild(out _, out var problem));
        Assert.Contains("по-голяма от цената", problem, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task TheReceiptEditor_OnAPhone_HasRoomForTheDiscount()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Phone);
        await app.OpenPageAsync("Бележки");
        await app.ClickAsync("Нова");
        await AppUnderTest.WaitForAsync(() => app.Shows("Нова бележка"), "новата бележка");
        app.Snap("phone-receipt-editor");

        Assert.Empty(Layout.Problems(app.Window));
    }
}
