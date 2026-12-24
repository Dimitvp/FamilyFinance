using FamilyFinance.Application.Search;
using FamilyFinance.Application.Text;

namespace FamilyFinance.Application.Receipts;

/// <summary>What a receipt can be found by: its store (the one name and the receipt's own text), its products and its total.</summary>
public sealed record SearchableReceipt(string Merchant, string Store, decimal Total, IReadOnlyList<SearchableLine> Lines);

/// <param name="RawName">The name as printed on the receipt.</param>
public sealed record SearchableLine(string RawName, string? ProductName);

/// <param name="Products">The products that were looked for; empty when the receipt was found by its store or total alone.</param>
public sealed record FoundReceipt(ReceiptSummary Receipt, IReadOnlyList<string> Products);

/// <summary>
/// The search box of „Бележки“. Every word must be in the store's name or in one and the same product, so „лидл мляко“
/// finds the milk bought there, and „прясно мляко“ skips a receipt with „прясно сирене“ and „кисело мляко“.
/// The store may be typed in either alphabet („лидл“ finds "Lidl"). A number is the receipt's total (12,50, &gt;50, 10-20) or part of a name („кола 500“), whichever fits.
/// </summary>
public sealed class ReceiptSearch
{
    private readonly IReadOnlyList<string> _everyWord;
    private readonly IReadOnlyList<string> _wordsBesideAmount;
    private readonly AmountRange? _amount;

    public ReceiptSearch(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        _everyWord = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        (_wordsBesideAmount, _amount) = SearchTextParser.Parse(text);
    }

    /// <summary>The products it was found by (none when the store or the total is enough), or null when it does not match.</summary>
    public IReadOnlyList<string>? Match(SearchableReceipt receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        return MatchNames(receipt, _everyWord)
            ?? (_amount is not null && _amount.Contains(receipt.Total) ? MatchNames(receipt, _wordsBesideAmount) : null);
    }

    private static List<string>? MatchNames(SearchableReceipt receipt, IReadOnlyList<string> words)
    {
        var wordsBesideStore = words.Where(w => !NameSound.ContainsAll([w], receipt.Merchant, receipt.Store)).ToList();
        if (wordsBesideStore.Count == 0)
        {
            return [];
        }

        var products = receipt.Lines
            .Where(l => TextMatch.ContainsAll(wordsBesideStore, l.ProductName, l.RawName))
            .Select(l => NameToShow(l, words))
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        return products.Count > 0 ? products : null;
    }

    /// <summary>The product's name, unless only the printed one has what was typed.</summary>
    private static string NameToShow(SearchableLine line, IReadOnlyList<string> words) =>
        line.ProductName is { } name && words.Any(w => TextMatch.ContainsAll([w], name)) ? name : line.RawName;
}
