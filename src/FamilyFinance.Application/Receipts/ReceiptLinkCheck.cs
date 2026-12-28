using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Application.Receipts;

/// <summary>Something about a receipt's payments that suggests one of them belongs to another receipt.</summary>
public abstract record ReceiptLinkProblem;

/// <summary>The linked payments add up to more or less than the receipt's total.</summary>
/// <param name="Payments">How many payments are linked.</param>
public sealed record PaymentsDoNotAddUp(int Payments, decimal Paid, decimal Total, string Currency) : ReceiptLinkProblem;

/// <summary>A linked payment was made on another day than the receipt was issued (both local times).</summary>
public sealed record PaymentOnAnotherDay(DateTimeOffset PaidAt, DateTimeOffset IssuedAt) : ReceiptLinkProblem;

/// <summary>A linked payment was made the same day, but hours away from the receipt (both local times).</summary>
public sealed record PaymentAtAnotherTime(DateTimeOffset PaidAt, DateTimeOffset IssuedAt) : ReceiptLinkProblem;

/// <summary>
/// A payment that is not linked to any receipt, has the same amount as a linked one and is much nearer the receipt's
/// time: most likely the real payment, while the linked one is another purchase of the same price.
/// </summary>
public sealed record BetterPaymentExists(LinkedPayment Linked, LinkedPayment Better) : ReceiptLinkProblem;

/// <summary>
/// A payment as the check sees it: local time, and its value in the receipt's currency (null when it can't be told).
/// Id, account and note name it to the user and are left out where only the time and amount matter.
/// </summary>
public sealed record LinkedPayment(DateTimeOffset PaidAt, decimal? Amount, Guid Id = default, string Account = "", string? Note = null);

/// <summary>A receipt whose linked payments look wrong, with every reason found.</summary>
public sealed record SuspiciousReceipt(ReceiptSummary Receipt, IReadOnlyList<ReceiptLinkProblem> Problems);

/// <summary>
/// Finds receipts linked to payments that probably are not theirs (Бележки → „Съмнителни“). It only reports:
/// nothing is unlinked, the user opens each receipt and decides.
/// </summary>
public interface IReceiptLinkAudit
{
    /// <summary>
    /// Every linked receipt the filter keeps whose payments look wrong, from all months; newest first. One the user
    /// marked as right (<see cref="Domain.Receipts.Receipt.PaymentsChecked"/>) is left out.
    /// </summary>
    Task<IReadOnlyList<SuspiciousReceipt>> FindSuspiciousAsync(OwnerFilter filter, CancellationToken cancellationToken);

    /// <summary>What looks wrong with one receipt's payments, also when the user marked them as right; empty when nothing does.</summary>
    Task<IReadOnlyList<ReceiptLinkProblem>> ProblemsAsync(Guid receiptId, CancellationToken cancellationToken);
}

/// <summary>
/// The rules behind <see cref="IReceiptLinkAudit"/>. A receipt and the card payment for it have the same total and,
/// when imported from the bank or Money Manager, nearly the same time, so a big difference in either points to a payment
/// linked to the wrong receipt.
/// </summary>
public static class ReceiptLinkCheck
{
    /// <summary>Rounding of a split or of a lev amount turned into euro may leave a cent or two.</summary>
    public const decimal AmountTolerance = 0.02m;

    /// <summary>Lev per euro, fixed when Bulgaria joined the euro; receipts from before 2026 may be in lev.</summary>
    public const decimal LevPerEuro = 1.95583m;

    /// <summary>A payment typed in later may carry a rounded time; beyond this it is unlikely to be the same purchase.</summary>
    public static readonly TimeSpan TimeTolerance = TimeSpan.FromHours(3);

