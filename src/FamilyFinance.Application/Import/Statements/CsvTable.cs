using System.Text;

namespace FamilyFinance.Application.Import.Statements;

/// <summary>
/// CSV text as rows of cells. The delimiter (",", ";", tab or "|") is the one that splits the first lines most
/// consistently; quoted cells may contain delimiters, doubled quotes and line breaks.
/// </summary>
public static class CsvTable
{
    private static readonly char[] Delimiters = [';', ',', '\t', '|'];

    public static IReadOnlyList<IReadOnlyList<string>> Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var delimiter = DetectDelimiter(text);
        var rows = new List<IReadOnlyList<string>>();
        var cells = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (quoted)
            {
                if (ch == '"' && i + 1 < text.Length && text[i + 1] == '"')
                {
                    cell.Append('"');
                    i++;
                }
                else if (ch == '"')
                {
                    quoted = false;
                }
                else
                {
                    cell.Append(ch);
                }
            }
            else if (ch == '"' && cell.ToString().Trim().Length == 0)
            {
                cell.Clear();
                quoted = true;
            }
            else if (ch == delimiter)
            {
                cells.Add(cell.ToString().Trim());
                cell.Clear();
            }
            else if (ch is '\n' or '\r')
            {
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                EndRow();
            }
            else
            {
                cell.Append(ch);
            }
        }

        EndRow();
        return rows;

        void EndRow()
        {
            cells.Add(cell.ToString().Trim());
            cell.Clear();
            if (cells.Any(c => c.Length > 0))
            {
                rows.Add(cells.ToArray());
            }

            cells.Clear();
        }
    }

    /// <summary>The delimiter that appears the same (non-zero) number of times on most of the first lines.</summary>
    public static char DetectDelimiter(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var lines = text.Split('\n', 20).Where(l => l.Trim().Length > 0).Take(15).ToList();
        return Delimiters
            .Select(d => (Delimiter: d, Counts: lines.Select(l => CountOutsideQuotes(l, d)).Where(c => c > 0).ToList()))
            .Where(x => x.Counts.Count > 0)
            .OrderByDescending(x => x.Counts.GroupBy(c => c).Max(g => g.Count()))
            .ThenByDescending(x => x.Counts.Max())
            .Select(x => x.Delimiter)
            .DefaultIfEmpty(',')
            .First();
    }

    private static int CountOutsideQuotes(string line, char delimiter)
    {
        var count = 0;
        var quoted = false;
        foreach (var ch in line)
        {
            if (ch == '"')
            {
                quoted = !quoted;
            }
            else if (ch == delimiter && !quoted)
            {
                count++;
            }
        }

        return count;
    }
}
