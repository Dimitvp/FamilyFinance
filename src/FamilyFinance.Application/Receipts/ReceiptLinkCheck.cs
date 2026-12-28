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

/// <summary>
/// A linked payment is from another day, while a payment of the same amount from the receipt's own day is linked to no
/// receipt: most likely the real payment, and the linked one is another purchase of the same price.
/// </summary>
public sealed record BetterPaymentExists(LinkedPayment Linked, LinkedPayment Better) : ReceiptLinkProblem;

/// <summary>
/// Two receipts of the same amount whose payments fit crosswise: this one's payment is from the other receipt's day and
/// the other one's payment is from this receipt's day. Most likely the two payments were swapped.
/// </summary>
public sealed record PaymentsSwapped(LinkedPayment Mine, TakenPayment Theirs) : ReceiptLinkProblem;

/// <summary>
/// A payment as the check sees it: local time, and its value in the receipt's currency (null when it can't be told).
/// Id, account and note name it to the user and are left out where only the day and amount matter.
/// </summary>
public sealed record LinkedPayment(DateTimeOffset PaidAt, decimal? Amount, Guid Id = default, string Account = "", string? Note = null)
{
    public DateOnly Day => DateOnly.FromDateTime(PaidAt.DateTime);
}

/// <summary>A payment linked to another receipt, with that receipt's local issue time and store.</summary>
public sealed record TakenPayment(LinkedPayment Payment, Guid ReceiptId, DateTimeOffset ReceiptIssuedAt, string ReceiptStore)
{
    public DateOnly ReceiptDay => DateOnly.FromDateTime(ReceiptIssuedAt.DateTime);
}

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
/// The rules behind <see cref="IReceiptLinkAudit"/>. A receipt and its payment have the same total and the same day.
/// Times are not compared: people type them in loosely, on receipts and on payments alike.
/// </summary>
public static class ReceiptLinkCheck
{
    /// <summary>Rounding of a split or of a lev amount turned into euro may leave a cent or two.</summary>
    public const decimal AmountTolerance = 0.02m;

    /// <summary>Lev per euro, fixed when Bulgaria joined the euro; receipts from before 2026 may be in lev.</summary>
    public const decimal LevPerEuro = 1.95583m;

    /// <summary>What is wrong with a receipt's payments; empty when they look right or none is linked.</summary>
    /// <param name="issuedAt">The receipt's local issue time; only its date counts.</param>
    /// <param name="freePayments">Expenses linked to no receipt, from about the receipt's day: one may be the real payment.</param>
    /// <param name="takenPayments">Expenses linked to other receipts, from about the receipt's day: one may have been swapped.</param>
    public static IReadOnlyList<ReceiptLinkProblem> Problems(
        DateTimeOffset issuedAt,
        Money total,
        IReadOnlyList<LinkedPayment> payments,
        IReadOnlyList<LinkedPayment>? freePayments = null,
        IReadOnlyList<TakenPayment>? takenPayments = null)
    {
        ArgumentNullException.ThrowIfNull(payments);
        var problems = new List<ReceiptLinkProblem>();
        if (payments.Count == 0)
        {
            return problems;
        }

        var day = DateOnly.FromDateTime(issuedAt.DateTime);
        foreach (var payment in payments.Where(p => p.Day != day).OrderBy(p => p.PaidAt))
        {
            problems.Add(
                Better(payment, day, freePayments ?? []) is { } better ? new BetterPaymentExists(payment, better)
                : Swapped(payment, day, takenPayments ?? []) is { } theirs ? new PaymentsSwapped(payment, theirs)
                : new PaymentOnAnotherDay(payment.PaidAt, issuedAt));
        }

        if (payments.All(p => p.Amount is not null))
        {
            var paid = payments.Sum(p => p.Amount!.Value);
            if (Math.Abs(paid - total.Amount) > AmountTolerance)
            {
                problems.Add(new PaymentsDoNotAddUp(payments.Count, paid, total.Amount, total.Currency.Code));
            }
        }

        return problems;
    }

    /// <summary>A free payment of the same amount from the receipt's own day, while the linked one is from another day.</summary>
    private static LinkedPayment? Better(LinkedPayment linked, DateOnly receiptDay, IReadOnlyList<LinkedPayment> freePayments) =>
        freePayments.FirstOrDefault(f => f.Day == receiptDay && SameAmount(f, linked));

    /// <summary>The other receipt's payment that is from this receipt's day, while this receipt's payment is from that receipt's day.</summary>
    private static TakenPayment? Swapped(LinkedPayment mine, DateOnly receiptDay, IReadOnlyList<TakenPayment> takenPayments) =>
        takenPayments.FirstOrDefault(t => t.Payment.Day == receiptDay && t.ReceiptDay == mine.Day && SameAmount(t.Payment, mine));

    /// <summary>A problem that names the payment the receipt most likely has: these are listed first and can be fixed with one click.</summary>
    public static bool IsLikelyWrong(ReceiptLinkProblem problem) => problem is BetterPaymentExists or PaymentsSwapped;

    private static bool SameAmount(LinkedPayment a, LinkedPayment b) =>
        a.Amount is { } x && b.Amount is { } y && Math.Abs(x - y) <= AmountTolerance;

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
