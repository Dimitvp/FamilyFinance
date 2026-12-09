namespace FamilyFinance.Application.ShopPrices;

/// <summary>
/// Which stores count when looking for the cheapest place: chains left out (Метро needs a customer card,
/// Лагардер runs Inmedio kiosks and airport shops, Travel FREE is duty free) and, optionally, words the store must contain
/// to be nearby ("Младост", "Люлин"). A store matches when its name has any of the words.
/// </summary>
public sealed record ShopFilter
{
    public ShopFilter(IEnumerable<string> excludedChains, IEnumerable<string> storeWords)
    {
        ArgumentNullException.ThrowIfNull(excludedChains);
        ArgumentNullException.ThrowIfNull(storeWords);
        ExcludedChains = excludedChains.Select(c => c.Trim()).Where(c => c.Length > 0).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        StoreWords = storeWords.Select(w => w.Trim()).Where(w => w.Length > 0).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Not ordinary grocery shops: wholesale with a card (Метро), press kiosks and airport shops (Лагардер), duty free.</summary>
    public static ShopFilter Default { get; } = new(["Метро", "Лагардер", "Travel FREE"], []);

    public IReadOnlySet<string> ExcludedChains { get; }

    public IReadOnlyList<string> StoreWords { get; }

    /// <summary>"Младост, Люлин" → the two words.</summary>
    public static IReadOnlyList<string> ParseWords(string? text) =>
        (text ?? string.Empty).Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public bool Allows(ShopOffer offer)
    {
        ArgumentNullException.ThrowIfNull(offer);
        return !ExcludedChains.Contains(offer.Chain)
            && (StoreWords.Count == 0 || StoreWords.Any(w => offer.Store.Contains(w, StringComparison.CurrentCultureIgnoreCase)));
    }
}
