using System.Globalization;
using System.Text.Json;
using FamilyFinance.Domain.Receipts;

namespace FamilyFinance.Application.Receipts.Reading;

/// <summary>
/// Turns a model's answer into a receipt draft. Models sometimes wrap the JSON in a code fence or a sentence, write
/// numbers as text, or put a discount on its own line; all of that is accepted. Nothing here is trusted as final:
/// the draft goes through the editor, where the user checks it.
/// </summary>
public static class ReceiptDraftParser
{
    public static ReceiptDraft Parse(string answer, string baseCurrency)
    {
        ArgumentNullException.ThrowIfNull(answer);
        using var json = JsonDocument.Parse(JsonPart(answer));
        var root = json.RootElement;
        var notes = new List<string>();

        var lines = new List<ReceiptLineInput>();
        if (root.TryGetProperty("lines", out var items) && items.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in items.EnumerateArray())
            {
                AddLine(item, lines);
            }
        }

        var total = Number(root, "total");
        var printedCurrency = Text(root, "currency");
        var currency = CurrencyCode(printedCurrency);
        if (printedCurrency is not null && currency is null)
        {
            notes.Add($"Валутата „{printedCurrency}“ не е позната - избери я до общата сума.");
        }
        else if (currency is not null && !string.Equals(currency, baseCurrency, StringComparison.OrdinalIgnoreCase))
        {
            notes.Add($"Бележката е в {currency}, а не в {baseCurrency} - провери валутата до общата сума.");
        }

        var linesTotal = lines.Sum(l => l.Total);
        if (total is { } printed && lines.Count > 0 && Math.Abs(printed - linesTotal) > 0.01m)
        {
            notes.Add($"Продуктите дават {linesTotal.ToString("0.00", CultureInfo.InvariantCulture)}, а общата сума е {printed.ToString("0.00", CultureInfo.InvariantCulture)} - може да има пропуснат ред.");
        }

        return new ReceiptDraft(Text(root, "store"), Date(root), Time(root), total, currency, lines, notes);
    }

    /// <summary>A discount (negative total) is taken off the product above it; other lines become rows.</summary>
    private static void AddLine(JsonElement item, List<ReceiptLineInput> lines)
    {
        var name = Text(item, "name");
        var lineTotal = Number(item, "total");
        if (lineTotal is < 0m && lines.Count > 0)
        {
            var previous = lines[^1];
            lines[^1] = previous with { LineTotal = previous.Total + lineTotal.Value };
            return;
        }

        if (string.IsNullOrWhiteSpace(name) || (lineTotal is null && Number(item, "unit_price") is null))
        {
            return;
        }

        var quantity = Number(item, "quantity") is { } q && q > 0m ? q : 1m;
        var unitPrice = Number(item, "unit_price") ?? decimal.Round(lineTotal!.Value / quantity, 2, MidpointRounding.AwayFromZero);
        var computed = decimal.Round(quantity * unitPrice, 2, MidpointRounding.AwayFromZero);
        decimal? typed = lineTotal is { } t && t != computed ? t : null;
        lines.Add(new ReceiptLineInput(name.Trim(), quantity, Unit(Text(item, "unit")), Math.Max(0m, unitPrice), typed));
    }

    /// <summary>The ISO code, also when the model answers with what is printed ("lei", "лв."); null when it is neither.</summary>
    private static string? CurrencyCode(string? printed) => printed?.Trim().TrimEnd('.').ToUpperInvariant() switch
    {
        null => null,
        "€" or "EURO" or "ЕВРО" => "EUR",
        "LEI" or "LEU" or "ЛЕИ" => "RON",
        "ЛВ" or "ЛЕВА" => "BGN",
        { Length: 3 } code when code.All(char.IsAsciiLetterUpper) => code,
        _ => null,
    };

    private static QuantityUnit Unit(string? unit) => unit?.Trim().ToLowerInvariant() switch
    {
        "kg" or "кг" => QuantityUnit.Kilogram,
        "l" or "л" or "lt" => QuantityUnit.Litre,
        _ => QuantityUnit.Piece,
    };

    /// <summary>The JSON object in the answer, without a code fence or words around it.</summary>
    private static string JsonPart(string answer)
    {
        var start = answer.IndexOf('{', StringComparison.Ordinal);
        var end = answer.LastIndexOf('}');
        if (start < 0 || end <= start)
        {
            throw new AiReadingException("Отговорът не съдържа прочетена бележка. Опитай с по-ясна снимка.");
        }

        return answer[start..(end + 1)];
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!.Trim()
            : null;

    private static decimal? Number(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number => value.GetDecimal(),
            JsonValueKind.String when decimal.TryParse(value.GetString()?.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => null,
        };
    }

    private static DateOnly? Date(JsonElement root) =>
        DateOnly.TryParseExact(Text(root, "date"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    private static TimeOnly? Time(JsonElement root) =>
        TimeOnly.TryParseExact(Text(root, "time"), ["HH:mm", "H:mm", "HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;
}
