using System.Globalization;
using ClosedXML.Excel;
using FamilyFinance.Application.Import;

namespace FamilyFinance.Infrastructure.Import;

/// <summary>
/// Reads the Excel export of Money Manager (Realbyte). Columns are located by header name, so a
/// reordered export still works. The export has two "Account" columns: the first is the account
/// name, the second the amount in the account's currency. The amount in Money Manager's main currency is in the
/// column named by that currency's code ("EUR", "BGN"), right after "Income/Expense".
/// </summary>
public sealed class ClosedXmlMoneyManagerReader : IMoneyManagerExportReader
{
    public IReadOnlyList<MoneyManagerRow> Read(Stream exportFile)
    {
        ArgumentNullException.ThrowIfNull(exportFile);
        using var workbook = new XLWorkbook(exportFile);
        var sheet = workbook.Worksheets.First();
        var columns = MapColumns(sheet.Row(1));

        var rows = new List<MoneyManagerRow>();
        foreach (var row in sheet.RowsUsed().Skip(1))
        {
            rows.Add(new MoneyManagerRow(
                row.RowNumber(),
                row.Cell(columns.Date).GetDateTime(),
                Text(row, columns.Account) ?? throw new FormatException($"Row {row.RowNumber()}: missing account."),
                Text(row, columns.Category) ?? string.Empty,
                Text(row, columns.Subcategory),
                Text(row, columns.Note),
                Text(row, columns.Description),
                ParseType(Text(row, columns.Type), row.RowNumber()),
                Number(row, columns.MainCurrency),
                Number(row, columns.Amount),
                Text(row, columns.Currency) ?? columns.MainCurrencyCode,
                Number(row, columns.AmountInAccountCurrency)));
        }

        return rows;
    }

    private static Columns MapColumns(IXLRow header)
    {
        var byName = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        foreach (var cell in header.CellsUsed())
        {
            var name = cell.GetString().Trim();
            if (!byName.TryGetValue(name, out var list))
            {
                byName[name] = list = [];
            }

            list.Add(cell.Address.ColumnNumber);
        }

        int Required(string name, int occurrence = 0) =>
            byName.TryGetValue(name, out var list) && list.Count > occurrence
                ? list[occurrence]
                : throw new FormatException($"Money Manager export is missing column '{name}'.");

        var type = Required("Income/Expense");
        var (mainCurrency, mainCurrencyCode) = byName
            .Where(c => c.Key.Length == 3 && c.Key.All(char.IsAsciiLetterUpper))
            .Select(c => (Column: c.Value[0], Code: c.Key))
            .OrderBy(c => Math.Abs(c.Column - (type + 1)))
            .FirstOrDefault();
        if (mainCurrencyCode is null)
        {
            throw new FormatException("Money Manager export is missing the main-currency column (e.g. 'EUR').");
        }

        return new Columns(
            Required("Date"),
            Required("Account"),
            Required("Category"),
            Required("Subcategory"),
            Required("Note"),
            Required("Description"),
            type,
            mainCurrency,
            mainCurrencyCode,
            Required("Amount"),
            Required("Currency"),
            Required("Account", occurrence: 1));
    }

    private static MoneyManagerRowType ParseType(string? value, int rowNumber) => value switch
    {
        "Expense" => MoneyManagerRowType.Expense,
        "Income" => MoneyManagerRowType.Income,
        "Transfer-Out" => MoneyManagerRowType.TransferOut,
        _ => throw new FormatException($"Row {rowNumber}: unknown type '{value}'."),
    };

    private static string? Text(IXLRow row, int column)
    {
        var value = row.Cell(column).GetString().Trim();
        return value.Length == 0 ? null : value;
    }

    private static decimal Number(IXLRow row, int column)
    {
        var cell = row.Cell(column);
        if (cell.IsEmpty())
        {
            return 0m;
        }

        return cell.DataType == XLDataType.Number
            ? (decimal)cell.GetDouble()
            : decimal.Parse(cell.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture);
    }

    private sealed record Columns(
        int Date,
        int Account,
        int Category,
        int Subcategory,
        int Note,
        int Description,
        int Type,
        int MainCurrency,
        string MainCurrencyCode,
        int Amount,
        int Currency,
        int AmountInAccountCurrency);
}
