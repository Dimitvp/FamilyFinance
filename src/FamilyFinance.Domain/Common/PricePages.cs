namespace FamilyFinance.Domain.Common;

/// <summary>
/// Dealers' product pages (igold, Tavex) a bar, coin or silver is priced from: one page per dealer for the same
/// product, and the best buyback among them is what it is worth today.
/// </summary>
public static class PricePages
{
    /// <summary>A common 10 g bar (Valcambi) at two Bulgarian dealers: the example gold product the app ships with.</summary>
    public static IReadOnlyList<string> Valcambi10Grams { get; } =
    [
        "https://tavex.bg/zlato/10-grama-zlatno-kulche-valcambi/",
        "https://igold.bg/zlatno-kyulche-10-g-valcambi",
    ];

    private static readonly char[] Separators = [' ', '\n', '\r', '\t', ','];

    /// <summary>Reads the pages from text (one per line, or separated by spaces or commas).</summary>
    /// <exception cref="DomainException">A page is not a full https address.</exception>
    public static List<string> Parse(string? text)
    {
        var pages = new List<string>();
        foreach (var part in (text ?? string.Empty).Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!Uri.TryCreate(part, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            {
                throw new DomainException($"„{part}“ не е адрес на страница (трябва да започва с https://).");
            }

            if (!pages.Contains(uri.AbsoluteUri, StringComparer.OrdinalIgnoreCase))
            {
                pages.Add(uri.AbsoluteUri);
            }
        }

        return pages;
    }
}
