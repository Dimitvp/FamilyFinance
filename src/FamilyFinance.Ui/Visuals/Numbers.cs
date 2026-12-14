using System.Globalization;

namespace FamilyFinance.Ui.Visuals;

/// <summary>Reads amounts typed either way: "12,50", "12.50" or "1 234,5".</summary>
public static class Numbers
{
    public static bool TryParse(string? text, out decimal value) =>
        decimal.TryParse((text ?? string.Empty).Replace(',', '.').Replace('\u2212', '-').Replace(" ", string.Empty, StringComparison.Ordinal), NumberStyles.Number, CultureInfo.InvariantCulture, out value);

    public static decimal? Parse(string? text) => TryParse(text, out var value) ? value : null;

    /// <summary>An amount for an input field: "12.50", or with <paramref name="format"/> ("0.###" for 0.75 kg).</summary>
    public static string Text(decimal value, string format = "0.00") => value.ToString(format, CultureInfo.InvariantCulture);
}
