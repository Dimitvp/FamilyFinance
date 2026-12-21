namespace FamilyFinance.Application.Brochures;

/// <summary>The chains whose weekly brochures are read.</summary>
public enum BrochureChain
{
    Lidl,
    Kaufland,
    Fantastico,
}

/// <summary>The brochures worth reading for groceries; the themed catalogues (toys, kitchen, Christmas) have none.</summary>
public enum BrochureKind
{
    /// <summary>The chain's main weekly brochure.</summary>
    Weekly,

    /// <summary>„Кошница с грижа“, the basket of basic foods agreed with the government.</summary>
    CareBasket,
}

/// <summary>
/// One brochure as a chain publishes it. <paramref name="Kind"/> is null for the themed catalogues, which are not read.
/// <paramref name="ValidFrom"/> is null when the chain gives only the last day (Fantastico's „Кошница с грижа“).
/// <paramref name="Document"/> is where the chain's catalog fetches the PDF from; <paramref name="Link"/> opens it in a browser.
/// </summary>
public sealed record Brochure(
    BrochureChain Chain,
    string Id,
    string Title,
    BrochureKind? Kind,
    DateOnly? ValidFrom,
    DateOnly ValidTo,
    Uri Document,
    Uri Link)
{
    /// <summary>Fantastico's PDF has two printed pages on each sheet, so its sheet 6 is pages 10-11.</summary>
    public bool TwoPagesPerSheet => Chain == BrochureChain.Fantastico;

    /// <summary>The page as printed in the brochure: "6", or "10-11" for a two-page sheet.</summary>
    public string PageLabel(int sheet) => !TwoPagesPerSheet || sheet == 1
        ? sheet.ToString(System.Globalization.CultureInfo.InvariantCulture)
        : $"{(2 * sheet) - 2}-{(2 * sheet) - 1}";
}

/// <summary>
/// One offer as printed: the product, its brochure price and, when the brochure shows them, the price it is cut from and
/// the cut. <paramref name="Name"/> is null when no product text was found next to the price.
/// </summary>
public sealed record BrochureOffer(int Page, string? Name, decimal Price, decimal? RegularPrice, int? DiscountPercent);

/// <summary>What was read from one brochure, kept so that it is read only once.</summary>
public sealed record BrochureReading(Brochure Brochure, IReadOnlyList<BrochureOffer> Offers, DateTimeOffset ReadAt);
