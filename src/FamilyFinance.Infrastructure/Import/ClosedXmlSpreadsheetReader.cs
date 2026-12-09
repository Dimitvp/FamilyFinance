using ClosedXML.Excel;
using FamilyFinance.Application.Import.Statements;

namespace FamilyFinance.Infrastructure.Import;

/// <summary>The first sheet of an .xlsx as rows of cell text (empty cells kept, so columns stay in place).</summary>
public sealed class ClosedXmlSpreadsheetReader : ISpreadsheetReader
{
    public IReadOnlyList<IReadOnlyList<string>> ReadFirstSheet(Stream file)
    {
        ArgumentNullException.ThrowIfNull(file);
        using var workbook = new XLWorkbook(file);
        var sheet = workbook.Worksheets.First();
        var lastColumn = sheet.LastColumnUsed()?.ColumnNumber() ?? 0;
        var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 0;
        var rows = new List<IReadOnlyList<string>>(lastRow);
        for (var r = 1; r <= lastRow; r++)
        {
            var row = sheet.Row(r);
            var cells = new string[lastColumn];
            for (var c = 1; c <= lastColumn; c++)
            {
                cells[c - 1] = row.Cell(c).GetFormattedString().Trim();
            }

            rows.Add(cells);
        }

        return rows;
    }
}
