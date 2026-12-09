using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace FamilyFinance.Application.ShopPrices;

/// <summary>
/// Reads the daily KZP archive (kolkostruva.bg/opendata): one CSV per chain, named "Лидл България_131071587.csv",
/// with columns "Населено място" (EKATTE), "Търговски обект", "Наименование на продукта", "Код на продукта",
/// "Категория", "Цена на дребно", "Цена в промоция". An empty or zero promo price means no promotion.
/// </summary>
public static partial class KzpOpenData
{
    /// <summary>EKATTE code of Sofia.</summary>
    public const string Sofia = "68134";

    /// <summary>
    /// The settlement codes whose shop addresses mention <paramref name="name"/> as a word ("гр. Пловдив, ул. …"),
    /// with how many distinct shops do — the data has codes only, and the addresses are the one place names appear.
    /// </summary>
    public static IReadOnlyList<(string Code, int Stores, string Example)> FindSettlements(Stream zip, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        using var archive = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true);
        var stores = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var entry in archive.Entries.Where(e => e.Name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)))
        {
            using var reader = new StreamReader(entry.Open(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            if (reader.ReadLine() is not { } header)
            {
                continue;
            }

            var columns = Split(header).Select(c => c.Trim().Trim('"').Trim()).ToList();
            var (place, store) = (columns.IndexOf("Населено място"), columns.IndexOf("Търговски обект"));
            if (place < 0 || store < 0)
            {
                continue;
            }

            while (reader.ReadLine() is { } line)
            {
                var f = Split(line);
                if (f.Count > Math.Max(place, store) && MentionsWord(f[store], name))
                {
                    var code = Code(f[place]);
                    if (!stores.TryGetValue(code, out var set))
                    {
                        stores[code] = set = new HashSet<string>(StringComparer.Ordinal);
                    }

                    set.Add(f[store].Trim());
                }
            }
        }

        return [.. stores.OrderByDescending(s => s.Value.Count).Select(s => (s.Key, s.Value.Count, s.Value.First()))];
    }

    /// <summary>EKATTE codes have five digits; some chains drop the leading zero ("2676" for Банско's "02676").</summary>
    public static string Code(string text)
    {
        var code = text.Trim().Trim('"');
        return code.Length is > 0 and < 5 && code.All(char.IsAsciiDigit) ? code.PadLeft(5, '0') : code;
    }

    /// <summary>"гр.Пловдив" and "ПЛОВДИВ УЛ." mention Пловдив; "Пловдивска" does not.</summary>
    internal static bool MentionsWord(string text, string word)
    {
        for (var at = text.IndexOf(word, StringComparison.OrdinalIgnoreCase); at >= 0; at = text.IndexOf(word, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            var before = at == 0 || !char.IsLetter(text[at - 1]);
            var end = at + word.Length;
            var after = end >= text.Length || !char.IsLetter(text[end]);
            if (before && after)
            {
                return true;
            }
        }

        return false;
    }

    public static IReadOnlyList<ShopOffer> ReadArchive(Stream zip, string settlement)
    {
        using var archive = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true);
        var offers = new List<ShopOffer>();
        foreach (var entry in archive.Entries.Where(e => e.Name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)))
        {
            using var stream = entry.Open();
            offers.AddRange(ReadChain(stream, ChainName(entry.Name), settlement));
        }

        return offers;
    }

    /// <summary>"ФАНТАСТИКО (ФАНТАСТИКО ГРУП ООД)_206255903.csv" → "Фантастико"; the company and EIK are dropped.</summary>
    public static string ChainName(string fileName)
    {
        var name = Path.GetFileNameWithoutExtension(fileName);
        name = Eik().Replace(name, string.Empty);
        var bracket = name.IndexOf(" (", StringComparison.Ordinal);
        if (bracket > 0)
        {
            name = name[..bracket];
        }

        name = name.Replace(" България", string.Empty, StringComparison.Ordinal).Trim();
        return name.Any(char.IsLower) || name.Length <= 3 ? name : CultureInfo.GetCultureInfo("bg-BG").TextInfo.ToTitleCase(name.ToLower(CultureInfo.GetCultureInfo("bg-BG")));
    }

    public static IEnumerable<ShopOffer> ReadChain(Stream csv, string chain, string settlement)
    {
        using var reader = new StreamReader(csv, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var header = reader.ReadLine();
        if (header is null)
        {
            yield break;
        }

        // Some chains quote the header names ("\"Търговски обект\""); without stripping them those chains were never read.
        var columns = Split(header).Select(c => c.Trim().Trim('"').Trim()).ToList();
        int Col(string name) => columns.FindIndex(c => c.Equals(name, StringComparison.OrdinalIgnoreCase));
        var (place, store, product, category, retail, promo) =
            (Col("Населено място"), Col("Търговски обект"), Col("Наименование на продукта"), Col("Категория"), Col("Цена на дребно"), Col("Цена в промоция"));
        if (place < 0 || store < 0 || product < 0 || retail < 0)
        {
            yield break;
        }

        while (reader.ReadLine() is { } line)
        {
            var f = Split(line);
            if (f.Count <= Math.Max(product, retail) || Code(f[place]) != Code(settlement))
            {
                continue;
            }

            var price = Number(f[retail]);
            if (price is not > 0m || string.IsNullOrWhiteSpace(f[product]))
            {
                continue;
            }

            var promoPrice = promo >= 0 && promo < f.Count ? Number(f[promo]) : null;
            yield return new ShopOffer(
                chain,
                f[store].Trim(),
                f[product].Trim(),
                category >= 0 && int.TryParse(f[category], out var c) ? c : 0,
                price.Value,
                promoPrice is > 0m && promoPrice < price ? promoPrice : null);
        }
    }

    private static decimal? Number(string text) =>
        decimal.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : null;

    /// <summary>Splits one CSV line with double-quoted fields ("" is an escaped quote).</summary>
    private static List<string> Split(string line)
    {
        var fields = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (quoted)
            {
                if (ch == '"' && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else if (ch == '"')
                {
                    quoted = false;
                }
                else
                {
                    current.Append(ch);
                }
            }
            else if (ch == '"')
            {
                quoted = true;
            }
            else if (ch == ',')
            {
                fields.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(ch);
            }
        }

        fields.Add(current.ToString());
        return fields;
    }

    [GeneratedRegex(@"_\d{9,13}$")]
    private static partial Regex Eik();
}
