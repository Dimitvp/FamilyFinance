using FamilyFinance.Domain.BankFiles;

namespace FamilyFinance.Application.Import.Statements;

/// <summary>
/// Any bank's table read with the columns the user chose (an <see cref="ImportProfile"/>). Rows without a date or an
/// amount (totals, blank lines, the bank's footer) are skipped.
/// </summary>
public sealed class MappedStatementFormat(string name, string signature, ColumnMapping mapping) : IStatementFormat
{
    public MappedStatementFormat(ImportProfile profile)
        : this(profile?.Name ?? throw new ArgumentNullException(nameof(profile)), profile.Signature, profile.Mapping)
    {
    }

    public string Name { get; } = name;

    public string ReferencePrefix => StatementImportService.MappedPrefix;

    public ColumnMapping Mapping { get; } = mapping;

    /// <summary>The header the format recognises (see <see cref="SignatureOf"/>).</summary>
    public string Signature { get; } = signature;

    /// <summary>The header is found by its cells, so a file with a few extra lines above it still matches.</summary>
    public bool Matches(IReadOnlyList<IReadOnlyList<string>> table) => HeaderIndex(table) is not null;

    public IReadOnlyList<StatementRow> Read(IReadOnlyList<IReadOnlyList<string>> table)
    {
        ArgumentNullException.ThrowIfNull(table);
        var header = HeaderIndex(table) ?? Mapping.HeaderRow;
        var rows = new List<StatementRow>();
        for (var i = header + 1; i < table.Count; i++)
        {
            var cells = table[i];
            if (CellValues.Date(Cell(cells, Mapping.Date), Mapping.DateFormat) is not { } date || AmountOf(cells) is not { } amount)
            {
                continue;
            }

            var currency = (Mapping.Currency is { } c ? Cell(cells, c) : string.Empty).Trim().ToUpperInvariant();
            if (currency.Length != 3)
            {
                currency = Mapping.FixedCurrency.Trim().ToUpperInvariant();
            }

            var description = string.Join(" · ", Mapping.Description.Select(d => Cell(cells, d).Trim()).Where(d => d.Length > 0));
            rows.Add(new StatementRow($"{Name} ({currency})", currency, i + 1, date, description, string.Empty, amount, 0m));
        }

        return rows;
    }

    /// <summary>The header in lower case, cells joined by "|": how a profile recognises its files.</summary>
    public static string SignatureOf(IReadOnlyList<string> header) =>
        string.Join('|', (header ?? []).Select(c => c.Trim().ToLowerInvariant()).Where(c => c.Length > 0));

    private int? HeaderIndex(IReadOnlyList<IReadOnlyList<string>> table)
    {
        for (var i = 0; i < Math.Min(table.Count, 40); i++)
        {
            if (SignatureOf(table[i]) == Signature)
            {
                return i;
            }
        }

        return null;
    }

    private decimal? AmountOf(IReadOnlyList<string> cells)
    {
        if (Mapping.Amount is { } a)
        {
            return CellValues.Number(Cell(cells, a)) is { } signed and not 0m ? signed : null;
        }

        var moneyIn = CellValues.Number(Cell(cells, Mapping.MoneyIn!.Value)) ?? 0m;
        var moneyOut = CellValues.Number(Cell(cells, Mapping.MoneyOut!.Value)) ?? 0m;
        var amount = Math.Abs(moneyIn) - Math.Abs(moneyOut);
        return amount == 0m ? null : amount;
    }

    private static string Cell(IReadOnlyList<string> cells, int index) => index >= 0 && index < cells.Count ? cells[index] : string.Empty;
}
