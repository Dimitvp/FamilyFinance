using FamilyFinance.Application.Abstractions;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Application.IncomeReview;

/// <summary>An existing item (Id) or one to create on apply (NewName), e.g. a loan account or the treasurer's income category.</summary>
public sealed record ChoiceRef(Guid? Id, string? NewName)
{
    public static ChoiceRef None { get; } = new(null, null);

    public static ChoiceRef Existing(Guid id) => new(id, null);

    public static ChoiceRef New(string name) => new(null, name);
}

/// <param name="Category">Expense category for a refund, income category when kept as income.</param>
/// <param name="Account">Account the money really came from: ours for money held for others, the loan account for a loan.</param>
public sealed record IncomeReviewRow(
    Guid TransactionId,
    DateTimeOffset OccurredAt,
    string? Note,
    Money Amount,
    string AccountName,
    string? CategoryName,
    IncomeTreatment Suggested,
    ChoiceRef Category,
    ChoiceRef Account);

public sealed record IncomeDecision(Guid TransactionId, IncomeTreatment Treatment, ChoiceRef Category, ChoiceRef Account);

/// <summary>Turns recorded incomes that are not income (refunds, other people's money, loans) into what they are.</summary>
public interface IIncomeReviewService
{
    /// <summary>Incomes outside salary categories, newest first, each with a suggestion.</summary>
    Task<IReadOnlyList<IncomeReviewRow>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Applies the decisions; returns how many records changed.</summary>
    Task<int> ApplyAsync(IReadOnlyList<IncomeDecision> decisions, CancellationToken cancellationToken);
}

