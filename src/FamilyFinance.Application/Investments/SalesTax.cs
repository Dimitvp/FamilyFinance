namespace FamilyFinance.Application.Investments;

/// <summary>The year's taxable sales, worked out together.</summary>
/// <param name="Profits">Sum of the sales that made a profit.</param>
/// <param name="Losses">Sum of the losses (a positive number).</param>
/// <param name="TaxableIncome">Profits less losses, less 10 % costs; never below zero.</param>
public sealed record SalesTaxResult(decimal Profits, decimal Losses, decimal TaxableIncome, decimal Tax);

/// <summary>
/// Tax on selling shares and fund units, for a resident, as the ЗДДФЛ handbook and НАП describe it:
/// <list type="bullet">
/// <item>a sale on a regulated market in the EU or EEA is not taxed (чл. 13, ал. 1, т. 3 ЗДДФЛ) but is declared;</item>
/// <item>for the other sales the taxable income is the year's profits less its losses, each sale's result being the
/// sale price less the acquisition price, then less 10 % recognised costs (чл. 33, ал. 3);</item>
/// <item>taxed at the flat 10 % with the annual return (Приложение № 5), due by 30 April.</item>
/// </list>
/// An estimate for planning, not tax advice.
/// </summary>
public static class SalesTax
{
    public const decimal RecognisedCostsPercent = 10m;
    public const decimal RatePercent = 10m;

    public static SalesTaxResult For(IEnumerable<decimal> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        var all = results.ToList();
        var profits = all.Where(r => r > 0m).Sum();
        var losses = -all.Where(r => r < 0m).Sum();
        var taxable = decimal.Round(Math.Max(0m, profits - losses) * (1m - RecognisedCostsPercent / 100m), 2, MidpointRounding.AwayFromZero);
        return new SalesTaxResult(profits, losses, taxable, decimal.Round(taxable * RatePercent / 100m, 2, MidpointRounding.AwayFromZero));
    }
}