    /// <summary>What is wrong with a receipt's payments; empty when they look right or none is linked.</summary>
    /// <param name="issuedAt">The receipt's local issue time.</param>
    /// <param name="freePayments">Expenses linked to no receipt, near the receipt's day: one may be the real payment.</param>
    public static IReadOnlyList<ReceiptLinkProblem> Problems(
        DateTimeOffset issuedAt, Money total, IReadOnlyList<LinkedPayment> payments, IReadOnlyList<LinkedPayment>? freePayments = null)
    {
        ArgumentNullException.ThrowIfNull(payments);
        var problems = new List<ReceiptLinkProblem>();
        if (payments.Count == 0)
        {
            return problems;
        }

        foreach (var payment in payments)
        {
            if (BetterThan(payment, issuedAt, freePayments ?? []) is { } better)
            {
                problems.Add(new BetterPaymentExists(payment, better));
            }
        }

        if (payments.All(p => p.Amount is not null))
        {
            var paid = payments.Sum(p => p.Amount!.Value);
            if (Math.Abs(paid - total.Amount) > AmountTolerance)
            {
                problems.Add(new PaymentsDoNotAddUp(payments.Count, paid, total.Amount, total.Currency.Code));
            }
        }

        foreach (var payment in payments.Where(p => (p.PaidAt - issuedAt).Duration() > TimeTolerance).OrderBy(p => p.PaidAt))
        {
            problems.Add(payment.PaidAt.Date == issuedAt.Date
                ? new PaymentAtAnotherTime(payment.PaidAt, issuedAt)
                : new PaymentOnAnotherDay(payment.PaidAt, issuedAt));
        }

        return problems;
    }

    /// <summary>
    /// The free payment of the same amount that fits the receipt clearly better than <paramref name="linked"/>: the
    /// linked one is hours away, this one is nearer and the same day (or within the time tolerance). Nearest first.
    /// Two equal purchases close together can't be told apart this way, so a linked payment near the receipt is kept.
    /// </summary>
    private static LinkedPayment? BetterThan(LinkedPayment linked, DateTimeOffset issuedAt, IReadOnlyList<LinkedPayment> freePayments)
    {
        var linkedGap = (linked.PaidAt - issuedAt).Duration();
        if (linked.Amount is not { } amount || linkedGap <= TimeTolerance)
        {
            return null;
        }

        return freePayments
            .Where(f => f.Amount is { } a && Math.Abs(a - amount) <= AmountTolerance)
            .Select(f => (Payment: f, Gap: (f.PaidAt - issuedAt).Duration()))
            .Where(x => x.Gap < linkedGap && (x.Gap <= TimeTolerance || x.Payment.PaidAt.Date == issuedAt.Date))
            .OrderBy(x => x.Gap)
            .Select(x => x.Payment)
            .FirstOrDefault();
    }

    /// <summary>
    /// What a payment comes to in the receipt's currency. <paramref name="parts"/> is the payment with the other parts of
    /// its split, if it was split by category: together they paid the receipt. Null when the currencies can't be matched.
    /// </summary>
    public static decimal? ValueIn(Currency currency, IReadOnlyCollection<Transaction> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        if (parts.All(t => t.Amount.Currency == currency))
        {
            return parts.Sum(t => t.Amount.Amount);
        }

        if (parts.All(t => t.OriginalAmount?.Currency == currency))
        {
            return parts.Sum(t => t.OriginalAmount!.Value.Amount);
        }

        if (parts.All(t => t.AmountInBaseCurrency?.Currency == currency))
        {
            return parts.Sum(t => t.AmountInBaseCurrency!.Value.Amount);
        }

        if (currency == Currency.Bgn && parts.All(t => t.Amount.Currency == Currency.Eur))
        {
            return decimal.Round(parts.Sum(t => t.Amount.Amount) * LevPerEuro, 2, MidpointRounding.AwayFromZero);
        }

        if (currency == Currency.Eur && parts.All(t => t.Amount.Currency == Currency.Bgn))
        {
            return decimal.Round(parts.Sum(t => t.Amount.Amount) / LevPerEuro, 2, MidpointRounding.AwayFromZero);
        }

        return null;
    }
}
