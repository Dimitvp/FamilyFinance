using System.Globalization;

namespace FamilyFinance.Application.Export;

/// <summary>Whole days, both ends included; a null end means no limit there.</summary>
public sealed record ExportPeriod(DateOnly? From, DateOnly? To)
{
    public static ExportPeriod All { get; } = new(null, null);

    /// <summary><paramref name="count"/> whole months, the last of them the month of <paramref name="lastMonth"/>.</summary>
    public static ExportPeriod Months(DateOnly lastMonth, int count = 1)
    {
        var first = new DateOnly(lastMonth.Year, lastMonth.Month, 1);
        return new(first.AddMonths(1 - count), first.AddMonths(1).AddDays(-1));
    }

    public static ExportPeriod Year(int year) => new(new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));

    /// <summary>The end is before the start, so no day is in it.</summary>
    public bool IsReversed => From > To;

    public bool Contains(DateOnly day) => (From is null || day >= From) && (To is null || day <= To);

    /// <summary>The period in a file name, as short as it can be: „2026-04“ for a month, „2026“ for a year.</summary>
    public string FileNamePart => (From, To) switch
    {
        (null, null) => "за целия период",
        ({ } first, null) => $"от {Day(first)}",
        (null, { } last) => $"до {Day(last)}",
        ({ } first, { }) when this == Year(first.Year) => first.ToString("yyyy", CultureInfo.InvariantCulture),
        ({ } first, { }) when this == Months(first) => first.ToString("yyyy-MM", CultureInfo.InvariantCulture),
        ({ } first, { } last) => $"{Day(first)} до {Day(last)}",
    };

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
