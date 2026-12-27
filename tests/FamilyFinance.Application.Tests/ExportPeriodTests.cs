using FamilyFinance.Application.Export;

namespace FamilyFinance.Application.Tests;

/// <summary>The periods offered for a download and how they are named in the file.</summary>
public sealed class ExportPeriodTests
{
    [Fact]
    public void Months_AreWhole_AndEndWithTheGivenOne()
    {
        Assert.Equal(new ExportPeriod(new DateOnly(2028, 2, 1), new DateOnly(2028, 2, 29)), ExportPeriod.Months(new DateOnly(2028, 2, 15)));
        Assert.Equal(new ExportPeriod(new DateOnly(2025, 9, 1), new DateOnly(2026, 2, 28)), ExportPeriod.Months(new DateOnly(2026, 2, 1), 6));
    }

    [Fact]
    public void Year_HoldsBothItsFirstAndLastDay()
    {
        var year = ExportPeriod.Year(2026);

        Assert.True(year.Contains(new DateOnly(2026, 1, 1)));
        Assert.True(year.Contains(new DateOnly(2026, 12, 31)));
        Assert.False(year.Contains(new DateOnly(2025, 12, 31)));
        Assert.False(year.Contains(new DateOnly(2027, 1, 1)));
    }

    [Theory]
    [InlineData(null, null, "за целия период")]
    [InlineData("2026-04-01", "2026-04-30", "2026-04")]
    [InlineData("2026-01-01", "2026-12-31", "2026")]
    [InlineData("2026-04-01", "2026-09-30", "2026-04-01 до 2026-09-30")]
    [InlineData("2026-04-02", "2026-04-30", "2026-04-02 до 2026-04-30")]
    [InlineData("2026-04-01", null, "от 2026-04-01")]
    [InlineData(null, "2026-04-30", "до 2026-04-30")]
    public void FileNamePart_IsAsShortAsThePeriodAllows(string? from, string? to, string expected) =>
        Assert.Equal(expected, new ExportPeriod(Day(from), Day(to)).FileNamePart);

    [Fact]
    public void IsReversed_OnlyWhenTheEndIsBeforeTheStart()
    {
        var day = new DateOnly(2026, 4, 1);

        Assert.True(new ExportPeriod(day, day.AddDays(-1)).IsReversed);
        Assert.False(new ExportPeriod(day, day).IsReversed);
        Assert.False(ExportPeriod.All.IsReversed);
    }

    private static DateOnly? Day(string? text) => text is null ? null : DateOnly.ParseExact(text, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
}
