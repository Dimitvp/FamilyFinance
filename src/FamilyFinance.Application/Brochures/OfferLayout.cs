using System.Globalization;
using System.Text.RegularExpressions;

namespace FamilyFinance.Application.Brochures;

/// <summary>
/// Finds the offers on a brochure page from where its text stands, without any AI. The PDFs hold the product names and the
/// prices as separate texts, so each big price is taken with the smaller price struck next to it (what it was before),
/// the "-25%" beside it and the product text nearest to it. Every name goes to one price only, the closest pairs first.
/// Tried on the Lidl, Kaufland and Fantastico brochures of 21.12.2026: the price is right on all offers, the name on
/// about 97 of 100; the AI reading that follows checks the rest.
/// </summary>
public static partial class OfferLayout
{
    /// <summary>A struck "before" price is printed at most this big next to the price it belongs to.</summary>
    private const double SmallerPrice = 0.6;

    /// <summary>The farthest a name stands from its price, in heights of the price.</summary>
    private const double FarthestName = 6;

    /// <summary>The farthest a name taken by another price can stand from a price that has none.</summary>
    private const double SharedName = 3;

    /// <summary>Headings ("Празнични попадения") are printed much bigger than the product texts.</summary>
    private const double HeadingSize = 1.8;

    private const int LongestName = 120;

    /// <summary>The most room between two lines of one product text, in heights of the line above.</summary>
    private const double LineSpacing = 0.9;

    /// <summary>
    /// Lidl's points page prices products at "0.01€ с Lidl точки": paid with Lidl Plus points, not money. Nothing on a
    /// grocery brochure costs less than this, so lower prices are no offers.
    /// </summary>
    private const decimal LowestPrice = 0.05m;

    public static IReadOnlyList<BrochureOffer> Read(PageText page)
    {
        ArgumentNullException.ThrowIfNull(page);
        var pieces = JoinSplitPrices(page.Lines.SelectMany(l => l.Pieces).Select(WithoutSpacedDigits)).ToList();
        var prices = pieces
            .Select(p => (Piece: p, Value: ParsePrice(p.Text)))
            .Where(p => p.Value >= LowestPrice)
            .Select(p => new Price(p.Value!.Value, p.Piece.Box, p.Piece.Size))
            .ToList();
        if (prices.Count == 0)
        {
            return [];
        }

        var cuts = pieces
            .Select(p => (Piece: p, Match: Percent().Match(p.Text)))
            .Where(p => p.Match.Success)
            .Select(p => (Value: int.Parse(p.Match.Groups[1].Value, CultureInfo.InvariantCulture), p.Piece.Box))
            .ToList();

        var offers = prices.Where(p => !IsBeforePrice(p, prices)).Select(price =>
        {
            var before = prices
                .Where(o => IsBefore(o, price) && IsBeforePrice(o, prices))
                .OrderBy(o => o.Box.GapTo(price.Box))
                .FirstOrDefault();
            var cut = cuts
                .Where(c => c.Box.GapTo(price.Box) < price.Size * 1.5)
                .OrderBy(c => c.Box.GapTo(price.Box))
                .Select(c => (int?)c.Value)
                .FirstOrDefault();
            return new Found(price, before?.Value, cut);
        }).ToList();

        var names = NameBlocks(page.Lines);
        var taken = new HashSet<int>();
        var named = new Dictionary<int, string>();
        var pairs = offers
            .SelectMany((o, oi) => names.Select((n, ni) => (Distance: o.Price.Box.GapTo(n.Box) / o.Price.Size, Offer: oi, Name: ni)))
            .Where(p => p.Distance <= FarthestName)
            .OrderBy(p => p.Distance)
            .ToList();
        foreach (var (_, offer, name) in pairs)
        {
            if (!named.ContainsKey(offer) && taken.Add(name))
            {
                named[offer] = names[name].Text;
            }
        }

        // Two prices of one product (Lidl's price and its Lidl Plus price) share its name: a price left without one takes
        // the name closest to it when it is quite close, even if another price has it.
        foreach (var (_, offer, name) in pairs.Where(p => p.Distance <= SharedName))
        {
            named.TryAdd(offer, names[name].Text);
        }

        return offers
            .Select((o, i) => new BrochureOffer(page.Number, named.GetValueOrDefault(i), o.Price.Value, o.Before, o.Cut))
            .ToList();
    }

    /// <summary>Widely spaced digits come out as "1 1.75"; the price is 11.75.</summary>
    private static TextPiece WithoutSpacedDigits(TextPiece piece) =>
        SpacedNumber().IsMatch(piece.Text) ? piece with { Text = piece.Text.Replace(" ", string.Empty, StringComparison.Ordinal) } : piece;

    /// <summary>"1" and ".49" printed side by side in two sizes are one price, 1.49.</summary>
    private static IEnumerable<TextPiece> JoinSplitPrices(IEnumerable<TextPiece> pieces)
    {
        var all = pieces.ToList();
        var used = new HashSet<TextPiece>();
        foreach (var whole in all)
        {
            if (used.Contains(whole))
            {
                continue;
            }

            var cents = WholeNumber().IsMatch(whole.Text)
                ? all.FirstOrDefault(c => !used.Contains(c) && c != whole && Cents().IsMatch(c.Text)
                    && c.Box.Left - whole.Box.Right is var gap && gap > -whole.Size * 0.15 && gap < whole.Size * 0.3
                    && Math.Abs(c.Box.Top - whole.Box.Top) < whole.Size * 0.6)
                : null;
            if (cents is null)
            {
                yield return whole;
                continue;
            }

            used.Add(cents);
            yield return new TextPiece(whole.Text + "." + cents.Text[1..], whole.Box.Union(cents.Box), whole.Size);
        }
    }

