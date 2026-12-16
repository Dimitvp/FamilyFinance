using FamilyFinance.Application.Reports;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Queries;

/// <summary>A transaction's part in a category, in the base currency (signed as the transaction: refunds positive).</summary>
internal sealed record CategoryPart(Transaction Transaction, Guid? CategoryId, decimal Amount, bool FromReceipt);

/// <summary>
/// Turns the transactions of a period into the parts the reports count (<see cref="ReceiptAllocator"/>): an expense
/// with a receipt whose product groups count in budget categories is spread by the receipt; every other transaction
/// is one part in its own category. A payment already split by hand keeps its split.
/// </summary>
internal static class ReceiptAllocation
{
    public static async Task<List<CategoryPart>> PartsAsync(
        FinanceDbContext db, IReadOnlyCollection<Transaction> transactions, Currency baseCurrency, CancellationToken cancellationToken)
    {
        var parts = transactions.Select(t => new CategoryPart(t, t.CategoryId, TransactionPeriods.InBase(t, baseCurrency), false)).ToList();
        var candidates = transactions.Where(t => t.Kind == TransactionKind.Expense && t.ReceiptId is not null && !t.IsSplit).ToList();
        if (candidates.Count == 0)
        {
            return parts;
        }

        var groups = await db.ProductGroups.AsNoTracking().Where(g => g.BudgetCategoryId != null).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (groups.Count == 0)
        {
            return parts;
        }

        var categories = await db.Categories.AsNoTracking().Where(c => c.Kind == CategoryKind.Expense).Select(c => c.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        var countsIn = groups
            .Where(g => categories.Contains(g.BudgetCategoryId!.Value))
            .GroupBy(g => g.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.MinBy(x => x.Id)!.BudgetCategoryId, StringComparer.OrdinalIgnoreCase);
        var receiptIds = candidates.Select(t => t.ReceiptId!.Value).ToHashSet();
        var receipts = (await db.Receipts.AsNoTracking().Include(r => r.Lines).ToListAsync(cancellationToken).ConfigureAwait(false))
            .Where(r => receiptIds.Contains(r.Id) && r.Total.Currency == baseCurrency)
            .ToDictionary(r => r.Id);
        var products = await db.Products.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Category, cancellationToken).ConfigureAwait(false);

        foreach (var t in candidates)
        {
            if (!receipts.TryGetValue(t.ReceiptId!.Value, out var receipt))
            {
                continue;
            }

            var lines = receipt.Lines
                .Select(l => new AllocationLine(
                    l.LineTotal.Amount,
                    l.ProductId is { } id && products.TryGetValue(id, out var group) ? countsIn.GetValueOrDefault(group.Trim()) : null))
                .ToList();
            var own = parts.FindIndex(p => ReferenceEquals(p.Transaction, t));
            var allocated = ReceiptAllocator.Allocate(parts[own].Amount, t.CategoryId, lines);
            if (allocated.Count > 1 || allocated[0].FromReceipt)
            {
                parts.RemoveAt(own);
                parts.AddRange(allocated.Select(a => new CategoryPart(t, a.CategoryId, a.Amount, a.FromReceipt || allocated.Count > 1)));
            }
        }

        return parts;
    }
}
