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
    /// <summary>Free payments this many days either side of a receipt are weighed as its possible real payment.</summary>
    private const int CandidateDays = 1;

    /// <summary>Newest first, except that a receipt with a likelier payment comes before the rest: that is most likely a wrong link.</summary>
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
            .OrderByDescending(x => x.Problems.Any(p => p is BetterPaymentExists))
            .ThenByDescending(x => x.IssuedAt)
            .Select(x => new SuspiciousReceipt(Summary(x.Receipt, x.IssuedAt, merchants), x.Problems))
            .ToList();
    }

    public async Task<IReadOnlyList<ReceiptLinkProblem>> ProblemsAsync(Guid receiptId, CancellationToken cancellationToken)
    {
        var receipt = await db.Receipts.AsNoTracking().FirstOrDefaultAsync(r => r.Id == receiptId, cancellationToken).ConfigureAwait(false);
        return receipt is null ? [] : Problems(receipt, await PaymentsAsync(cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Every expense: by the receipt it pays, by split, and the free ones (no receipt, not part of a paying split) by local
    /// day. Split parts carry no receipt id, only the part that keeps it does, so they are needed to add up the whole payment.
    /// </summary>
    private async Task<Payments> PaymentsAsync(CancellationToken cancellationToken)
    {
        var expenses = await db.Transactions.AsNoTracking()
            .Where(t => t.Kind == TransactionKind.Expense)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, cancellationToken).ConfigureAwait(false);
        var payingGroups = expenses.Where(t => t.ReceiptId is not null && t.SplitGroupId is not null).Select(t => t.SplitGroupId!.Value).ToHashSet();
        return new Payments(
            expenses.Where(t => t.ReceiptId is not null).ToLookup(t => t.ReceiptId!.Value),
            expenses.Where(t => t.SplitGroupId is not null).ToLookup(t => t.SplitGroupId!.Value),
            expenses.Where(t => t.ReceiptId is null && (t.SplitGroupId is not { } g || !payingGroups.Contains(g)))
                .ToLookup(t => DateOnly.FromDateTime(Local(t.OccurredAt).DateTime)),
            accounts);
    }

    private IReadOnlyList<ReceiptLinkProblem> Problems(Receipt receipt, Payments payments)
    {
        var day = DateOnly.FromDateTime(Local(receipt.IssuedAt).DateTime);
        var free = Enumerable.Range(-CandidateDays, 2 * CandidateDays + 1)
            .SelectMany(offset => payments.FreeByDay[day.AddDays(offset)])
            .Select(t => Payment(receipt, t, payments))
            .ToList();
        return ReceiptLinkCheck.Problems(
            Local(receipt.IssuedAt), receipt.Total, [.. payments.ByReceipt[receipt.Id].Select(t => Payment(receipt, t, payments))], free);
    }

    private LinkedPayment Payment(Receipt receipt, Transaction payment, Payments payments)
    {
        IReadOnlyCollection<Transaction> parts = payment.SplitGroupId is { } group ? [.. payments.SplitParts[group]] : [payment];
        return new LinkedPayment(
            Local(payment.OccurredAt),
            ReceiptLinkCheck.ValueIn(receipt.Total.Currency, parts),
            payment.Id,
            payments.Accounts.GetValueOrDefault(payment.AccountId, "?"),
            payment.Note);
    }

    private DateTimeOffset Local(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, timeZone);

    private static ReceiptSummary Summary(Receipt r, DateTimeOffset issuedAt, Dictionary<Guid, string> merchants) =>
        new(r.Id, issuedAt, r.MerchantId is { } m && merchants.TryGetValue(m, out var name) ? name : r.StoreName, r.StoreName,
            r.Total.Amount, r.Total.Currency.Code, r.Lines.Count, IsLinked: true);

    private sealed record Payments(
        ILookup<Guid, Transaction> ByReceipt,
        ILookup<Guid, Transaction> SplitParts,
        ILookup<DateOnly, Transaction> FreeByDay,
        Dictionary<Guid, string> Accounts);
}
