using FamilyFinance.Domain.BankFiles;

namespace FamilyFinance.Application.Import.Statements;

/// <summary>
/// A first guess of which column is what in an unknown bank table, from the header words (Bulgarian and English) and
/// from what the cells below look like. The user checks and corrects it before the first import.
/// </summary>
public static class ColumnGuess
{
    private static readonly string[] DateWords = ["дата", "date", "вальор", "booking"];
    private static readonly string[] AmountWords = ["сума", "amount", "стойност", "value"];
    private static readonly string[] InWords = ["кредит", "credit", "постъпл", "приход", "money in", "paid in", "in"];
    private static readonly string[] OutWords = ["дебит", "debit", "плащан", "разход", "money out", "paid out", "out"];
    private static readonly string[] DescriptionWords =
        ["описание", "основание", "description", "details", "наименование", "контрагент", "получател", "наредител", "merchant", "payee", "reference", "детайли"];

    private static readonly string[] CurrencyWords = ["валута", "currency", "ccy"];

    /// <summary>The first row (of the first 40) with at least three filled cells and a date in the row below it.</summary>
    public static int? HeaderRow(IReadOnlyList<IReadOnlyList<string>> table)
    {
        ArgumentNullException.ThrowIfNull(table);
        for (var i = 0; i < Math.Min(table.Count - 1, 40); i++)
        {
            if (table[i].Count(c => c.Trim().Length > 0) >= 3
                && table[i + 1].Any(c => CellValues.DateFormatOf([c]) is not null)
                && !table[i].Any(c => CellValues.DateFormatOf([c]) is not null))
            {
                return i;
            }
        }

        return null;
    }

    public static ColumnMapping? Guess(IReadOnlyList<IReadOnlyList<string>> table, string fallbackCurrency)
    {
        if (HeaderRow(table) is not { } headerRow)
        {
            return null;
        }

        var header = table[headerRow].Select(h => h.Trim().ToLowerInvariant()).ToList();
        var body = table.Skip(headerRow + 1).Take(30).ToList();
        IEnumerable<string> Column(int c) => body.Select(r => c < r.Count ? r[c] : string.Empty);
        bool Dates(int c) => CellValues.DateFormatOfMost(Column(c)) is not null;
        bool Numbers(int c)
        {
            var filled = Column(c).Where(v => v.Trim().Length > 0).ToList();
            return filled.Count > 0 && filled.Count(v => CellValues.Number(v) is not null) * 3 >= filled.Count * 2 && !Dates(c);
        }
        int? Find(string[] words, Func<int, bool> fits) =>
            words.SelectMany(w => header.Select((h, i) => (h, i)).Where(x => x.h == w || x.h.StartsWith(w + " ", StringComparison.Ordinal) || (w.Length > 3 && x.h.Contains(w, StringComparison.Ordinal))))
                .Select(x => (int?)x.i).FirstOrDefault(i => fits(i!.Value));

        var date = Find(DateWords, Dates) ?? Enumerable.Range(0, header.Count).Select(i => (int?)i).FirstOrDefault(i => Dates(i!.Value));
        if (date is null)
        {
            return null;
        }

        var amount = Find(AmountWords, Numbers);
        var moneyIn = amount is null ? Find(InWords, c => Column(c).Any(v => CellValues.Number(v) is not null)) : null;
        var moneyOut = amount is null ? Find(OutWords, c => c != moneyIn && Column(c).Any(v => CellValues.Number(v) is not null)) : null;
        var description = DescriptionWords
            .SelectMany(w => header.Select((h, i) => (h, i)).Where(x => x.h.Contains(w, StringComparison.Ordinal)).Select(x => x.i))
            .Distinct().Where(i => i != date && !Numbers(i)).Take(3).ToList();
        if (description.Count == 0)
        {
            // The widest text column.
            description = Enumerable.Range(0, header.Count).Where(i => i != date && !Numbers(i) && !Dates(i))
                .OrderByDescending(i => Column(i).Sum(v => v.Length)).Take(1).ToList();
        }

        var currency = Find(CurrencyWords, c => Column(c).Where(v => v.Trim().Length > 0).All(v => v.Trim().Length == 3));
        return new ColumnMapping(headerRow, date.Value, CellValues.DateFormatOfMost(Column(date.Value))!, description, amount, moneyIn, moneyOut, currency, fallbackCurrency);
    }
}
