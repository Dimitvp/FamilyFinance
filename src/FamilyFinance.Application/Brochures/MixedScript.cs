using System.Text;
using System.Text.RegularExpressions;

namespace FamilyFinance.Application.Brochures;

/// <summary>
/// Some brochure fonts give Latin letters for Cyrillic ones that look the same ("onakoвka" for "опаковка"). In a word that
/// already has Cyrillic letters, such Latin letters are put back as Cyrillic; Latin words ("DULANO") stay as they are.
/// </summary>
public static partial class MixedScript
{
    private static readonly Dictionary<char, char> LookAlikes = new()
    {
        ['a'] = 'а', ['c'] = 'с', ['e'] = 'е', ['k'] = 'к', ['n'] = 'п', ['o'] = 'о', ['p'] = 'р', ['x'] = 'х', ['y'] = 'у',
        ['A'] = 'А', ['B'] = 'В', ['C'] = 'С', ['E'] = 'Е', ['H'] = 'Н', ['K'] = 'К', ['M'] = 'М', ['O'] = 'О', ['P'] = 'Р',
        ['T'] = 'Т', ['X'] = 'Х',
    };

    public static string ToCyrillic(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Word().Replace(text, m => Cyrillic().IsMatch(m.Value) ? Fix(m.Value) : m.Value);
    }

    private static string Fix(string word)
    {
        var fixedWord = new StringBuilder(word.Length);
        foreach (var letter in word)
        {
            fixedWord.Append(LookAlikes.GetValueOrDefault(letter, letter));
        }

        return fixedWord.ToString();
    }

    [GeneratedRegex(@"\p{L}+")]
    private static partial Regex Word();

    [GeneratedRegex(@"\p{IsCyrillic}")]
    private static partial Regex Cyrillic();
}
