using FamilyFinance.Application.Abstractions;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Application.Transactions;

/// <summary>One part of a split payment: its category, amount (in the account's currency) and an optional note.</summary>
public sealed record SplitPart(Guid CategoryId, decimal Amount);

/// <summary>A payment as its parts, the first being the one that keeps the receipt and photos.</summary>
public sealed record SplitDetails(Guid MainId, TransactionKind Kind, string Currency, decimal Total, IReadOnlyList<SplitPart> Parts);

/// <summary>
/// Splits one expense or income across categories (a Lidl receipt: food + clothes + household), or changes or undoes
/// a split. The parts are ordinary records that share a group id and always add up to the payment.
/// </summary>
public sealed class TransactionSplitService(ITransactionRepository transactions, ICategoryRepository categories, IUnitOfWork unitOfWork)
{
    public async Task<SplitDetails> GetAsync(Guid transactionId, CancellationToken cancellationToken)
    {
        var (main, parts) = await LoadAsync(transactionId, cancellationToken).ConfigureAwait(false);
        var all = new[] { main }.Concat(parts).ToList();
        return new SplitDetails(main.Id, main.Kind, main.Amount.Currency.Code, all.Sum(t => t.Amount.Amount),
            all.Select(t => new SplitPart(t.CategoryId!.Value, t.Amount.Amount)).ToList());
    }

    /// <summary>
    /// Makes the payment exactly these parts: the first stays on the original record, the rest become new records.
    /// One part undoes the split. Returns the original record's id.
    /// </summary>
    public async Task<Guid> SaveAsync(Guid transactionId, IReadOnlyList<SplitPart> parts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(parts);
        if (parts.Count == 0 || parts.Any(p => p.Amount <= 0m))
        {
            throw new DomainException("Всяка част трябва да има положителна сума.");
        }

        var (main, others) = await LoadAsync(transactionId, cancellationToken).ConfigureAwait(false);
        if (main.Kind is not (TransactionKind.Expense or TransactionKind.Income))
        {
            throw new DomainException("Само разход или приход може да се раздели по категории.");
        }

        var total = main.Amount.Amount + others.Sum(t => t.Amount.Amount);
        if (parts.Sum(p => p.Amount) != total)
        {
            throw new DomainException($"Частите трябва да са общо {total:0.00} {main.Amount.Currency}, колкото е плащането.");
        }

        var kind = main.Kind == TransactionKind.Expense ? CategoryKind.Expense : CategoryKind.Income;
        var known = (await categories.ListAsync(cancellationToken).ConfigureAwait(false)).Where(c => c.Kind == kind).Select(c => c.Id).ToHashSet();
        if (parts.Any(p => !known.Contains(p.CategoryId)))
        {
            throw new DomainException(kind == CategoryKind.Expense ? "Всяка част трябва да е в категория за разходи." : "Всяка част трябва да е в категория за приходи.");
        }

        foreach (var part in others)
        {
            main.Absorb(part);
            transactions.Remove(part);
        }

        main.LeaveSplit();
        main.Recategorize(parts[0].CategoryId);
        foreach (var part in parts.Skip(1))
        {
            transactions.Add(main.SplitOff(Guid.NewGuid(), new Money(part.Amount, main.Amount.Currency), part.CategoryId));
        }

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return main.Id;
    }

    /// <summary>The record that keeps the receipt (the group's id), and the other parts.</summary>
    private async Task<(Transaction Main, IReadOnlyList<Transaction> Others)> LoadAsync(Guid transactionId, CancellationToken cancellationToken)
    {
        var transaction = await transactions.GetAsync(transactionId, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Transaction", transactionId);
        if (transaction.SplitGroupId is not { } group)
        {
            return (transaction, []);
        }

        var parts = (await transactions.InSplitGroupAsync(group, cancellationToken).ConfigureAwait(false)).OrderBy(t => t.Id == group ? 0 : 1).ThenByDescending(t => t.Amount.Amount).ToList();
        // When the original was deleted, the first remaining part takes over (and becomes the group's id on saving).
        return (parts[0], parts.Skip(1).ToList());
    }
}
