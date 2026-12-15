using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Transactions;
using FamilyFinance.Domain.Receipts;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Application.Receipts;

/// <summary>
/// A payment split by what its receipt says: each line in the budget category of its product (or of the product's
/// group); whatever has none — and the difference between the receipt and the payment — stays in the payment's category.
/// </summary>
/// <param name="Parts">The payment's category first, then the others, largest first. One part: nothing to split.</param>
/// <param name="Problem">Why the receipt cannot split this payment; null when it can.</param>
/// <param name="Unassigned">Product groups on the receipt with no budget category, so they stayed in the payment's.</param>
public sealed record ReceiptSplit(IReadOnlyList<SplitPart> Parts, string? Problem, IReadOnlyList<string> Unassigned)
{
    public bool SplitsAnything => Problem is null && Parts.Count > 1;

    /// <summary>The payment has a receipt (with lines or not), so splitting by it is worth offering.</summary>
    public bool HasReceipt { get; init; } = true;

    public static ReceiptSplit Cannot(string problem, bool hasReceipt = true) => new([], problem, []) { HasReceipt = hasReceipt };
}

/// <summary>A payment split exactly as its receipt says under the current settings — most likely split by the receipt.</summary>
public sealed record SplitByReceipt(Guid PaymentId, DateTimeOffset At, string? Note, string Currency, decimal Total, IReadOnlyList<SplitPart> Parts);

