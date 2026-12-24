using FamilyFinance.Application.Receipts;

namespace FamilyFinance.Application.Tests;

/// <summary>What the search box of „Бележки“ finds. Invented stores and products.</summary>
public sealed class ReceiptSearchTests
{
    private static readonly SearchableReceipt Receipt = new("Ябълка", "ЯБЪЛКА ЕООД Пловдив", 12.50m,
    [
        new SearchableLine("ПР.МЛЯКО 3,6%", "Прясно мляко"),
        new SearchableLine("СИРЕНЕ КРАВЕ", "Краве сирене"),
        new SearchableLine("КОЛА 500 МЛ", null),
    ]);

    private static IReadOnlyList<string>? Match(string text) => new ReceiptSearch(text).Match(Receipt);

    [Theory]
    [InlineData("ябълка")]
    [InlineData("пловдив")] // only in the receipt's own text
    [InlineData("yabalka")] // the store in the other alphabet
    [InlineData("12,50")]
    [InlineData(">10")]
    [InlineData("ябълка 10-20")]
    public void ByStoreOrTotal_FindsTheReceipt_AndNamesNoProducts(string text) => Assert.Equal([], Match(text));

    [Theory]
    [InlineData("мляко", "Прясно мляко")]
    [InlineData("прясно ябълка", "Прясно мляко")] // the store and a product together
    [InlineData("yabalka мляко", "Прясно мляко")]
    [InlineData("3,6%", "ПР.МЛЯКО 3,6%")] // only the printed name has it
    [InlineData("кола 500", "КОЛА 500 МЛ")] // the number is part of the name, not a total
    [InlineData("сирене >10", "Краве сирене")]
    public void ByProduct_FindsTheReceipt_AndNamesTheProduct(string text, string product) => Assert.Equal([product], Match(text));

    [Theory]
    [InlineData("круша")]
    [InlineData("прясно сирене")] // the words are of two different products
    [InlineData("99")]
    [InlineData("мляко >50")]
    public void AnythingElse_IsNotFound(string text) => Assert.Null(Match(text));
}
