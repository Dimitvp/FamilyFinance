using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;

namespace FamilyFinance.Domain.Transactions;

public enum TransactionKind
{
    Expense,
    Income,
    Transfer,

    /// <summary>Correction to match a real balance (Money Manager's "Modified Bal.").</summary>
    BalanceAdjustment,

    /// <summary>
    /// Money given back for something already paid (insurance refund, returned goods, a friend's share of a bill).
    /// It has an expense category and lowers that category's spending instead of counting as income.
    /// </summary>
    Refund,
}

/// <summary>
/// A single money movement. Created only through the static factories so that each kind
/// carries exactly the data it needs (an expense has a category, a transfer has a target account).
/// </summary>
public sealed class Transaction : Entity
{
    private readonly List<string> _attachments = [];

    private Transaction(
        Guid id,
        TransactionKind kind,
        DateTimeOffset occurredAt,
        Money amount,
        Guid accountId,
        Guid? targetAccountId,
        Guid? categoryId,
        Ownership owner,
        string? note)
        : base(id)
    {
        Kind = kind;
        OccurredAt = occurredAt;
        Amount = kind == TransactionKind.BalanceAdjustment ? amount : Guard.Positive(amount, nameof(amount));
        AccountId = accountId;
        TargetAccountId = targetAccountId;
        CategoryId = categoryId;
        Owner = owner;
        Note = Normalize(note);
    }

    private Transaction()
    {
    }