/// <summary>
/// "Раздели по бележката". All optional: with no product or group given a category, nothing is ever split, and the
/// payment counts in one category as before.
/// </summary>
public sealed class ReceiptSplitService(
    ITransactionRepository transactions,
    IReceiptRepository receipts,
    IProductRepository products,
    IProductGroupCategoryRepository groups,
    ICategoryRepository categories,
    TransactionSplitService splitter)
{
    /// <summary>How the payment would be split by its receipt, for the person to check before saving.</summary>
    public async Task<ReceiptSplit> ProposeAsync(Guid transactionId, CancellationToken cancellationToken)
    {
        var budget = await BudgetCategories.LoadAsync(products, groups, categories, cancellationToken).ConfigureAwait(false);
        return await ProposeAsync(transactionId, budget, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Splits the payment by its receipt, unless it is split already or the receipt puts it all in one category.</summary>
    /// <returns>Whether it was split.</returns>
    public async Task<bool> SplitAsync(Guid transactionId, CancellationToken cancellationToken)
    {
        var transaction = await transactions.GetAsync(transactionId, cancellationToken).ConfigureAwait(false);
        if (transaction is null || transaction.SplitGroupId is not null)
        {
            return false;
        }

        var proposal = await ProposeAsync(transactionId, cancellationToken).ConfigureAwait(false);
        if (!proposal.SplitsAnything)
        {
            return false;
        }

        await splitter.SaveAsync(transactionId, proposal.Parts, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Splits what paid this receipt (for "split new receipts by themselves"). Returns how many payments were split.</summary>
    public async Task<int> SplitPaymentsOfAsync(Guid receiptId, CancellationToken cancellationToken)
    {
        var split = 0;
        foreach (var payment in await transactions.PayingReceiptAsync(receiptId, cancellationToken).ConfigureAwait(false))
        {
            split += await SplitAsync(payment.Id, cancellationToken).ConfigureAwait(false) ? 1 : 0;
        }

        return split;
    }

    /// <summary>Splits every payment <see cref="CandidatesAsync"/> finds. Returns how many.</summary>
    public async Task<int> SplitAllAsync(CancellationToken cancellationToken)
    {
        var split = 0;
        foreach (var id in await CandidatesAsync(cancellationToken).ConfigureAwait(false))
        {
            split += await SplitAsync(id, cancellationToken).ConfigureAwait(false) ? 1 : 0;
        }

        return split;
    }

    /// <summary>
    /// Split payments that look split by their receipt: every part split off is, to the cent, the sum of some lines
    /// of the receipt (whisky 2 × 23,99 = 47,98). It does not depend on the settings in „Продукти в бюджета“, so it
    /// still finds them after those were changed. A split by hand rarely matches lines exactly. Newest first.
    /// </summary>
    public async Task<IReadOnlyList<SplitByReceipt>> SplitByReceiptAsync(CancellationToken cancellationToken)
    {
        var result = new List<SplitByReceipt>();
        foreach (var main in (await transactions.ListExpensesAsync(cancellationToken).ConfigureAwait(false))
                     .Where(t => t.SplitGroupId == t.Id && t.ReceiptId is not null)
                     .OrderByDescending(t => t.OccurredAt))
        {
            var now = await splitter.GetAsync(main.Id, cancellationToken).ConfigureAwait(false);
            if (now.Parts.Count < 2 || await receipts.GetAsync(main.ReceiptId!.Value, cancellationToken).ConfigureAwait(false) is not { Lines.Count: > 0 } receipt)
            {
                continue;
            }

            var lines = receipt.Lines.Select(l => l.LineTotal.Amount).ToList();
            if (now.Parts.Skip(1).All(p => IsSumOfLines(p.Amount, lines)))
            {
                result.Add(new SplitByReceipt(main.Id, main.OccurredAt, main.Note, now.Currency, now.Total, now.Parts));
            }
        }

        return result;
    }

    /// <summary>Whether some of the lines add up to the amount exactly (subset sum, in cents).</summary>
    public static bool IsSumOfLines(decimal amount, IReadOnlyList<decimal> lines)
    {
        var target = (int)decimal.Round(amount * 100m);
        if (target <= 0 || lines.Any(l => l < 0m))
        {
            return false;
        }

        var reachable = new bool[target + 1];
        reachable[0] = true;
        foreach (var cents in lines.Select(l => (int)decimal.Round(l * 100m)).Where(c => c > 0 && c <= target))
        {
            for (var s = target; s >= cents; s--)
            {
                reachable[s] |= reachable[s - cents];
            }
        }

        return reachable[target];
    }

    /// <summary>
    /// Puts a split payment back together, in the category of its first part — the payment's own category, unless
    /// every line of the receipt had a category of its own (then the largest one's).
    /// </summary>
    public async Task JoinAsync(Guid paymentId, CancellationToken cancellationToken)
    {
        var now = await splitter.GetAsync(paymentId, cancellationToken).ConfigureAwait(false);
        await splitter.SaveAsync(now.MainId, [new SplitPart(now.Parts[0].CategoryId, now.Total)], cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The payments the receipts would split now: with a receipt, not split yet, and a line in another category.</summary>
    public async Task<IReadOnlyList<Guid>> CandidatesAsync(CancellationToken cancellationToken)
    {
        var budget = await BudgetCategories.LoadAsync(products, groups, categories, cancellationToken).ConfigureAwait(false);
        if (budget.IsEmpty)
        {
            return [];
        }

        var result = new List<Guid>();
        foreach (var payment in (await transactions.ListExpensesAsync(cancellationToken).ConfigureAwait(false))
                     .Where(t => t.ReceiptId is not null && t.SplitGroupId is null))
        {
            if ((await ProposeAsync(payment.Id, budget, cancellationToken).ConfigureAwait(false)).SplitsAnything)
            {
                result.Add(payment.Id);
            }
        }

        return result;
    }

    private async Task<ReceiptSplit> ProposeAsync(Guid transactionId, BudgetCategories budget, CancellationToken cancellationToken)
    {
        var payment = await splitter.GetAsync(transactionId, cancellationToken).ConfigureAwait(false);
        var main = await transactions.GetAsync(payment.MainId, cancellationToken).ConfigureAwait(false);
        if (payment.Kind != TransactionKind.Expense)
        {
            return ReceiptSplit.Cannot("Само разход може да се раздели по бележка.", hasReceipt: false);
        }

        if (main?.ReceiptId is not { } receiptId || await receipts.GetAsync(receiptId, cancellationToken).ConfigureAwait(false) is not { } receipt)
        {
            return ReceiptSplit.Cannot("Към плащането няма касова бележка.", hasReceipt: false);
        }

        if (receipt.Lines.Count == 0)
        {
            return ReceiptSplit.Cannot("Бележката е само с обща сума, без артикули.");
        }

        if ((await transactions.PayingReceiptAsync(receiptId, cancellationToken).ConfigureAwait(false)).Select(t => t.SplitGroupId ?? t.Id).Distinct().Count() > 1)
        {
            return ReceiptSplit.Cannot("Бележката е платена с няколко плащания — раздели всяко ръчно.");
        }

        if (!string.Equals(receipt.Total.Currency.Code, payment.Currency, StringComparison.Ordinal))
        {
            return ReceiptSplit.Cannot("Бележката и плащането са в различни валути.");
        }

        var own = payment.Parts[0].CategoryId;
        var byCategory = receipt.Lines
            .Select(l => (Line: l, Category: budget.Of(l.ProductId)))
            .Where(x => x.Category is { } c && c != own)
            .GroupBy(x => x.Category!.Value)
            .Select(g => new SplitPart(g.Key, g.Sum(x => x.Line.LineTotal.Amount)))
            .Where(p => p.Amount > 0m)
            .OrderByDescending(p => p.Amount)
            .ToList();
        var rest = payment.Total - byCategory.Sum(p => p.Amount);
        if (rest < 0m)
        {
            return ReceiptSplit.Cannot("Артикулите на бележката са повече от платеното — раздели ръчно.");
        }

        var parts = rest > 0m ? [new SplitPart(own, rest), .. byCategory] : byCategory;
        var unassigned = receipt.Lines
            .Where(l => budget.Of(l.ProductId) is null)
            .Select(l => budget.GroupOf(l.ProductId) ?? "без продукт")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.CurrentCulture)
            .ToList();
        return new ReceiptSplit(parts.Count == 0 ? [new SplitPart(own, payment.Total)] : parts, null, unassigned);
    }
}

/// <summary>Which budget category a product counts in: its own, else its group's; only expense categories that still exist.</summary>
internal sealed class BudgetCategories
{
    private readonly Dictionary<Guid, Product> _products;
    private readonly Dictionary<string, Guid> _groups;
    private readonly HashSet<Guid> _valid;

    private BudgetCategories(Dictionary<Guid, Product> products, Dictionary<string, Guid> groups, HashSet<Guid> valid)
    {
        _products = products;
        _groups = groups;
        _valid = valid;
    }

    /// <summary>Nothing is given a category: a receipt never splits a payment.</summary>
    public bool IsEmpty => _groups.Count == 0 && !_products.Values.Any(p => p.BudgetCategoryId is { } c && _valid.Contains(c));

    public static async Task<BudgetCategories> LoadAsync(
        IProductRepository products, IProductGroupCategoryRepository groups, ICategoryRepository categories, CancellationToken cancellationToken)
    {
        var valid = (await categories.ListAsync(cancellationToken).ConfigureAwait(false))
            .Where(c => c.Kind == CategoryKind.Expense).Select(c => c.Id).ToHashSet();
        var byGroup = (await groups.ListAsync(cancellationToken).ConfigureAwait(false))
            .Where(g => valid.Contains(g.BudgetCategoryId))
            .GroupBy(g => g.Group, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.MinBy(m => m.Id)!.BudgetCategoryId, StringComparer.OrdinalIgnoreCase);
        return new BudgetCategories((await products.ListAsync(cancellationToken).ConfigureAwait(false)).ToDictionary(p => p.Id), byGroup, valid);
    }

    public Guid? Of(Guid? productId)
    {
        if (productId is not { } id || !_products.TryGetValue(id, out var product))
        {
            return null;
        }

        return product.BudgetCategoryId is { } own && _valid.Contains(own) ? own : _groups.TryGetValue(product.Category, out var group) ? group : null;
    }

    public string? GroupOf(Guid? productId) => productId is { } id && _products.TryGetValue(id, out var p) ? p.Category : null;
}
