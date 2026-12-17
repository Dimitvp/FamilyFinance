using System.Globalization;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Application.Search;

/// <summary>Inclusive amount range; either end may be open. Compared with the absolute amount.</summary>
public sealed record AmountRange(decimal? Min, decimal? Max)
{
    /// <summary>An exact amount, allowing for rounding to the cent.</summary>
    public static AmountRange Exactly(decimal amount) => new(amount - 0.005m, amount + 0.005m);

    public bool Contains(decimal amount)
    {
        var value = Math.Abs(amount);
        return (Min is not { } min || value >= min) && (Max is not { } max || value <= max);
    }

    public bool IsEmpty => Min is null && Max is null;
}

/// <summary>
/// What to look for. Every part is optional; all given parts must match.
/// <see cref="Words"/> must all appear (in any order) in the note, category, parent category or account names.
/// </summary>
public sealed record TransactionSearch(
    OwnerFilter Owner,
    IReadOnlyList<string> Words,
    AmountRange? Amount = null,
    DateOnly? From = null,
    DateOnly? To = null,
    IReadOnlySet<TransactionKind>? Kinds = null,
    IReadOnlySet<Guid>? CategoryIds = null,
    IReadOnlySet<Guid>? AccountIds = null,
    bool AllRows = false)
{
    /// <summary>Most rows returned (unless <see cref="AllRows"/>, for export); the totals always cover every match.</summary>
    public const int MaxRows = 500;
}

public sealed record SearchResult(IReadOnlyList<TransactionListItem> Items, int Count, decimal IncomeEur, decimal ExpenseEur)
{
    public bool IsTruncated => Items.Count < Count;
}

/// <summary>
/// Reads the search box: words are text, numbers are amounts.
/// <c>12.50</c> or <c>12,50</c> = that amount; <c>&gt;50</c>, <c>&gt;=50</c>, <c>&lt;20</c> = above / below; <c>10-20</c> or <c>10..20</c> = between.
/// Only one amount is used: the last one typed.
/// </summary>
public static class SearchTextParser
{
    private static readonly char[] Separators = [' ', '\t', '\n'];

    public static (IReadOnlyList<string> Words, AmountRange? Amount) Parse(string? text)
    {
        var words = new List<string>();
        AmountRange? amount = null;
        foreach (var token in (text ?? string.Empty).Split(Separators, StringSplitOptions.RemoveEmptyEntries))
        {
            if (TryAmount(token) is { } range)
            {
                amount = range;
            }
            else
            {
                words.Add(token);
            }
        }

        return (words, amount);
    }

    private static AmountRange? TryAmount(string token)
    {
        if (token.StartsWith(">=", StringComparison.Ordinal) || token.StartsWith('≥'))
        {
            return Number(token.TrimStart('>', '=', '≥')) is { } n ? new AmountRange(n, null) : null;
        }

        if (token.StartsWith("<=", StringComparison.Ordinal) || token.StartsWith('≤'))
        {
            return Number(token.TrimStart('<', '=', '≤')) is { } n ? new AmountRange(null, n) : null;
        }

        if (token.StartsWith('>'))
        {
            return Number(token[1..]) is { } n ? new AmountRange(n + 0.005m, null) : null;
        }

        if (token.StartsWith('<'))
        {
            return Number(token[1..]) is { } n ? new AmountRange(null, n - 0.005m) : null;
        }

        var range = token.Split(["..", "-", "\u2013"], 2, StringSplitOptions.None);
        if (range.Length == 2 && Number(range[0]) is { } from && Number(range[1]) is { } to)
        {
            return new AmountRange(Math.Min(from, to), Math.Max(from, to));
        }

        return Number(token) is { } exact ? AmountRange.Exactly(exact) : null;
    }

    private static decimal? Number(string text)
    {
        var normalized = text.Trim().TrimEnd('€').Replace(',', '.');
        return normalized.Length > 0 && normalized.All(c => char.IsAsciiDigit(c) || c == '.')
            && decimal.TryParse(normalized, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }
}

/// <summary>Case- and accent-insensitive word matching, so "кафе" finds "Кафе" and "cafe" finds "Café".</summary>
public static class TextMatch
{
    private static readonly CompareInfo Compare = CultureInfo.InvariantCulture.CompareInfo;

    public static bool ContainsAll(IReadOnlyList<string> words, params string?[] fields) =>
        words.All(w => fields.Any(f => f is not null && Compare.IndexOf(f, w, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0));
}
