using FamilyFinance.Application.Abstractions;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Application.Transactions;

/// <summary>
/// What the add/edit form sends. <paramref name="Amount"/> is in the account's currency.
/// <paramref name="AmountInBase"/>: for an account in another currency, what it was worth in the base currency (the
/// bank's real rate); empty means "by the rate in the settings". <paramref name="PaidAmount"/> and
/// <paramref name="PaidCurrency"/>: for a base-currency card used abroad, what the shop charged in its own currency.
/// <paramref name="Fee"/>: for a transfer, what the sending bank charged for it; kept as an expense on the sending
/// account in the "Такси" category, tied to the transfer.
/// </summary>
public sealed record TransactionInput(
    TransactionKind Kind,
    DateTimeOffset OccurredAt,
    decimal Amount,
    Guid AccountId,
    Guid? TargetAccountId,
    decimal? TargetAmount,
    Guid? CategoryId,
    Guid? OwnerMemberId,
    string? Note,
    string? Description,
    decimal? AmountInBase = null,
    decimal? PaidAmount = null,
    string? PaidCurrency = null,
    decimal? Fee = null);

/// <summary>A record already entered that looks like a new one, as the person recognises it.</summary>
public sealed record LookalikeTransaction(DateTimeOffset OccurredAt, decimal Amount, string Currency, string? Note);

