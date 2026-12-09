using System.Globalization;
using System.Text;

namespace FamilyFinance.Application.Text;

/// <summary>
/// Names reduced to comparable words: lower case, Latin letters for Cyrillic ("Девин" = "devin", "Булстрад" = "bulstrad"),
/// no digits or punctuation, double letters single. Used wherever names written by different people must meet.
/// </summary>
public static class NameWords
{
    private static readonly Dictionary<char, string> Latin = new()
    {
        ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "g", ['д'] = "d", ['е'] = "e", ['ж'] = "zh", ['з'] = "z", ['и'] = "i",
        ['й'] = "y", ['к'] = "k", ['л'] = "l", ['м'] = "m", ['н'] = "n", ['о'] = "o", ['п'] = "p", ['р'] = "r", ['с'] = "s",
        ['т'] = "t", ['у'] = "u", ['ф'] = "f", ['х'] = "h", ['ц'] = "ts", ['ч'] = "ch", ['ш'] = "sh", ['щ'] = "sht",
        ['ъ'] = "a", ['ь'] = "", ['ю'] = "yu", ['я'] = "ya", ['ö'] = "o", ['ü'] = "u", ['ä'] = "a", ['w'] = "v", ['x'] = "ks",
        ['q'] = "k", ['c'] = "k", ['j'] = "y",
    };

    public static IReadOnlyList<string> Words(string name, IReadOnlySet<string>? skip = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        var text = name.ToLower(CultureInfo.InvariantCulture).Replace('ё', 'е');
        var words = new List<string>();
        var current = new StringBuilder();
        foreach (var ch in text + " ")
        {
            if (char.IsLetter(ch))
            {
                current.Append(ch);
                continue;
            }

            if (current.Length > 0 && skip?.Contains(current.ToString()) != true)
            {
                words.Add(ToLatin(current.ToString()));
            }

            current.Clear();
        }

        return words.Distinct().ToList();
    }

    private static string ToLatin(string word)
    {
        // "sch" (German) and "ш" are the same sound: "Schweppes" = "Швепс".
        var latin = new StringBuilder(word.Length + 4);
        foreach (var ch in word.Replace("sch", "ш", StringComparison.Ordinal))
        {
            latin.Append(Latin.TryGetValue(ch, out var l) ? l : ch.ToString());
        }

        // Double letters are usually spelled single in Cyrillic ("Schöfferhofer" = "Шьофенхофер" up to the stem).
        var folded = latin.ToString();
        var single = new StringBuilder(folded.Length);
        foreach (var ch in folded)
        {
            if (single.Length == 0 || single[^1] != ch)
            {
                single.Append(ch);
            }
        }

        return single.ToString();
    }
}
