namespace FamilyFinance.Application.Investments;

/// <summary>One dividend's Bulgarian tax: 5 % of the gross, less what was kept abroad, never below zero.</summary>
public sealed record DividendTaxLine(decimal Gross, decimal WithheldAbroad, decimal BulgarianTax, decimal Credit, decimal DueInBulgaria);

/// <summary>
/// The Bulgarian tax on a dividend from abroad, for a resident: a final tax of 5 % on the gross amount (чл. 38 и
/// чл. 46, ал. 3 ЗДДФЛ). Tax paid abroad is credited for each dividend separately, up to the Bulgarian tax on it
/// (чл. 76 ЗДДФЛ); what was kept abroad above 5 % is not refunded. Declared in Приложение № 8 to the annual return,
/// due by 30 April. A double tax treaty can change this; the app shows an estimate, not tax advice.
/// </summary>
public static class DividendTax
{
    public const decimal RatePercent = 5m;

    public static DividendTaxLine For(decimal gross, decimal withheldAbroad)
    {
        var tax = decimal.Round(gross * RatePercent / 100m, 2, MidpointRounding.AwayFromZero);
        var credit = Math.Min(Math.Max(0m, withheldAbroad), tax);
        return new DividendTaxLine(gross, withheldAbroad, tax, credit, tax - credit);
    }
}