/// <summary>
/// Goes through recorded incomes and turns the ones that are not income (refunds, other people's money, loans)
/// into what they are. Records keep their id and import reference, so a later import does not bring them back.
/// </summary>
public sealed class IncomeReviewService(
    ITransactionRepository transactions,
    IAccountRepository accounts,
    ICategoryRepository categories,
    IUnitOfWork unitOfWork) : IIncomeReviewService
{
    /// <summary>Incomes outside salary categories, newest first, each with a suggestion.</summary>
    public async Task<IReadOnlyList<IncomeReviewRow>> ListAsync(CancellationToken cancellationToken)
    {
        var allAccounts = await accounts.ListAsync(cancellationToken).ConfigureAwait(false);
        var allCategories = await categories.ListAsync(cancellationToken).ConfigureAwait(false);
        var accountNames = allAccounts.ToDictionary(a => a.Id, a => a.Name);
        var categoryById = allCategories.ToDictionary(c => c.Id);
        var payer = DefaultPayer(allAccounts);

        return (await transactions.ListIncomesAsync(cancellationToken).ConfigureAwait(false))
            .Where(t => t.CategoryId is not { } c || categoryById.GetValueOrDefault(c)?.BudgetGroup != BudgetGroup.Salary)
            .OrderByDescending(t => t.OccurredAt)
            .Select(t =>
            {
                var guess = IncomeClassifier.Guess(t.Note);
                var current = t.CategoryId is { } c ? categoryById.GetValueOrDefault(c) : null;
                return new IncomeReviewRow(
                    t.Id,
                    t.OccurredAt,
                    t.Note,
                    t.Amount,
                    accountNames.GetValueOrDefault(t.AccountId, "?"),
                    current?.Name,
                    guess.Treatment,
                    SuggestCategory(guess, current, allCategories),
                    guess.Treatment switch
                    {
                        IncomeTreatment.HeldForOthers when payer is not null && payer.Id != t.AccountId => ChoiceRef.Existing(payer.Id),
                        IncomeTreatment.Loan => SuggestLoanAccount(guess.Hint!, allAccounts),
                        _ => ChoiceRef.None,
                    });
            })
            .ToList();
    }

    public async Task<int> ApplyAsync(IReadOnlyList<IncomeDecision> decisions, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(decisions);
        var created = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        var changed = 0;
        foreach (var decision in decisions)
        {
            var t = await transactions.GetAsync(decision.TransactionId, cancellationToken).ConfigureAwait(false)
                ?? throw new NotFoundException("Transaction", decision.TransactionId);
            if (t.Kind != TransactionKind.Income)
            {
                continue;
            }

            switch (decision.Treatment)
            {
                case IncomeTreatment.KeepIncome when decision.Category != ChoiceRef.None:
                    t.Recategorize(await CategoryAsync(decision.Category, CategoryKind.Income, BudgetGroup.Other, created, cancellationToken).ConfigureAwait(false));
                    break;
                case IncomeTreatment.KeepIncome:
                    continue;
                case IncomeTreatment.Refund:
                    var expenseCategory = await CategoryAsync(decision.Category, CategoryKind.Expense, BudgetGroup.Other, created, cancellationToken).ConfigureAwait(false);
                    Revise(t, Transaction.Refund(t.Id, t.OccurredAt, t.Amount, t.AccountId, expenseCategory, t.Owner, t.Note));
                    break;
                case IncomeTreatment.BalanceAdjustment:
                    Revise(t, Transaction.Adjustment(t.Id, t.OccurredAt, t.Amount, t.AccountId, t.Owner, t.Note));
                    break;
                case IncomeTreatment.HeldForOthers:
                case IncomeTreatment.Loan:
                    var from = await SourceAccountAsync(decision, t, created, cancellationToken).ConfigureAwait(false);
                    if (from.Currency != t.Amount.Currency)
                    {
                        throw new DomainException($"„{from.Name}“ е в {from.Currency}, а сумата е в {t.Amount.Currency}.");
                    }

                    Revise(t, Transaction.Transfer(t.Id, t.OccurredAt, t.Amount, from.Id, t.AccountId, t.Owner, t.Note));
                    break;
                default:
                    throw new DomainException($"Unknown treatment {decision.Treatment}.");
            }

            changed++;
        }

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return changed;
    }

    /// <summary>
    /// The account bills are most likely paid from (other people's money is returned for those payments): a card,
    /// otherwise a current account. Only a suggestion; the person picks the account in the review.
    /// </summary>
    private static Account? DefaultPayer(IReadOnlyList<Account> all) =>
        all.FirstOrDefault(a => a.Type is AccountType.Card)
        ?? all.FirstOrDefault(a => a.Type is AccountType.BankCurrent);

    private static ChoiceRef SuggestCategory(IncomeGuess guess, Category? current, IReadOnlyList<Category> all)
    {
        switch (guess.Treatment)
        {
            case IncomeTreatment.Refund:
                var match = all.Where(c => c.Kind == CategoryKind.Expense)
                    .OrderBy(c => c.ParentId is null ? 0 : 1)
                    .FirstOrDefault(c => c.Name.Contains(guess.Hint ?? "Other", StringComparison.OrdinalIgnoreCase));
                return match is null ? ChoiceRef.None : ChoiceRef.Existing(match.Id);
            case IncomeTreatment.KeepIncome when guess.Hint is { } name:
                var existing = all.FirstOrDefault(c => c.Kind == CategoryKind.Income && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
                return existing is null ? ChoiceRef.New(name) : existing.Id == current?.Id ? ChoiceRef.None : ChoiceRef.Existing(existing.Id);
            default:
                return ChoiceRef.None;
        }
    }

    private static ChoiceRef SuggestLoanAccount(string lender, IReadOnlyList<Account> all)
    {
        var name = LoanAccountName(lender);
        var existing = all.FirstOrDefault(a => a.Type == AccountType.Loan && string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));
        return existing is null ? ChoiceRef.New(name) : ChoiceRef.Existing(existing.Id);
    }

    private static string LoanAccountName(string lender) => $"Заем от {lender}";

    private async Task<Guid> CategoryAsync(ChoiceRef choice, CategoryKind kind, BudgetGroup group, Dictionary<string, Guid> created, CancellationToken cancellationToken)
    {
        if (choice.Id is { } id)
        {
            var category = await categories.GetAsync(id, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Category", id);
            return category.Kind == kind ? id : throw new DomainException($"„{category.Name}“ е от друг вид категория.");
        }

        var name = choice.NewName ?? throw new DomainException("Избери категория.");
        if (!created.TryGetValue(name, out var newId))
        {
            var category = new Category(Guid.NewGuid(), name, kind, budgetGroup: group);
            categories.Add(category);
            created[name] = newId = category.Id;
        }

        return newId;
    }

    private async Task<Account> SourceAccountAsync(IncomeDecision decision, Transaction income, Dictionary<string, Guid> created, CancellationToken cancellationToken)
    {
        if (decision.Account.Id is { } id)
        {
            return id == income.AccountId
                ? throw new DomainException("Парите не може да идват от същата сметка, в която са постъпили.")
                : await accounts.GetAsync(id, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Account", id);
        }

        var name = decision.Account.NewName ?? throw new DomainException("Избери от коя сметка са парите.");
        if (created.TryGetValue(name, out var existingId))
        {
            return (await accounts.GetAsync(existingId, cancellationToken).ConfigureAwait(false))!;
        }

        var loan = new Account(Guid.NewGuid(), name, AccountType.Loan, income.Amount.Currency, income.Owner, Money.Zero(income.Amount.Currency));
        accounts.Add(loan);
        created[name] = loan.Id;
        return loan;
    }

    /// <summary>Changes what the record is but keeps its description, EUR amount and import reference.</summary>
    private static void Revise(Transaction existing, Transaction revised)
    {
        revised.ChangeDescription(existing.Description);
        if (existing.AmountInBaseCurrency is { } eur)
        {
            revised.RecordBaseAmount(eur);
        }

        existing.ReviseFrom(revised);
    }
}
