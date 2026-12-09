using FamilyFinance.Application.Search;

namespace FamilyFinance.Application.Tests;

public sealed class SearchTextParserTests
{
    [Theory]
    [InlineData("12.50", 12.50, true)]
    [InlineData("12,50", 12.50, true)]
    [InlineData("12,50", 12.51, false)]
    [InlineData("12", 12.00, true)]
    public void SingleNumber_IsAnExactAmount(string text, decimal amount, bool matches)
    {
        var (words, range) = SearchTextParser.Parse(text);

        Assert.Empty(words);
        Assert.Equal(matches, range!.Contains(amount));
    }

    [Theory]
    [InlineData(">50", 50.01, true)]
    [InlineData(">50", 50.00, false)]
    [InlineData(">=50", 50.00, true)]
    [InlineData("<20", 19.99, true)]
    [InlineData("<20", 20.00, false)]
    [InlineData("10-20", 15, true)]
    [InlineData("10..20", 20, true)]
    [InlineData("20-10", 21, false)]
    public void Comparisons_AndRanges(string text, decimal amount, bool matches) =>
        Assert.Equal(matches, SearchTextParser.Parse(text).Amount!.Contains(amount));

    [Fact]
    public void WordsAndAmount_AreSeparated()
    {
        var (words, range) = SearchTextParser.Parse("  Лидъл  кренвирши >5 ");

        Assert.Equal(["Лидъл", "кренвирши"], words);
        Assert.True(range!.Contains(6m));
    }

    [Theory]
    [InlineData("5+1")]
    [InlineData("2026-11-24")]
    [InlineData("A4")]
    public void TokensThatAreNotAmounts_StayWords(string text) =>
        Assert.Equal([text], SearchTextParser.Parse(text).Words);

    [Fact]
    public void NegativeAmounts_MatchByAbsoluteValue() =>
        Assert.True(AmountRange.Exactly(7.15m).Contains(-7.15m));

    [Theory]
    [InlineData("кафе", true)]
    [InlineData("КАФЕ лидъл", true)]
    [InlineData("cafe", true)]
    [InlineData("бира", false)]
    public void TextMatch_IgnoresCaseAndAccents(string query, bool expected) =>
        Assert.Equal(expected, TextMatch.ContainsAll(SearchTextParser.Parse(query).Words, "Кафе и кроасан", "Лидъл", "Café"));
}