public sealed class TransactionService(
    ITransactionRepository transactions,
    IAccountRepository accounts,
    ICategoryRepository categories,
    IAttachmentStore attachments,
    ICurrencyRateRepository rates,
    IUnitOfWork unitOfWork,
    Currencies.BaseCurrency baseCurrency,
    Attachments.IAttachmentCopies copies)
{
    public async Task<Guid> CreateAsync(TransactionInput input, CancellationToken cancellationToken)
    {
        var transaction = await BuildAsync(Guid.NewGuid(), input, cancellationToken).ConfigureAwait(false);
        transactions.Add(transaction);
        await SetFeeAsync(transaction, input, cancellationToken).ConfigureAwait(false);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return transaction.Id;
    }

    /// <summary>
    /// A record already entered that looks like the one <paramref name="input"/> would make (see
    /// <see cref="Transaction.LooksLike"/>), so the person is asked before entering the same payment twice.
    /// </summary>
    public async Task<LookalikeTransaction?> FindLookalikeAsync(TransactionInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var wouldBe = await BuildAsync(Guid.NewGuid(), input, cancellationToken).ConfigureAwait(false);
        var minute = Transaction.StartOfMinute(input.OccurredAt);
        var near = await transactions.OnAccountBetweenAsync(input.AccountId, minute, minute.AddMinutes(1), cancellationToken).ConfigureAwait(false);
        return near.FirstOrDefault(wouldBe.LooksLike) is { } twin
            ? new LookalikeTransaction(twin.OccurredAt, twin.Amount.Amount, twin.Amount.Currency.Code, twin.Note ?? twin.Description)
            : null;
    }

    /// <summary>The fee of the last transfer between these accounts: banks charge the same each time.</summary>
    public Task<decimal?> SuggestFeeAsync(Guid fromAccountId, Guid toAccountId, CancellationToken cancellationToken) =>
        transactions.LastFeeAsync(fromAccountId, toAccountId, cancellationToken);

    public async Task UpdateAsync(Guid id, TransactionInput input, CancellationToken cancellationToken)
    {
        var existing = await transactions.GetAsync(id, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Transaction", id);
        existing.ReviseFrom(await BuildAsync(id, input, cancellationToken).ConfigureAwait(false));
        await SetFeeAsync(existing, input, cancellationToken).ConfigureAwait(false);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var existing = await transactions.GetAsync(id, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Transaction", id);
        var files = existing.Attachments.ToList();
        if (await transactions.FeeOfAsync(id, cancellationToken).ConfigureAwait(false) is { } fee)
        {
            transactions.Remove(fee); // the fee goes with its transfer
        }

        transactions.Remove(existing);
        await copies.ForgetAsync(files, cancellationToken).ConfigureAwait(false);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        files.ForEach(attachments.Delete);
    }

    public async Task<TransactionInput> GetForEditAsync(Guid id, CancellationToken cancellationToken)
    {
        var t = await transactions.GetAsync(id, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Transaction", id);
        var fee = t.Kind == TransactionKind.Transfer ? await transactions.FeeOfAsync(id, cancellationToken).ConfigureAwait(false) : null;
        return new TransactionInput(t.Kind, t.OccurredAt, t.Amount.Amount, t.AccountId, t.TargetAccountId, t.TargetAmount?.Amount, t.CategoryId, t.Owner.MemberId, t.Note, t.Description,
            baseCurrency.Is(t.Amount.Currency) ? null : t.AmountInBaseCurrency?.Amount, t.OriginalAmount?.Amount, t.OriginalAmount?.Currency.Code,
            fee is null ? null : Math.Abs(fee.Amount.Amount));
    }

    private async Task<Transaction> BuildAsync(Guid id, TransactionInput input, CancellationToken cancellationToken)
    {
        var account = await accounts.GetAsync(input.AccountId, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Account", input.AccountId);
        var amount = new Money(input.Amount, account.Currency);
        var owner = Ownership.FromNullable(input.OwnerMemberId);

        var transaction = input.Kind switch
        {
            TransactionKind.Expense => Transaction.Expense(id, input.OccurredAt, amount, account.Id, await CategoryAsync(input, CategoryKind.Expense, cancellationToken).ConfigureAwait(false), owner, input.Note),
            TransactionKind.Income => Transaction.Income(id, input.OccurredAt, amount, account.Id, await CategoryAsync(input, CategoryKind.Income, cancellationToken).ConfigureAwait(false), owner, input.Note),
            TransactionKind.Refund => Transaction.Refund(id, input.OccurredAt, amount, account.Id, await CategoryAsync(input, CategoryKind.Expense, cancellationToken).ConfigureAwait(false), owner, input.Note),
            TransactionKind.Transfer => await BuildTransferAsync(id, input, amount, owner, cancellationToken).ConfigureAwait(false),
            TransactionKind.BalanceAdjustment => Transaction.Adjustment(id, input.OccurredAt, amount, account.Id, owner, input.Note),
            _ => throw new DomainException($"Unknown kind {input.Kind}."),
        };

        transaction.ChangeDescription(input.Description);
        await RecordBaseAsync(transaction, account.Currency, input, cancellationToken).ConfigureAwait(false);
        return transaction;
    }

    /// <summary>
    /// Every transaction keeps its base-currency value. In a base-currency account that's the amount, plus what the shop
    /// charged in its currency when paid abroad; in another currency it's what the user typed (the bank's real rate) or
    /// the set rate.
    /// </summary>
    private async Task RecordBaseAsync(Transaction transaction, Currency accountCurrency, TransactionInput input, CancellationToken cancellationToken)
    {
        var amount = Math.Abs(input.Amount);
        if (baseCurrency.Is(accountCurrency))
        {
            transaction.RecordBaseAmount(baseCurrency.Of(amount));
            if (input.PaidCurrency is { Length: > 0 } code && new Currency(code) is var paid && !baseCurrency.Is(paid) && input.PaidAmount is > 0m)
            {
                transaction.RecordOriginalAmount(new Money(input.PaidAmount.Value, paid));
            }

            return;
        }

        if (input.AmountInBase is > 0m)
        {
            transaction.RecordBaseAmount(baseCurrency.Of(input.AmountInBase.Value));
            return;
        }

        var rate = (await rates.ListAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(r => r.Currency == accountCurrency)
            ?? throw new DomainException($"Въведи колко {baseCurrency.Code} е било, или добави курс за {accountCurrency} в Настройки → Валути.");
        transaction.RecordBaseAmount(rate.ToBase(new Money(amount, accountCurrency), baseCurrency.Value));
    }

    private async Task<Transaction> BuildTransferAsync(Guid id, TransactionInput input, Money amount, Ownership owner, CancellationToken cancellationToken)
    {
        var targetId = Required(input.TargetAccountId, "сметка получател");
        var target = await accounts.GetAsync(targetId, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Account", targetId);
        Money? targetAmount = null;
        if (target.Currency != amount.Currency)
        {
            targetAmount = new Money(input.TargetAmount ?? throw new DomainException($"Въведи получената сума в {target.Currency}."), target.Currency);
        }

        return Transaction.Transfer(id, input.OccurredAt, amount, input.AccountId, targetId, owner, input.Note, targetAmount);
    }

    /// <summary>An expense and a refund need an expense category, an income an income category.</summary>
    private async Task<Guid> CategoryAsync(TransactionInput input, CategoryKind kind, CancellationToken cancellationToken)
    {
        var id = Required(input.CategoryId, "категория");
        var category = await categories.GetAsync(id, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Category", id);
        if (category.Kind != kind)
        {
            throw new DomainException(kind == CategoryKind.Expense ? "Избери разходна категория." : "Избери приходна категория.");
        }

        return id;
    }

    /// <summary>Adds, changes or removes the transfer's fee so it matches <paramref name="input"/>.</summary>
    private async Task SetFeeAsync(Transaction transfer, TransactionInput input, CancellationToken cancellationToken)
    {
        var existing = await transactions.FeeOfAsync(transfer.Id, cancellationToken).ConfigureAwait(false);
        if (transfer.Kind != TransactionKind.Transfer || input.Fee is not > 0m)
        {
            if (existing is not null)
            {
                transactions.Remove(existing);
            }

            return;
        }

        var fee = input.Fee.Value;
        var feeInput = input with
        {
            Kind = TransactionKind.Expense,
            Amount = fee,
            TargetAccountId = null,
            TargetAmount = null,
            CategoryId = await FeeCategoryAsync(cancellationToken).ConfigureAwait(false),
            Note = FeeNote,
            Description = null,
            AmountInBase = input.AmountInBase is { } inBase && input.Amount != 0m ? decimal.Round(inBase * fee / input.Amount, 2) : null,
            PaidAmount = null,
            PaidCurrency = null,
        };
        var built = await BuildAsync(existing?.Id ?? Guid.NewGuid(), feeInput, cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            built.MarkAsFeeFor(transfer.Id);
            transactions.Add(built);
        }
        else
        {
            existing.ReviseFrom(built);
        }
    }

    public const string FeeNote = "Такса за превод";

    private static readonly string[] FeeCategoryNames = ["Такси", "Такса", "Банкови такси", "Такси и комисиони", "Комисиони", "Fee", "Fees", "Bank fees"];

    /// <summary>An expense category for fees: one the user already has under a usual name, or a new "Такси".</summary>
    private async Task<Guid> FeeCategoryAsync(CancellationToken cancellationToken)
    {
        var all = await categories.ListAsync(cancellationToken).ConfigureAwait(false);
        if (all.FirstOrDefault(c => c.Kind == CategoryKind.Expense && FeeCategoryNames.Contains(c.Name.Trim(), StringComparer.OrdinalIgnoreCase)) is { } found)
        {
            return found.Id;
        }

        var created = new Category(Guid.NewGuid(), FeeCategoryNames[0], CategoryKind.Expense);
        categories.Add(created);
        return created.Id;
    }

    private static Guid Required(Guid? value, string what) =>
        value is { } id && id != Guid.Empty ? id : throw new DomainException($"Избери {what}.");
}
