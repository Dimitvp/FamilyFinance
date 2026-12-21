namespace FamilyFinance.Application.Brochures;

/// <summary>
/// Which of a chain's brochures hold groceries. Each chain names them its own way: Lidl and Fantastico by title,
/// Kaufland by the type in the brochure's id ("BG_bg_KDZ_1000_BG52-LFT" is the main weekly one).
/// </summary>
public static class BrochureKinds
{
    private const string CareBasket = "Кошница с грижа";

    /// <summary>"Седмични предложения" or "Кошница с грижа"; "Заслужава си", "Специални предложения" and the pet catalogue are not.</summary>
    public static BrochureKind? Lidl(string title) =>
        Has(title, "Седмични предложения") ? BrochureKind.Weekly
        : Has(title, CareBasket) ? BrochureKind.CareBasket
        : null;

    /// <summary>
    /// The KDZ brochure is the weekly one. „Кошница с грижа“ comes under changing types (Magazine3 one week), so it is
    /// told by its first page, which is about the joint initiative with the government.
    /// </summary>
    public static BrochureKind? Kaufland(string id, string firstPage) =>
        id.Contains("_KDZ_", StringComparison.OrdinalIgnoreCase) ? BrochureKind.Weekly
        : Has(firstPage, CareBasket) || Has(firstPage, "инициатива с правителството") ? BrochureKind.CareBasket
        : null;

    /// <summary>"Фантастико брошура" or "Инициатива „Кошница с грижа“"; "Коледен каталог" is not.</summary>
    public static BrochureKind? Fantastico(string title) =>
        Has(title, "брошура") ? BrochureKind.Weekly
        : Has(title, "Кошница") ? BrochureKind.CareBasket
        : null;

    private static bool Has(string text, string words) => text.Contains(words, StringComparison.CurrentCultureIgnoreCase);
}
