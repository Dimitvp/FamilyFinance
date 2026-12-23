using FamilyFinance.Application.Receipts;
using FamilyFinance.Domain.Receipts;
using FamilyFinance.Ui.ViewModels.Dialogs;

namespace FamilyFinance.Ui.Tests;

/// <summary>The products of a receipt, their sum and the total printed on it.</summary>
public sealed class ReceiptLinesEditorTests
{
    [Fact]
    public void ANewEditor_SaysThereAreNoProductsYet()
    {
        var lines = new ReceiptLinesEditorViewModel();

        lines.Add();

        Assert.Equal("Още няма продукти.", lines.Summary);
        Assert.False(lines.TotalDiffers);
    }

    [Fact]
    public void TheSumOfTheLines_IsTheTotalsHint()
    {
        var lines = Editor(("Мляко", 2m, 1.50m), ("Хляб", 1m, 1.20m));

        Assert.Equal(4.20m, lines.LinesTotal);
        Assert.Equal("4.20", lines.TotalHint);
        Assert.StartsWith("2 продукта", lines.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void APrintedTotalOtherThanTheSum_IsPointedOut()
    {
        var lines = Editor(("Мляко", 2m, 1.50m));

        lines.Total = "3,50";

        Assert.True(lines.TotalDiffers);
    }

    [Fact]
    public void ALineTyped_UpdatesTheSum()
    {
        var lines = Editor(("Мляко", 1m, 1.50m));

        lines.Rows[0].UnitPrice = "2,00";

        Assert.Equal(2.00m, lines.LinesTotal);
    }

    [Fact]
    public void Removing_ALine_TakesItOffTheSum()
    {
        var lines = Editor(("Мляко", 1m, 1.50m), ("Хляб", 1m, 1.20m));

        lines.Rows[1].RemoveCommand.Execute(null);

        Assert.Single(lines.Rows);
        Assert.Equal(1.50m, lines.LinesTotal);
    }

    [Fact]
    public void Building_LeavesOutBlankLines_AndReadsThePrintedTotal()
    {
        var lines = Editor(("Мляко", 1m, 1.50m));
        lines.Add();
        lines.Total = "1,60";

        Assert.True(lines.TryBuild(out var built, out var total, out _));
        Assert.Equal("Мляко", Assert.Single(built).Product);
        Assert.Equal(1.60m, total);
    }

    [Fact]
    public void Building_WithATotalThatIsNotANumber_IsExplained()
    {
        var lines = Editor(("Мляко", 1m, 1.50m));
        lines.Total = "много";

        Assert.False(lines.TryBuild(out _, out _, out var problem));
        Assert.Equal("Общата сума не е число.", problem);
    }

    [Fact]
    public void Building_WithABadLine_SaysWhichProduct()
    {
        var lines = Editor(("Мляко", 1m, 1.50m));
        lines.Rows[0].UnitPrice = "x";

        Assert.False(lines.TryBuild(out _, out _, out var problem));
        Assert.Contains("„Мляко“", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void Replacing_PutsTheNewLinesInPlaceOfAll()
    {
        var lines = Editor(("Мляко", 1m, 1.50m), ("Хляб", 1m, 1.20m));

        lines.Replace([new ReceiptLineInput("Сирене", 0.4m, QuantityUnit.Kilogram, 12m, null)]);

        Assert.Equal("Сирене", Assert.Single(lines.Rows).Product);
        Assert.Equal(4.80m, lines.LinesTotal);
    }

    [Fact]
    public void ChoosingTheCurrency_ShowsTheSumInIt()
    {
        var lines = Editor(("Кафе", 2m, 11.50m));
        Assert.False(lines.IsForeign);

        lines.Choose("RON");

        Assert.True(lines.IsForeign);
        Assert.Contains("RON", lines.Currencies);
        Assert.EndsWith("23,00 RON", lines.Summary, StringComparison.Ordinal);
    }

    private static ReceiptLinesEditorViewModel Editor(params (string Product, decimal Quantity, decimal Price)[] items)
    {
        var lines = new ReceiptLinesEditorViewModel();
        lines.Replace(items.Select(i => new ReceiptLineInput(i.Product, i.Quantity, QuantityUnit.Piece, i.Price, null)));
        return lines;
    }
}
