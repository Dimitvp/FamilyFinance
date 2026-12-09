using FamilyFinance.Application.Text;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Application.Transactions;

/// <summary>A note already used, how often and when last, and the category it went with most often.</summary>
public sealed record NoteSuggestion(string Note, TransactionKind Kind, Guid? CategoryId, int Uses, DateTimeOffset LastUsed);

/// <summary>
/// Picks the notes to offer while one is typed, as Money Manager does: same kind of record, the text anywhere in the
/// note, notes starting with it first, then words starting with it, then the most used and most recent.
/// </summary>
public static class NoteSuggestions
{
    public static IReadOnlyList<NoteSuggestion> Match(IEnumerable<NoteSuggestion> known, TransactionKind kind, string? typed, int max = 8)
    {
        ArgumentNullException.ThrowIfNull(known);
        var text = typed?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            return [];
        }

        return [.. known
            .Where(s => s.Kind == kind && s.Note.Contains(text, StringComparison.OrdinalIgnoreCase) && !string.Equals(s.Note, text, StringComparison.OrdinalIgnoreCase))
            .OrderBy(s => TextSuggestions.Rank(s.Note, text))
            .ThenByDescending(s => s.Uses)
            .ThenByDescending(s => s.LastUsed)
            .Take(max)];
    }

    /// <summary>One suggestion per note and kind (case and spaces ignored), keeping the spelling used most recently.</summary>
    public static IReadOnlyList<NoteSuggestion> FromHistory(IEnumerable<(string? Note, TransactionKind Kind, Guid? CategoryId, DateTimeOffset At)> transactions)
    {
        ArgumentNullException.ThrowIfNull(transactions);
        return [.. transactions
            .Where(t => !string.IsNullOrWhiteSpace(t.Note))
            .GroupBy(t => (Note: t.Note!.Trim().ToUpperInvariant(), t.Kind))
            .Select(g =>
            {
                var latest = g.MaxBy(t => t.At);
                var category = g.Where(t => t.CategoryId is not null)
                    .GroupBy(t => t.CategoryId)
                    .OrderByDescending(c => c.Count())
                    .ThenByDescending(c => c.Max(t => t.At))
                    .Select(c => c.Key)
                    .FirstOrDefault();
                return new NoteSuggestion(latest.Note!.Trim(), g.Key.Kind, category, g.Count(), latest.At);
            })];
    }
}
