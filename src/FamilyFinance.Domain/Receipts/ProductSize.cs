using System.Globalization;
using System.Text.RegularExpressions;

namespace FamilyFinance.Domain.Receipts;

/// <summary>Package size read from a product name: "Девин 1.5 л" → 1.5 l, "Сирене 250 г" → 0.25 kg.</summary>
public readonly partial record struct ProductSize(QuantityUnit Unit, decimal Amount)
{
    public static ProductSize OnePiece => new(QuantityUnit.Piece, 1m);

    /// <summary>The last size in the name wins ("Бира 6×0.5 л" is read as 0.5 l per bottle).</summary>
    public static ProductSize Parse(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return OnePiece;
        }

        var matches = SizePattern().Matches(name);
        if (matches.Count == 0)
        {
            return OnePiece;
        }

        var m = matches[^1];
        var value = decimal.Parse(m.Groups["n"].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
        return m.Groups["u"].Value.ToLowerInvariant() switch
        {
            "кг" or "kg" => new(QuantityUnit.Kilogram, value),
            "г" or "гр" or "g" => new(QuantityUnit.Kilogram, value / 1000m),
            "л" or "l" => new(QuantityUnit.Litre, value),
            "мл" or "ml" => new(QuantityUnit.Litre, value / 1000m),
            _ => OnePiece,
        } is { Amount: > 0m } size ? size : OnePiece;
    }

    [GeneratedRegex(@"(?<![\p{L}\d.,])(?<n>\d+(?:[.,]\d+)?)\s*(?<u>кг|гр|г|мл|л|kg|g|ml|l)(?![\p{L}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SizePattern();
}
