using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using FamilyFinance.Application.Export;

namespace FamilyFinance.Infrastructure.Export;

/// <summary>
/// CSV as Bulgarian spreadsheets read it: UTF-8 with a BOM (so Cyrillic shows), ';' between fields, decimal comma
/// and dd.MM.yyyy dates. Fields with a separator, quote or line break are quoted.
/// </summary>
public sealed class CsvTableWriter : ITableWriter
{
    private static readonly CultureInfo Bulgarian = CultureInfo.GetCultureInfo("bg-BG");

    public ExportFormat Format => ExportFormat.Csv;

    public string Extension => "csv";

    public async Task WriteAsync(ExportTable table, Stream destination, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(table);
        var writer = new StreamWriter(destination, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), leaveOpen: true);
        await using (writer.ConfigureAwait(false))
        {
            await writer.WriteLineAsync(Line(table.Columns)).ConfigureAwait(false);
            foreach (var row in table.Rows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await writer.WriteLineAsync(Line(row.Select(Text))).ConfigureAwait(false);
            }
        }
    }

    private static string Line(IEnumerable<string?> fields) => string.Join(';', fields.Select(Quote));

    private static string Text(object? value) => value switch
    {
        null => string.Empty,
        DateOnly d => d.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture),
        decimal m => m.ToString("0.00", Bulgarian),
        PreciseNumber n => n.Value.ToString("0.00##", Bulgarian),
        IFormattable f => f.ToString(null, Bulgarian),
        _ => value.ToString() ?? string.Empty,
    };

    private static string Quote(string? field)
    {
        var text = field ?? string.Empty;
        return text.IndexOfAny([';', '"', '\n', '\r']) >= 0 ? "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : text;
    }
}

/// <summary>.xlsx with real numbers and dates, a bold frozen header and an autofilter.</summary>
public sealed class XlsxTableWriter : ITableWriter
{
    public ExportFormat Format => ExportFormat.Excel;

    public string Extension => "xlsx";

    public Task WriteAsync(ExportTable table, Stream destination, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(table);
        using var book = new XLWorkbook();
        var sheet = book.Worksheets.Add(table.Name);
        for (var c = 0; c < table.Columns.Count; c++)
        {
            sheet.Cell(1, c + 1).Value = table.Columns[c];
        }

        for (var r = 0; r < table.Rows.Count; r++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var c = 0; c < table.Rows[r].Count; c++)
            {
                var cell = sheet.Cell(r + 2, c + 1);
                switch (table.Rows[r][c])
                {
                    case null:
                        break;
                    case DateOnly d:
                        cell.Value = d.ToDateTime(TimeOnly.MinValue);
                        cell.Style.DateFormat.Format = "dd.mm.yyyy";
                        break;
                    case decimal m:
                        cell.Value = m;
                        cell.Style.NumberFormat.Format = "#,##0.00";
                        break;
                    case PreciseNumber n:
                        cell.Value = n.Value;
                        cell.Style.NumberFormat.Format = "#,##0.00##";
                        break;
                    case int i:
                        cell.Value = i;
                        break;
                    case var other:
                        cell.Value = other.ToString();
                        break;
                }
            }
        }

        var header = sheet.Row(1);
        header.Style.Font.Bold = true;
        sheet.SheetView.FreezeRows(1);
        if (table.Rows.Count > 0)
        {
            sheet.Range(1, 1, table.Rows.Count + 1, table.Columns.Count).SetAutoFilter();
        }

        sheet.Columns().AdjustToContents(1, Math.Min(table.Rows.Count + 1, 200));
        book.SaveAs(destination);
        return Task.CompletedTask;
    }
}
