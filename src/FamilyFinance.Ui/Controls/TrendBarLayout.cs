namespace FamilyFinance.Ui.Controls;

/// <summary>
/// How the two bars of a month and the amounts above them share the month's place: side by side when the amounts fit,
/// otherwise the amounts stand upright above their bars (a phone, or a whole year).
/// </summary>
public sealed record TrendBarLayout(double BarWidth, bool UprightAmounts)
{
    /// <summary>The space between the two bars.</summary>
    public const double Gap = 4;

    private const double MinBarWidth = 22;
    private const double SpaceBetweenAmounts = 6;
    private const double SpaceBetweenMonths = 10;

    public static TrendBarLayout For(double monthWidth, double widestAmount)
    {
        var barWidth = Math.Max(MinBarWidth, widestAmount + SpaceBetweenAmounts - Gap);
        return (2 * barWidth) + Gap + SpaceBetweenMonths <= monthWidth
            ? new TrendBarLayout(barWidth, UprightAmounts: false)
            : new TrendBarLayout(Math.Min(MinBarWidth, monthWidth / 3.2), UprightAmounts: true);
    }
}
