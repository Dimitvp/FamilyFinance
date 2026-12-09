namespace FamilyFinance.Application.Assets;

/// <summary>
/// Tax on rent received by a person: the taxable income is the rent less 10 % normatively recognised costs (чл. 31
/// ЗДДФЛ), taxed at 10 % — 9 % of the rent in effect. When the tenant is not a company, the landlord pays it in
/// advance each quarter (чл. 44 ЗДДФЛ) and declares it in the annual return. An estimate, not tax advice.
/// </summary>
public static class RentTax
{
    public const decimal RecognisedCostsPercent = 10m;
    public const decimal RatePercent = 10m;

    public static decimal On(decimal rent) =>
        rent <= 0m ? 0m : decimal.Round(rent * (1m - RecognisedCostsPercent / 100m) * RatePercent / 100m, 2, MidpointRounding.AwayFromZero);
}
