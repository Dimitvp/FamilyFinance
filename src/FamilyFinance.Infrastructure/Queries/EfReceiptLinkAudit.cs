using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Domain.Receipts;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Queries;

/// <summary>Checks linked receipts with <see cref="ReceiptLinkCheck"/>. Read only: it never changes a link.</summary>
internal sealed class EfReceiptLinkAudit(FinanceDbContext db, TimeZoneInfo timeZone) : IReceiptLinkAudit
{
    public async Task<IReadOnlyList<SuspiciousReceipt>> FindSuspiciousAsync(OwnerFilter filter, CancellationToken cancellationToken)
    {
        var payments = await PaymentsAsync(cancellationToken).ConfigureAwait(false);
        var receipts = (await db.Receipts.AsNoTracking().Include(r => r.Lines).Where(r => !r.PaymentsChecked)
                .ToListAsync(cancellationToken).ConfigureAwait(false))
            .Where(r => filter.Matches(r.Owner) && payments.ByReceipt.Contains(r.Id))
            .ToList();
        var merchants = await db.Merchants.AsNoTracking().ToDictionaryAsync(m => m.Id, m => m.DisplayName, cancellationToken).ConfigureAwait(false);

        return receipts
            .Select(r => (Receipt: r, IssuedAt: Local(r.IssuedAt), Problems: Problems(r, payments)))
            .Where(x => x.Problems.Count > 0)
            .OrderByDescending(x => x.IssuedAt)
            .Select(x => new SuspiciousReceipt(Summary(x.Receipt, x.IssuedAt, merchants), x.Problems))
            .ToList();
    }

    public async Task<IReadOnlyList<ReceiptLinkProblem>> ProblemsAsync(Guid receiptId, CancellationToken cancellationToken)
    {
        var receipt = await db.Receipts.AsNoTracking().FirstOrDefaultAsync(r => r.Id == receiptId, cancellationToken).ConfigureAwait(false);
        return receipt is null ? [] : Problems(receipt, await PaymentsAsync(cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// The payments by the receipt they pay, and the parts of every split: split parts carry no receipt id, only the
    /// part that keeps it does, so they are loaded too to add up the whole payment.
    /// </summary>
    private async Task<Payments> PaymentsAsync(CancellationToken cancellationToken)
    {
        var transactions = await db.Transactions.AsNoTracking()
            .Where(t => t.ReceiptId != null || t.SplitGroupId != null)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new Payments(
            transactions.Where(t => t.ReceiptId is not null).ToLookup(t => t.ReceiptId!.Value),
            transactions.Where(t => t.SplitGroupId is not null).ToLookup(t => t.SplitGroupId!.Value));
    }

    private IReadOnlyList<ReceiptLinkProblem> Problems(Receipt receipt, Payments payments) =>
        ReceiptLinkCheck.Problems(Local(receipt.IssuedAt), receipt.Total, [.. payments.ByReceipt[receipt.Id].Select(t => Payment(receipt, t, payments.SplitParts))]);

    private LinkedPayment Payment(Receipt receipt, Transaction payment, ILookup<Guid, Transaction> splitParts)
    {
        IReadOnlyCollection<Transaction> parts = payment.SplitGroupId is { } group ? [.. splitParts[group]] : [payment];
        return new LinkedPayment(Local(payment.OccurredAt), ReceiptLinkCheck.ValueIn(receipt.Total.Currency, parts));
    }

    private DateTimeOffset Local(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, timeZone);

    private static ReceiptSummary Summary(Receipt r, DateTimeOffset issuedAt, Dictionary<Guid, string> merchants) =>
        new(r.Id, issuedAt, r.MerchantId is { } m && merchants.TryGetValue(m, out var name) ? name : r.StoreName, r.StoreName,
            r.Total.Amount, r.Total.Currency.Code, r.Lines.Count, IsLinked: true);

    private sealed record Payments(ILookup<Guid, Transaction> ByReceipt, ILookup<Guid, Transaction> SplitParts);
}
