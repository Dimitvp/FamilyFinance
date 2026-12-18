using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Domain.Receipts;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Queries;

/// <summary>Checks every linked receipt with <see cref="ReceiptLinkCheck"/>. Read only: it never changes a link.</summary>
internal sealed class EfReceiptLinkAudit(FinanceDbContext db, TimeZoneInfo timeZone) : IReceiptLinkAudit
{
    public async Task<IReadOnlyList<SuspiciousReceipt>> FindSuspiciousAsync(OwnerFilter filter, CancellationToken cancellationToken)
    {
        // Split parts carry no receipt id, only the part that keeps it does, so they are loaded too to add up the whole payment.
        var transactions = await db.Transactions.AsNoTracking()
            .Where(t => t.ReceiptId != null || t.SplitGroupId != null)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var paymentsByReceipt = transactions.Where(t => t.ReceiptId is not null).ToLookup(t => t.ReceiptId!.Value);
        var splitParts = transactions.Where(t => t.SplitGroupId is not null).ToLookup(t => t.SplitGroupId!.Value);

        var receipts = (await db.Receipts.AsNoTracking().Include(r => r.Lines).ToListAsync(cancellationToken).ConfigureAwait(false))
            .Where(r => filter.Matches(r.Owner) && paymentsByReceipt.Contains(r.Id))
            .ToList();
        var merchants = await db.Merchants.AsNoTracking().ToDictionaryAsync(m => m.Id, m => m.DisplayName, cancellationToken).ConfigureAwait(false);

        return receipts
            .Select(r => (Receipt: r, IssuedAt: Local(r.IssuedAt)))
            .Select(x => (x.Receipt, x.IssuedAt, Problems: ReceiptLinkCheck.Problems(
                x.IssuedAt, x.Receipt.Total, [.. paymentsByReceipt[x.Receipt.Id].Select(t => Payment(x.Receipt, t, splitParts))])))
            .Where(x => x.Problems.Count > 0)
            .OrderByDescending(x => x.IssuedAt)
            .Select(x => new SuspiciousReceipt(Summary(x.Receipt, x.IssuedAt, merchants), x.Problems))
            .ToList();
    }

    private LinkedPayment Payment(Receipt receipt, Transaction payment, ILookup<Guid, Transaction> splitParts)
    {
        IReadOnlyCollection<Transaction> parts = payment.SplitGroupId is { } group ? [.. splitParts[group]] : [payment];
        return new LinkedPayment(Local(payment.OccurredAt), ReceiptLinkCheck.ValueIn(receipt.Total.Currency, parts));
    }

    private DateTimeOffset Local(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, timeZone);

    private static ReceiptSummary Summary(Receipt r, DateTimeOffset issuedAt, Dictionary<Guid, string> merchants) =>
        new(r.Id, issuedAt, r.MerchantId is { } m && merchants.TryGetValue(m, out var name) ? name : r.StoreName, r.StoreName,
            r.Total.Amount, r.Total.Currency.Code, r.Lines.Count, IsLinked: true);
}
