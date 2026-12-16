namespace FamilyFinance.Application.Reports;

/// <summary>One line of a receipt as the allocation sees it: its amount and the budget category its group counts in.</summary>
public readonly record struct AllocationLine(decimal Total, Guid? BudgetCategoryId);

/// <summary>A part of a payment in a budget category; <see cref="FromReceipt"/> when the receipt moved it there.</summary>
public readonly record struct AllocatedPart(Guid? CategoryId, decimal Amount, bool FromReceipt);

/// <summary>
/// Variant „В“: a payment with a receipt is counted in the reports by what it bought. Each line whose product group
/// counts in a budget category takes its share of the payment there; the rest — lines without a group category,
/// discounts, rounding — stays in the payment's own category. The parts always add up to the payment, and the
/// payment itself is never changed or split.
/// </summary>
public static class ReceiptAllocator
{
    public static IReadOnlyList<AllocatedPart> Allocate(decimal amount, Guid? ownCategoryId, IReadOnlyCollection<AllocationLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var receiptTotal = lines.Sum(l => l.Total);
        var moved = lines.Where(l => l.BudgetCategoryId is { } c && c != ownCategoryId && l.Total > 0m).ToList();
        if (amount == 0m || receiptTotal <= 0m || moved.Count == 0)
        {
            return [new AllocatedPart(ownCategoryId, amount, false)];
        }

        // Shares of the receipt, so a discount or a payment that differs from the receipt total is spread fairly.
        var parts = moved
            .GroupBy(l => l.BudgetCategoryId)
            .Select(g => new AllocatedPart(g.Key, decimal.Round(amount * g.Sum(l => l.Total) / receiptTotal, 2, MidpointRounding.AwayFromZero), true))
            .Where(p => p.Amount != 0m)
            .ToList();
        var rest = amount - parts.Sum(p => p.Amount);
        if (Math.Sign(rest) == -Math.Sign(amount))
        {
            // Lines worth more than the payment (a receipt with a later return, say): never go past the payment.
            return [new AllocatedPart(ownCategoryId, amount, false)];
        }

        if (rest != 0m)
        {
            parts.Insert(0, new AllocatedPart(ownCategoryId, rest, false));
        }

        return parts;
    }
}