    public TransactionKind Kind { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    /// <summary>Always positive except for balance adjustments, which may be negative.</summary>
    public Money Amount { get; private set; }

    public Guid AccountId { get; private set; }

    public Guid? TargetAccountId { get; private set; }

    /// <summary>Amount credited to the target account when it differs (e.g. EUR → RON exchange).</summary>
    public Money? TargetAmount { get; private set; }

    public Guid? CategoryId { get; private set; }

    public Ownership Owner { get; private set; }

    public string? Note { get; private set; }

    public string? Description { get; private set; }

    public Guid? ReceiptId { get; private set; }

    /// <summary>
    /// Photos and documents attached directly to this record (keys in the attachment store). Photos of a linked
    /// receipt belong to the receipt, so one photo can serve every payment of a receipt split between accounts.
    /// </summary>
    public IReadOnlyList<string> Attachments => _attachments;

    /// <summary>Amount in the household's base currency (EUR); equals <see cref="Amount"/> for EUR accounts.</summary>
    public Money? AmountInBaseCurrency { get; private set; }

    /// <summary>Amount in the currency actually paid when it differs from the account currency (e.g. RON abroad).</summary>
    public Money? OriginalAmount { get; private set; }

    /// <summary>
    /// Rate actually applied (units of original currency per unit of account currency), e.g. 5.32 RON per EUR
    /// for a card payment abroad. Each card payment can have its own bank rate.
    /// </summary>
    public decimal? ExchangeRate =>
        OriginalAmount is { } original && Amount.Amount != 0m
            ? decimal.Round(original.Amount / Amount.Amount, 6)
            : TargetAmount is { } target && Amount.Amount != 0m && target.Currency != Amount.Currency
                ? decimal.Round(target.Amount / Amount.Amount, 6)
                : null;

    /// <summary>Identifies the source record when imported (used to avoid duplicate imports).</summary>
    public string? ExternalReference { get; private set; }

    /// <summary>
    /// Set on every part of a split payment (one Lidl receipt: food + clothes + household): the id of the part that
    /// keeps the receipt, the photos and the import reference. Each part is an ordinary record with its own category,
    /// so every report counts it without knowing about splits.
    /// </summary>
    public Guid? SplitGroupId { get; private set; }

    public bool IsSplit => SplitGroupId is not null;

    /// <summary>
    /// Set on the expense that is a bank's fee for a transfer (банка → брокер): the transfer's id. The fee is an
    /// ordinary expense on the paying account, so every report counts it; this only ties it to its transfer.
    /// </summary>
    public Guid? FeeForId { get; private set; }

    public void MarkAsFeeFor(Guid transferId)
    {
        if (Kind != TransactionKind.Expense)
        {
            throw new DomainException("Only an expense can be a transfer's fee.");
        }

        FeeForId = transferId;
    }

    public static Transaction Expense(Guid id, DateTimeOffset occurredAt, Money amount, Guid accountId, Guid categoryId, Ownership owner, string? note = null) =>
        new(id, TransactionKind.Expense, occurredAt, amount, accountId, null, RequireCategory(categoryId), owner, note);

    public static Transaction Income(Guid id, DateTimeOffset occurredAt, Money amount, Guid accountId, Guid categoryId, Ownership owner, string? note = null) =>
        new(id, TransactionKind.Income, occurredAt, amount, accountId, null, RequireCategory(categoryId), owner, note);

    /// <param name="expenseCategoryId">The expense category whose spending the refund lowers.</param>
    public static Transaction Refund(Guid id, DateTimeOffset occurredAt, Money amount, Guid accountId, Guid expenseCategoryId, Ownership owner, string? note = null) =>
        new(id, TransactionKind.Refund, occurredAt, amount, accountId, null, RequireCategory(expenseCategoryId), owner, note);

    public static Transaction Transfer(Guid id, DateTimeOffset occurredAt, Money amount, Guid fromAccountId, Guid toAccountId, Ownership owner, string? note = null, Money? targetAmount = null)
    {
        if (fromAccountId == toAccountId)
        {
            throw new DomainException("A transfer needs two different accounts.");
        }

        var transfer = new Transaction(id, TransactionKind.Transfer, occurredAt, amount, fromAccountId, toAccountId, null, owner, note);
        if (targetAmount is { } target)
        {
            transfer.TargetAmount = Guard.Positive(target, nameof(targetAmount));
        }

        return transfer;
    }

    public static Transaction Adjustment(Guid id, DateTimeOffset occurredAt, Money delta, Guid accountId, Ownership owner, string? note = null) =>
        new(id, TransactionKind.BalanceAdjustment, occurredAt, delta, accountId, null, null, owner, note);

    /// <summary>Signed effect of this transaction on the given account's balance.</summary>
    public Money EffectOn(Guid accountId)
    {
        if (accountId == AccountId)
        {
            return Kind switch
            {
                TransactionKind.Income or TransactionKind.Refund or TransactionKind.BalanceAdjustment => Amount,
                TransactionKind.Expense or TransactionKind.Transfer => -Amount,
                _ => throw new InvalidOperationException($"Unknown kind {Kind}."),
            };
        }

        if (Kind == TransactionKind.Transfer && accountId == TargetAccountId)
        {
            return TargetAmount ?? Amount;
        }

        return Money.Zero(Amount.Currency);
    }

    /// <summary>
    /// Applies an edit made in the UI. The revised values are validated by building them through the
    /// same factories, so an edit can never produce an invalid transaction (e.g. a transfer to itself).
    /// </summary>
    public void ReviseFrom(Transaction revised)
    {
        ArgumentNullException.ThrowIfNull(revised);
        Kind = revised.Kind;
        OccurredAt = revised.OccurredAt;
        Amount = revised.Amount;
        AccountId = revised.AccountId;
        TargetAccountId = revised.TargetAccountId;
        TargetAmount = revised.TargetAmount;
        CategoryId = revised.CategoryId;
        Owner = revised.Owner;
        Note = revised.Note;
        Description = revised.Description;
        AmountInBaseCurrency = revised.AmountInBaseCurrency;
        OriginalAmount = revised.OriginalAmount;
        if (Kind != TransactionKind.Expense)
        {
            ReceiptId = null;
        }
    }

    public void ChangeAmount(Money amount) =>
        Amount = Kind == TransactionKind.BalanceAdjustment ? amount : Guard.Positive(amount, nameof(amount));

    /// <summary>
    /// Moves part of this expense or income to a new record in another category. The euro value and the amount
    /// paid in a foreign currency are shared out in proportion, so the parts always add up to the whole.
    /// </summary>
    public Transaction SplitOff(Guid id, Money amount, Guid categoryId)
    {
        if (Kind is not (TransactionKind.Expense or TransactionKind.Income))
        {
            throw new DomainException("Само разход или приход може да се раздели по категории.");
        }

        Guard.Positive(amount, nameof(amount));
        if (amount.Currency != Amount.Currency || amount.Amount >= Amount.Amount)
        {
            throw new DomainException("Частта трябва да е по-малка от цялата сума.");
        }

        SplitGroupId ??= Id;
        var share = amount.Amount / Amount.Amount;
        var part = new Transaction(id, Kind, OccurredAt, amount, AccountId, null, RequireCategory(categoryId), Owner, Note)
        {
            Description = Description,
            SplitGroupId = SplitGroupId,
        };
        if (AmountInBaseCurrency is { } baseAmount)
        {
            part.AmountInBaseCurrency = new Money(decimal.Round(baseAmount.Amount * share, 2, MidpointRounding.AwayFromZero), baseAmount.Currency);
            AmountInBaseCurrency = baseAmount - part.AmountInBaseCurrency.Value;
        }

        if (OriginalAmount is { } original)
        {
            part.OriginalAmount = new Money(decimal.Round(original.Amount * share, 2, MidpointRounding.AwayFromZero), original.Currency);
            OriginalAmount = original - part.OriginalAmount.Value;
        }

        Amount -= amount;
        return part;
    }

    /// <summary>Takes a part back into this record (undoing a split); the part is then deleted by the caller.</summary>
    public void Absorb(Transaction part)
    {
        ArgumentNullException.ThrowIfNull(part);
        if (part.SplitGroupId is null || part.SplitGroupId != SplitGroupId || part.Id == Id || part.AccountId != AccountId || part.Kind != Kind)
        {
            throw new DomainException("Записът не е част от същото разделено плащане.");
        }

        Amount += part.Amount;
        AmountInBaseCurrency = AmountInBaseCurrency is { } mine && part.AmountInBaseCurrency is { } theirs ? mine + theirs : AmountInBaseCurrency;
        OriginalAmount = OriginalAmount is { } o1 && part.OriginalAmount is { } o2 ? o1 + o2 : OriginalAmount;
    }

    /// <summary>No longer split: the record stands alone again.</summary>
    public void LeaveSplit() => SplitGroupId = null;

    public void ChangeDate(DateTimeOffset occurredAt) => OccurredAt = occurredAt;

    public void ChangeNote(string? note) => Note = Normalize(note);

    public void ChangeDescription(string? description) => Description = Normalize(description);

    public void ChangeOwner(Ownership owner) => Owner = owner;

    public void Recategorize(Guid categoryId)
    {
        if (Kind is not (TransactionKind.Expense or TransactionKind.Income or TransactionKind.Refund))
        {
            throw new DomainException("Only expenses, incomes and refunds have a category.");
        }

        CategoryId = RequireCategory(categoryId);
    }

    public void AttachReceipt(Guid receiptId)
    {
        if (Kind != TransactionKind.Expense)
        {
            throw new DomainException("A receipt can only be attached to an expense.");
        }

        ReceiptId = receiptId;
    }

    public void DetachReceipt() => ReceiptId = null;

    public void Attach(string attachmentKey)
    {
        var key = Guard.NotBlank(attachmentKey, nameof(attachmentKey));
        if (!_attachments.Contains(key, StringComparer.Ordinal))
        {
            _attachments.Add(key);
        }
    }

    public void Detach(string attachmentKey)
    {
        if (!_attachments.Remove(attachmentKey))
        {
            throw new DomainException("This file is not attached to the record.");
        }
    }

    public void RecordBaseAmount(Money baseAmount) => AmountInBaseCurrency = baseAmount;

    public void RecordOriginalAmount(Money originalAmount)
    {
        if (originalAmount.Currency == Amount.Currency)
        {
            throw new DomainException("Original amount is only recorded for a different currency.");
        }

        OriginalAmount = Guard.Positive(originalAmount, nameof(originalAmount));
    }

    /// <summary>
    /// The same kind of record, on the same accounts, for the same amount, in the same minute. Two such payments are
    /// almost never real: it is one payment entered twice (by hand and by an import, or on two devices).
    /// </summary>
    public bool LooksLike(Transaction other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return other.Kind == Kind
            && other.AccountId == AccountId
            && other.TargetAccountId == TargetAccountId
            && other.Amount == Amount
            && StartOfMinute(other.OccurredAt) == StartOfMinute(OccurredAt);
    }

    /// <summary>The minute <paramref name="moment"/> falls in, as the app shows it (seconds are never entered).</summary>
    public static DateTimeOffset StartOfMinute(DateTimeOffset moment) =>
        new(moment.UtcTicks - (moment.UtcTicks % TimeSpan.TicksPerMinute), TimeSpan.Zero);

    public void MarkImported(string externalReference) =>
        ExternalReference = Guard.NotBlank(externalReference, nameof(externalReference));

    private static Guid RequireCategory(Guid categoryId) =>
        categoryId == Guid.Empty ? throw new DomainException("A category is required.") : categoryId;

    private static string? Normalize(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
