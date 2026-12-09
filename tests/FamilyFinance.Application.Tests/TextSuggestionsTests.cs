using FamilyFinance.Application.Text;

namespace FamilyFinance.Application.Tests;

public sealed class TextSuggestionsTests
{
    private static readonly string[] Products = ["Прясно мляко 1 л", "Мляко Верея 3 % 1 л", "Кисело мляко", "Хляб", "Млечен шоколад"];

    [Fact]
    public void Match_PutsNamesStartingWithTheTextFirst_ThenWordsStartingWithIt()
    {
        var found = TextSuggestions.Match(Products, "мля");

        Assert.Equal(["Мляко Верея 3 % 1 л", "Кисело мляко", "Прясно мляко 1 л"], found);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Match_OffersNothing_BeforeAnythingIsTyped(string? typed) =>
        Assert.Empty(TextSuggestions.Match(Products, typed));

    [Fact]
    public void Match_LeavesOutTheNameAlreadyTyped() =>
        Assert.Empty(TextSuggestions.Match(Products, "хляб"));
}
