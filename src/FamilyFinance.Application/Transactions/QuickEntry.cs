using System.Globalization;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Application.Transactions;

/// <summary>What a quick line ("12,50 храна лидл") means: amount, kind, category and the rest as a note.</summary>
public sealed record QuickEntry(decimal Amount, TransactionKind Kind, CategoryOption? Category, string? Note);

/// <summary>
/// Quick entry (idea from BlinkBudget, ROADMAP 7): one line, typed in any order.
/// <list type="bullet">
/// <item>The first number is the amount (12,50 · 12.50 · 12 · 12лв · 12€); a leading <c>+</c> makes it income.</item>
/// <item>A word that starts a category's name picks that category (subcategories included, "градина" → "Дете · Детска
/// градина"); an exact name wins over a beginning, a subcategory over its parent.</item>
/// <item>Everything else is the note.</item>
/// </list>
/// </summary>
public static class QuickEntryParser
{
    private const int MinimumWordLength = 3;
    private static readonly string[] CurrencyMarks = ["€", "eur", "лв.", "лв", "bgn"];

    public static QuickEntry? Parse(string? text, IReadOnlyList<CategoryOption> categories)
    {
        ArgumentNullException.ThrowIfNull(categories);
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        var amountAt = words.FindIndex(w => Amount(w) is not null);
        if (amountAt < 0)
        {
            return null;
        }

        var (amount, isIncome) = Amount(words[amountAt])!.Value;
        words.RemoveAt(amountAt);
        var kind = isIncome ? TransactionKind.Income : TransactionKind.Expense;
        var candidates = categories.Where(c => c.Kind == (isIncome ? CategoryKind.Income : CategoryKind.Expense)).ToList();

        CategoryOption? category = null;
        for (var i = 0; i < words.Count && category is null; i++)
        {
            if (Match(words[i], candidates) is { } found)
            {
                category = found;
                words.RemoveAt(i);
            }
        }

        return new QuickEntry(amount, kind, category, words.Count == 0 ? null : string.Join(' ', words));
    }

    private static (decimal Amount, bool IsIncome)? Amount(string word)
    {
        var text = word.ToLowerInvariant();
        foreach (var mark in CurrencyMarks)
        {
            if (text.EndsWith(mark, StringComparison.Ordinal))
            {
                text = text[..^mark.Length];
                break;
            }
        }

        var isIncome = text.StartsWith('+');
        text = text.TrimStart('+').Replace(',', '.');
        return text.Length > 0 && char.IsDigit(text[0])
            && decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) && amount > 0m
            ? (decimal.Round(amount, 2), isIncome)
            : null;
    }

    private static CategoryOption? Match(string word, IReadOnlyList<CategoryOption> categories)
    {
        if (word.Length < MinimumWordLength)
        {
            return null;
        }

        return categories
            .Select(c => (Category: c, Score: Score(word, c.Name)))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.Category.ParentId is not null)
            .ThenBy(x => x.Category.Name.Length)
            .Select(x => x.Category)
            .FirstOrDefault();
    }

    /// <summary>2 for the whole name, 1 for the start of one of its words, 0 otherwise.</summary>
    private static int Score(string word, string name)
    {
        if (string.Equals(word, name, StringComparison.OrdinalIgnoreCase))
        {
            return 2;
        }

        return name.Split(' ', '-', '/').Any(part => part.StartsWith(word, StringComparison.OrdinalIgnoreCase)) ? 1 : 0;
    }
}