    /// <summary>
    /// A price printed much smaller right next to a bigger one is what the bigger one was before, unless it has its own
    /// struck price beside it: then it is a smaller offer of its own (Lidl's "0.79€" with "-50% 1.59 €" next to a big 0.69€).
    /// </summary>
    private static bool IsBeforePrice(Price price, IReadOnlyList<Price> all) =>
        all.Any(p => IsBefore(price, p)) && !all.Any(p => IsBefore(p, price));

    private static bool IsBefore(Price before, Price price) =>
        before.Value > price.Value && before.Size < price.Size * SmallerPrice && before.Box.GapTo(price.Box) < price.Size * 1.2;

    /// <summary>The product texts: lines under each other that line up, minus headings, prices and labels.</summary>
    private static List<NameBlock> NameBlocks(IReadOnlyList<TextLine> lines)
    {
        var candidates = lines
            .Where(l => TwoLetters().IsMatch(l.Text) && !TagWord().IsMatch(l.Text) && ParsePrice(l.Text) is null)
            .ToList();
        if (candidates.Count == 0)
        {
            return [];
        }

        var usual = candidates.Select(l => l.Size).Order().ElementAt(candidates.Count / 2);
        var groups = new List<List<TextLine>>();
        foreach (var line in candidates.Where(l => l.Size <= usual * HeadingSize).OrderBy(l => l.Box.Top).ThenBy(l => l.Box.Left))
        {
            var box = line.Box;
            var group = groups.FirstOrDefault(g =>
                Math.Abs(box.Top - g[^1].Box.Bottom) < g[^1].Box.Height * LineSpacing
                && box.HorizontalOverlap(g[0].Box) > -g[^1].Box.Height * 0.2);
            if (group is null)
            {
                groups.Add([line]);
            }
            else
            {
                group.Add(line);
            }
        }

        // Labels ("Цена за kg", "В асортимента") hold a product text together but are not part of it.
        return groups
            .Select(g => g.Where(l => !Label().IsMatch(l.Text)).ToList())
            .Where(g => g.Any(l => ThreeLetters().IsMatch(l.Text) && !Unit().IsMatch(l.Text)))
            .Select(g => new NameBlock(MixedScript.ToCyrillic(string.Join(' ', g.Select(l => l.Text))), g.Select(l => l.Box).Aggregate((a, b) => a.Union(b))))
            .Where(n => n.Text.Length < LongestName)
            .ToList();
    }

    private static decimal? ParsePrice(string text) =>
        PriceText().Match(text.Trim()) is { Success: true } m
            ? decimal.Parse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture)
            : null;

    private sealed record Price(decimal Value, TextBox Box, double Size);

    private sealed record Found(Price Price, decimal? Before, int? Cut);

    private sealed record NameBlock(string Text, TextBox Box);

    [GeneratedRegex(@"^(\d{1,3}[.,]\d{2})\s*(€|лв\.?)?\*?$")]
    private static partial Regex PriceText();

    [GeneratedRegex(@"^\d( \d)+([.,]\d{2})?$")]
    private static partial Regex SpacedNumber();

    [GeneratedRegex(@"^\d{1,3}$")]
    private static partial Regex WholeNumber();

    [GeneratedRegex(@"^[.,]\d{2}$")]
    private static partial Regex Cents();

    [GeneratedRegex(@"^-?(\d{1,2})\s*%$")]
    private static partial Regex Percent();

    [GeneratedRegex(@"\p{L}{2}")]
    private static partial Regex TwoLetters();

    [GeneratedRegex(@"\p{L}{3}")]
    private static partial Regex ThreeLetters();

    /// <summary>Printed on the price tags and page edges, never a product.</summary>
    [GeneratedRegex(@"ТОП ЦЕНА|КЛАС|ОТ ПОНЕДЕЛНИК|Акция|В асортимента|точк\s?и\b|Lidl Plus|Lidl точки|Гаранция за|качество от SGS|по-евтино|безплатно|Виж повече|www\.|\.bg|валидни|отговорност|Kaufland Card|Произход|Цена за|€\s*\|", RegexOptions.IgnoreCase)]
    private static partial Regex Label();

    /// <summary>The two halves of "ТОП ЦЕНА" and similar tag words on lines of their own.</summary>
    [GeneratedRegex(@"^(ТОП|ЦЕНА|НОВО|ИЛИ|КЛАС:?\s?I+|ОТ|ОП)$", RegexOptions.IgnoreCase)]
    private static partial Regex TagWord();

    /// <summary>A line that only gives the unit ("кг", "€ |бр.", "300 г", "500 g/опаковка").</summary>
    [GeneratedRegex(@"^(€\s*)?\|?\s*(\d+\s*)?(кг|бр\.?|г|л|мл|оп\.?|kg|g|l)?\.?(\s*/\s*\p{L}+\.?)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Unit();
}
