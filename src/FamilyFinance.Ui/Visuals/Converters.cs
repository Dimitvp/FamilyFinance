using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace FamilyFinance.Ui.Visuals;

/// <summary>"#RRGGBB" → brush; optional parameter "0.2" makes a translucent tint for badge backgrounds.</summary>
public sealed class HexToBrushConverter : IValueConverter
{
    public static HexToBrushConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string hex || !Color.TryParse(hex, out var color))
        {
            return null;
        }

        if (parameter is string opacityText && double.TryParse(opacityText, NumberStyles.Float, CultureInfo.InvariantCulture, out var opacity))
        {
            color = Color.FromArgb((byte)(opacity * 255), color.R, color.G, color.B);
        }

        return new SolidColorBrush(color);
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public static class Formats
{
    public static readonly CultureInfo Bulgarian = CultureInfo.GetCultureInfo("bg-BG");

    /// <summary>
    /// The household's base currency (ISO code), for amounts shown without one. Set from the stored setting at start
    /// and whenever it changes; the app's formatting is presentation, so it reads it here rather than through DI.
    /// </summary>
    public static string BaseCurrency { get; set; } = "EUR";

    /// <summary>The base currency's sign for labels: "€", "лв.", or the code.</summary>
    public static string BaseSymbol => Symbol(BaseCurrency);

    public static string Symbol(string currency) => currency.ToUpperInvariant() switch
    {
        "EUR" => "€",
        "USD" => "$",
        "GBP" => "£",
        "BGN" => "лв.",
        "CHF" => "CHF",
        var code => code,
    };

    /// <summary>"1 234,56 €"; without a currency the amount is in the base currency.</summary>
    public static string Money(decimal amount, string? currency = null) =>
        amount.ToString("#,##0.00", Bulgarian) + " " + Symbol(currency ?? BaseCurrency);

    /// <summary>"1 235": rounded to whole units, for charts where the cents would only take up space.</summary>
    public static string Whole(double amount) => amount.ToString("#,0", Bulgarian);

    /// <summary>"1 235 €" in the base currency.</summary>
    public static string WholeMoney(double amount) => $"{Whole(amount)} {BaseSymbol}";

    /// <summary>"1,29 €/кг" - price per comparable unit.</summary>
    public static string UnitPrice(decimal price, Domain.Receipts.QuantityUnit unit) =>
        $"{Money(decimal.Round(price, 2))}/{UnitLabel(unit)}";

    public static string UnitLabel(Domain.Receipts.QuantityUnit unit) => unit switch
    {
        Domain.Receipts.QuantityUnit.Kilogram => "кг",
        Domain.Receipts.QuantityUnit.Litre => "л",
        _ => "бр",
    };

    public static string MonthTitle(DateOnly month) =>
        Bulgarian.TextInfo.ToTitleCase(month.ToString("MMMM yyyy", Bulgarian));

    public static string ShortMonth(int month) =>
        Bulgarian.DateTimeFormat.GetAbbreviatedMonthName(month).TrimEnd('.');
}
