namespace FamilyFinance.Application.Text;

/// <summary>
/// Picks names to offer while one is typed: the text anywhere in the name, names starting with it first,
/// then names with a word starting with it.
/// </summary>
public static class TextSuggestions
{
    public static IReadOnlyList<string> Match(IEnumerable<string> names, string? typed, int max = 8)
    {
        ArgumentNullException.ThrowIfNull(names);
        var text = typed?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            return [];
        }

        return [.. names
            .Where(n => n.Contains(text, StringComparison.OrdinalIgnoreCase) && !string.Equals(n, text, StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => Rank(n, text))
            .ThenBy(n => n.Length)
            .Take(max)];
    }

    /// <summary>0: the name starts with the text; 1: a word in it does; 2: it is inside a word.</summary>
    public static int Rank(string name, string text)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(text);
        if (name.StartsWith(text, StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        var at = name.IndexOf(text, StringComparison.OrdinalIgnoreCase);
        return at > 0 && !char.IsLetterOrDigit(name[at - 1]) ? 1 : 2;
    }
}
