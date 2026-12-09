using System.Globalization;
using System.Text.RegularExpressions;

namespace FamilyFinance.Application.Import.Statements;

/// <summary>
/// Revolut's "consolidated statement" (Excel): summaries first, then per account a "Transaction statement" table with
/// the columns Date, Description, Category, Money in/out, Balance, Tax withheld, Other taxes, Fees. Amounts are text
/// like "-€6.50"; each table follows a title "Personal Account (EUR)" and ends at "Total" or "---------".
/// Columns are found by name, so a reordered export still reads.
/// </summary>
public static partial class RevolutStatement
{
    /// <summary>Revolut's Excel statement: an account title like "Personal Account (EUR)" and a "Money in/out" column.</summary>
    public static bool Matches(IReadOnlyList<IReadOnlyList<string>> sheet) =>
        sheet.Any(r => r.Any(c => c.Trim().Equals("Money in/out", StringComparison.OrdinalIgnoreCase)))
        && sheet.Any(r => r.Count(c => c.Length > 0) == 1 && Title().IsMatch(r[0].Trim()));

    public static IReadOnlyList<StatementRow> Parse(IReadOnlyList<IReadOnlyList<string>> sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        var rows = new List<StatementRow>();
        string? product = null;
        var currency = "EUR";
        Columns? columns = null;
        for (var i = 0; i < sheet.Count; i++)
        {
            var cells = sheet[i];
            var first = cells.Count > 0 ? cells[0].Trim() : string.Empty;
            if (cells.Count(c => c.Length > 0) == 1 && Title().Match(first) is { Success: true } title)
            {
                product = first;
                currency = title.Groups["c"].Value.ToUpperInvariant();
                columns = null;
                continue;
            }

            if (first.Equals("Date", StringComparison.OrdinalIgnoreCase))
            {
                columns = Columns.From(cells);
                continue;
            }

            if (columns is not { } c || product is null || first.Length == 0)
            {
                continue;
            }

            if (first.StartsWith("---", StringComparison.Ordinal) || first.Equals("Total", StringComparison.OrdinalIgnoreCase))
            {
                columns = null;
                continue;
            }

            if (!DateOnly.TryParseExact(first, ["MMM d, yyyy", "d MMM yyyy", "yyyy-MM-dd"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                || Amount(Cell(cells, c.Amount)) is not { } amount)
            {
                continue;
            }

            rows.Add(new StatementRow(product, currency, i + 1, date, Cell(cells, c.Description).Trim(), Cell(cells, c.Category).Trim(), amount,
                Amount(Cell(cells, c.Fees)) ?? 0m));
        }

        return rows;
    }

    /// <summary>"-€1,234.50" → -1234.50; also "€20.00", "-RON 12.00", "12.00".</summary>
    public static decimal? Amount(string text)
    {
        var negative = text.Contains('-', StringComparison.Ordinal);
        var digits = NotNumber().Replace(text, string.Empty);
        return decimal.TryParse(digits, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            ? negative ? -value : value
            : null;
    }

    private static string Cell(IReadOnlyList<string> cells, int index) => index >= 0 && index < cells.Count ? cells[index] : string.Empty;

    private sealed record Columns(int Description, int Category, int Amount, int Fees)
    {
        public static Columns? From(IReadOnlyList<string> header)
        {
            int Find(string name) => header.ToList().FindIndex(h => h.Trim().Equals(name, StringComparison.OrdinalIgnoreCase));
            var amount = Find("Money in/out");
            return amount < 0 ? null : new Columns(Find("Description"), Find("Category"), amount, Find("Fees"));
        }
    }

    [GeneratedRegex(@"^(?<name>.+?)\s*\((?<c>[A-Za-z]{3})\)$")]
    private static partial Regex Title();

    [GeneratedRegex(@"[^0-9.]")]
    private static partial Regex NotNumber();
}
