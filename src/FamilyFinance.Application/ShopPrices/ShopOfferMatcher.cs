using System.Globalization;
using System.Text;
using FamilyFinance.Application.Text;
using FamilyFinance.Domain.Receipts;

namespace FamilyFinance.Application.ShopPrices;

/// <summary>A chain's article that may be the same as one of our products, with how sure the match is (0..1).</summary>
public sealed record ShopCandidate(ShopItem Item, decimal Score, decimal CheapestPrice, decimal PricePerUnit, bool SameUnit, int Stores);

/// <summary>
/// Suggests which published articles are the product we buy. Names differ per chain ("Хляб Добруджа нарязан 830 г",
/// "СИМ 830ГР ХЛЯБ ДОБРУДЖА НАРЯЗАН", "Симид Хляб Добруджа нарязан 830 гр"), so it compares words, not strings:
/// Latin and Cyrillic spellings are folded together ("Devin" = "Девин"), word endings are ignored
/// ("пуешки" = "пуешко"), and the package size counts for or against. Suggestions are only suggestions -
/// the user confirms each link, because "Авокадо" also matches an avocado shampoo.
/// </summary>
public static class ShopOfferMatcher
{
    public const decimal MinimumScore = 0.5m;

    private const int StemLength = 6;

    private const int LongWord = 8;

    private static readonly HashSet<string> StopWords =
    [
        "от", "с", "на", "и", "за", "в", "бр", "кг", "г", "гр", "мл", "л", "kg", "g", "ml", "l", "пр", "д", "б", "я",
        "ops", "опс", "клас", "произход", "вид", "различни", "видове", "неуточнен", "неуточнена", "марка", "без",
    ];

    public static IReadOnlyList<ShopCandidate> Suggest(Product product, ShopPriceSnapshot snapshot, int max = 8)
    {
        ArgumentNullException.ThrowIfNull(product);
        ArgumentNullException.ThrowIfNull(snapshot);
        var wanted = Words(product.Name);
        if (wanted.Count == 0)
        {
            return [];
        }

        var size = new ProductSize(product.ComparableUnit, product.UnitsPerPackage);
        return snapshot.Offers
            .GroupBy(o => (o.Chain, o.Name))
            .Select(g => (Offers: g.ToList(), Score: Score(wanted, size, g.First())))
            .Where(x => x.Score >= MinimumScore)
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Offers.Min(o => o.PricePerUnit))
            .Take(max)
            .Select(x =>
            {
                var cheapest = x.Offers.MinBy(o => o.Price)!;
                return new ShopCandidate(cheapest.Item, decimal.Round(Math.Min(x.Score, 1m), 2), cheapest.Price, cheapest.PricePerUnit,
                    cheapest.Size.Unit == product.ComparableUnit, x.Offers.Select(o => o.Store).Distinct().Count());
            })
            .ToList();
    }

    /// <summary>Share of our product's words found in the article's name, nudged by whether the sizes agree.</summary>
    public static decimal Score(IReadOnlyList<string> wanted, ProductSize size, ShopOffer offer)
    {
        var words = Words(offer.Name);
        if (words.Count == 0)
        {
            return 0m;
        }

        var found = wanted.Count(w => words.Any(o => SameWord(w, o)));
        var score = (decimal)found / wanted.Count;
        if (found == 0)
        {
            return 0m;
        }

        var theirs = offer.Size;
        if (theirs.Unit != size.Unit)
        {
            return score - 0.3m;
        }

        return size.Unit == QuantityUnit.Piece || Math.Abs(theirs.Amount - size.Amount) <= size.Amount * 0.01m
            ? score + (size.Unit == QuantityUnit.Piece ? 0m : 0.2m)
            : score - 0.1m;
    }

    /// <summary>Lower-case words in Latin letters, without sizes, numbers and filler words.</summary>
    public static IReadOnlyList<string> Words(string name) => NameWords.Words(name, StopWords);

    /// <summary>The same word in two spellings: endings, Latin and Cyrillic, a brand transliterated differently.</summary>
    private static bool SameWord(string a, string b)
    {
        if (a == b)
        {
            return true;
        }

        // Compare all but the last letter of the shorter word, at most six: "malini" = "malina", but "krastavitsi" ≠ "krastev".
        var stem = Math.Min(StemLength, Math.Min(a.Length, b.Length) - 1);
        if (stem >= 4 && string.CompareOrdinal(a, 0, b, 0, stem) == 0)
        {
            return true;
        }

        return SameBrand(a, b);
    }

    /// <summary>Long brand names transliterated differently: "Schöfferhofer" ~ "Шьофенхофер" (at most two letters apart).</summary>
    public static bool SameBrand(string a, string b) =>
        Math.Min(a.Length, b.Length) >= LongWord && Math.Abs(a.Length - b.Length) <= 2 && Distance(a, b) <= 2;

    /// <summary>Levenshtein distance between two short words.</summary>
    private static int Distance(string a, string b)
    {
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++)
        {
            previous[j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                current[j] = Math.Min(Math.Min(current[j - 1], previous[j]) + 1, previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            }

            (previous, current) = (current, previous);
        }

        return previous[b.Length];
    }
}
