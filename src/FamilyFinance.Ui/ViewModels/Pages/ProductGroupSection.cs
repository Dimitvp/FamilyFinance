using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Ui.Visuals;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>
/// The product groups that start with one letter, opened and closed with the letter's heading, so a long list of
/// groups is short to look through. „друго“ is in a section with no letter, which is always open.
/// </summary>
public sealed partial class ProductGroupSection(string? letter, IReadOnlyList<ProductGroupRow> groups, bool isOpen) : ObservableObject
{
    /// <summary>The heading of the groups whose name starts with no letter.</summary>
    public const string NoLetter = "#";

    [ObservableProperty]
    private bool _isOpen = isOpen || letter is null;

    public string? Letter => letter;

    public bool HasLetter => letter is not null;

    public IReadOnlyList<ProductGroupRow> Groups => groups;

    public string Count => groups.Count == 1 ? "1 група" : $"{groups.Count} групи";

    /// <summary>„друго“ on top, then a section for each letter, in the order the groups come in.</summary>
    /// <param name="openLetters">The letters shown open; the rest are closed.</param>
    public static IEnumerable<ProductGroupSection> ByLetter(IReadOnlyList<ProductGroupRow> groups, IReadOnlySet<string> openLetters)
    {
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(openLetters);

        var other = groups.Where(g => g.IsOther).ToList();
        if (other.Count > 0)
        {
            yield return new ProductGroupSection(null, other, isOpen: true);
        }

        foreach (var section in groups.Where(g => !g.IsOther).GroupBy(g => LetterOf(g.Name)))
        {
            yield return new ProductGroupSection(section.Key, [.. section], openLetters.Contains(section.Key));
        }
    }

    private static string LetterOf(string name)
    {
        var first = name.FirstOrDefault(char.IsLetterOrDigit);
        return char.IsLetter(first) ? char.ToUpper(first, Formats.Bulgarian).ToString() : NoLetter;
    }

    [RelayCommand]
    private void Toggle() => IsOpen = !IsOpen;
}
