using System.Globalization;

namespace FamilyFinance.Application.Import.Statements;

/// <summary>Numbers and dates as banks write them: "1 234,56", "-1,234.56", "(12.00)", "12,50 лв.", "28.11.2026 14:05".</summary>
public static class CellValues
{
    /// <summary>The date formats tried, most usual in Bulgaria first; day before month when both would fit.</summary>
    public static readonly IReadOnlyList<string> DateFormats =
    [
        "dd.MM.yyyy", "d.M.yyyy", "dd.MM.yyyy HH:mm", "dd.MM.yyyy HH:mm:ss", "d.M.yyyy H:mm", "d.M.yyyy H:mm:ss", "dd.MM.yy",
        "yyyy-MM-dd", "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss", "yyyy/MM/dd",
        "dd/MM/yyyy", "d/M/yyyy", "dd/MM/yyyy HH:mm", "dd-MM-yyyy", "MM/dd/yyyy", "M/d/yyyy", "M/d/yyyy h:mm:ss tt",
        "MMM d, yyyy", "d MMM yyyy",
    ];

    public static DateOnly? Date(string text, string format)
    {
        var value = (text ?? string.Empty).Trim();
        return DateTime.TryParseExact(value, format, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var date)
            ? DateOnly.FromDateTime(date)
            : null;
    }

    /// <summary>The first format that reads every non-empty sample, or null.</summary>
    public static string? DateFormatOf(IEnumerable<string> samples)
    {
        var values = samples.Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
        return values.Count == 0 ? null : DateFormats.FirstOrDefault(f => values.All(v => Date(v, f) is not null));
    }

    /// <summary>
    /// The format that reads the most of the samples, if it reads at least two thirds of them — a bank's table has
    /// title, total and footer lines among its dates.
    /// </summary>
    public static string? DateFormatOfMost(IEnumerable<string> samples)
    {
        var values = samples.Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
        return DateFormats
            .Select(f => (Format: f, Read: values.Count(v => Date(v, f) is not null)))
            .Where(x => x.Read > 0 && x.Read * 3 >= values.Count * 2)
            .OrderByDescending(x => x.Read)
            .Select(x => x.Format)
            .FirstOrDefault();
    }

    /// <summary>
    /// A number with either decimal separator. With both "." and ",", the last one is the decimal point; a lone ","
    /// with up to two digits after it is a decimal comma. Currency signs, letters and spaces are ignored; "-" anywhere
    /// or parentheses make it negative.
    /// </summary>
    public static decimal? Number(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var negative = text.Contains('-', StringComparison.Ordinal) || text.Contains('−', StringComparison.Ordinal)
            || (text.TrimStart().StartsWith('(') && text.TrimEnd().EndsWith(')'));
        // Separators count only between digits ("12,50 лв." → "12,50"; the abbreviation's dot is not a separator).
        var kept = text.Where(c => char.IsAsciiDigit(c) || c is '.' or ',' or ' ' or '\u00A0').ToArray();
        var digits = new string(kept.Where((c, i) => char.IsAsciiDigit(c)
            || (c is '.' or ',' && i > 0 && char.IsAsciiDigit(kept[i - 1]) && i + 1 < kept.Length && char.IsAsciiDigit(kept[i + 1]))).ToArray());
        if (!digits.Any(char.IsAsciiDigit))
        {
            return null;
        }

        var lastDot = digits.LastIndexOf('.');
        var lastComma = digits.LastIndexOf(',');
        string normalized;
        if (lastDot >= 0 && lastComma >= 0)
        {
            var decimalSeparator = lastDot > lastComma ? '.' : ',';
            var thousands = decimalSeparator == '.' ? ',' : '.';
            normalized = digits.Replace(thousands.ToString(), string.Empty, StringComparison.Ordinal).Replace(',', '.');
        }
        else if (lastComma >= 0)
        {
            var single = digits.IndexOf(',') == lastComma;
            normalized = single && digits.Length - lastComma - 1 <= 2 ? digits.Replace(',', '.') : digits.Replace(",", string.Empty, StringComparison.Ordinal);
        }
        else
        {
            normalized = digits.IndexOf('.') == lastDot ? digits : digits.Replace(".", string.Empty, StringComparison.Ordinal);
        }

        return decimal.TryParse(normalized, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            ? negative ? -value : value
            : null;
    }
}
