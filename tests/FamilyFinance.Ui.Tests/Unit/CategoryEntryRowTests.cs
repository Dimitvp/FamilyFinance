using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Ui.ViewModels.Pages;

namespace FamilyFinance.Ui.Tests.Unit;

/// <summary>A record in an opened category of „Статистика“ says when it is only a part of a payment. Invented data only.</summary>
public sealed class CategoryEntryRowTests
{
    [Fact]
    public void AWholePayment_SaysNothingAboutParts()
    {
        var row = new CategoryEntryRow(Item(100m, null));

        Assert.Equal(("Карта", string.Empty, string.Empty), (row.Detail, row.WholeAmount, row.Rest));
    }

    [Fact]
    public void APartByReceipt_ShowsTheWhole_AndEveryPlaceTheRestIsIn()
    {
        var row = new CategoryEntryRow(Item(60m, new PaymentPart(100m, true, [new("Обувки", "Дете", 30m), new("Спорт", null, 10m)])));

        Assert.Equal("60,00 €", row.Amount);
        Assert.Equal("от 100,00 €", row.WholeAmount);
        Assert.Equal("Останалото: 30,00 € в Дете → Обувки, 10,00 € в Спорт", row.Rest);
        Assert.Equal("Карта · разделено по бележката", row.Detail);
    }

    [Fact]
    public void APartSplitByHand_DoesNotMentionAReceipt()
    {
        var row = new CategoryEntryRow(Item(60m, new PaymentPart(100m, false, [new("Спорт", null, 40m)])));

        Assert.Equal("Карта · разделено плащане", row.Detail);
        Assert.Equal("Останалото: 40,00 € в Спорт", row.Rest);
    }

    [Fact]
    public void AWholePaymentMovedByItsReceipt_SaysWhichCategoryItIsMissingFrom()
    {
        var row = new CategoryEntryRow(Item(100m, new PaymentPart(100m, true, [])));

        Assert.Equal("Карта · по бележката, вместо в Разни", row.Detail);
        Assert.Equal((string.Empty, string.Empty), (row.WholeAmount, row.Rest));
    }

    private static TransactionListItem Item(decimal counted, PaymentPart? part) =>
        new(Guid.NewGuid(), new DateTimeOffset(2026, 11, 7, 16, 55, 0, TimeSpan.Zero), TransactionKind.Expense, "Разни", null, "Онлайн магазин",
            "Карта", null, counted, "EUR", counted, true, CategoryLook.Auto, false)
        {
            Part = part,
        };
}
