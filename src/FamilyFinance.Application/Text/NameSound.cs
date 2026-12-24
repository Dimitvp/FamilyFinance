using System.Text.RegularExpressions;
using FamilyFinance.Application.Search;

namespace FamilyFinance.Application.Text;

/// <summary>
/// Finds a store name typed in either alphabet: „кауф“ finds "Kaufland", "lidl" finds „Лидл“, „софарм“ finds "Sopharmacy".
/// Only for looking a name up; it never decides that two stores are the same.
/// </summary>
public static partial class NameSound
{
    /// <summary>True when every word is in one of the names, as typed or as it sounds in the other alphabet.</summary>
    public static bool ContainsAll(IReadOnlyList<string> words, params IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(words);
        ArgumentNullException.ThrowIfNull(names);
        return words.All(word => names.Any(name => Contains(name, word)));
    }

    /// <summary>True when the word is in the name, as typed or as it sounds in the other alphabet.</summary>
    public static bool Contains(string name, string word)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(word);
        return TextMatch.ContainsAll([word], name) || SoundsWithin(name, word);
    }

    private static bool SoundsWithin(string name, string word)
    {
        if (word.Any(char.IsDigit))
        {
            return false; // sounds have no digits: "500г" would be looked for as "g"
        }

        var typed = Sounds(word);
        var known = Sounds(name);
        return typed.Count > 0 && typed.All(t => known.Any(k => k.Contains(t, StringComparison.Ordinal)));
    }

    private static List<string> Sounds(string text)
    {
        var spelled = text.ToLowerInvariant()
            .Replace("ph", "f", StringComparison.Ordinal)
            .Replace("th", "t", StringComparison.Ordinal)
            .Replace("sch", "ш", StringComparison.Ordinal)
            .Replace("ch", "ч", StringComparison.Ordinal);
        return [.. NameWords.Words(SoftC().Replace(spelled, "s"))
            .Select(w => RepeatedI().Replace(w.Replace('y', 'i'), "i"))
            .Where(w => w.Length > 0)];
    }

    /// <summary>"c" read as „с“, as in "Sopharmacy".</summary>
    [GeneratedRegex("c(?=[eiy])")]
    private static partial Regex SoftC();

    /// <summary>„София“ comes out as "sofiia".</summary>
    [GeneratedRegex("i{2,}")]
    private static partial Regex RepeatedI();
}
