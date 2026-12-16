using FamilyFinance.Application.Abstractions;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;

namespace FamilyFinance.Application.Accounts;

/// <param name="CurrentBalance">What the bank shows today; null keeps the balance as computed.</param>
/// <param name="InterestRate">Yearly interest in percent, for a loan.</param>
public sealed record AccountInput(string Name, AccountType Type, string Currency, Guid? OwnerMemberId, decimal? CurrentBalance, bool IsEmergencyFund, decimal? InterestRate = null, bool IsPrivate = false);

/// <summary>Accounts: create, change, archive and the balance as the records make it.</summary>
public interface IAccountService
{
    Task<Guid> CreateAsync(AccountInput input, CancellationToken cancellationToken);

    Task UpdateAsync(Guid id, AccountInput input, CancellationToken cancellationToken);

    Task ArchiveAsync(Guid id, CancellationToken cancellationToken);

    Task<Money> BalanceAsync(Account account, CancellationToken cancellationToken);
}

/// <inheritdoc cref="IAccountService"/>
public sealed class AccountService(IAccountRepository accounts, ITransactionRepository transactions, IUnitOfWork unitOfWork) : IAccountService
{
    public async Task<Guid> CreateAsync(AccountInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        await EnsureNameIsFreeAsync(input.Name, Ownership.FromNullable(input.OwnerMemberId), except: null, cancellationToken).ConfigureAwait(false);
        var currency = new Currency(input.Currency);
        var account = new Account(Guid.NewGuid(), input.Name, input.Type, currency, Ownership.FromNullable(input.OwnerMemberId), new Money(input.CurrentBalance ?? 0m, currency));
        account.MarkAsEmergencyFund(input.IsEmergencyFund);
        account.MarkAsPrivate(input.IsPrivate);
        account.SetInterestRate(input.InterestRate);
        accounts.Add(account);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return account.Id;
    }

    public async Task UpdateAsync(Guid id, AccountInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var account = await accounts.GetAsync(id, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Account", id);
        await EnsureNameIsFreeAsync(input.Name, Ownership.FromNullable(input.OwnerMemberId), except: id, cancellationToken).ConfigureAwait(false);
        account.Rename(input.Name);
        account.ChangeType(input.Type);
        account.ChangeOwner(Ownership.FromNullable(input.OwnerMemberId));
        account.MarkAsEmergencyFund(input.IsEmergencyFund);
        account.MarkAsPrivate(input.IsPrivate);
        account.SetInterestRate(input.InterestRate);
        if (input.CurrentBalance is { } actual)
        {
            await ReconcileAsync(account, actual, cancellationToken).ConfigureAwait(false);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task ArchiveAsync(Guid id, CancellationToken cancellationToken)
    {
        var account = await accounts.GetAsync(id, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Account", id);
        account.Archive();
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<Money> BalanceAsync(Account account, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);
        var history = await transactions.ForAccountAsync(account.Id, cancellationToken).ConfigureAwait(false);
        return BalanceCalculator.BalanceOf(account, history);
    }

    /// <summary>Adjusts the opening balance so the account shows <paramref name="actual"/> today. Liabilities are entered as a positive debt.</summary>
    internal async Task ReconcileAsync(Account account, decimal actual, CancellationToken cancellationToken)
    {
        var signed = account.IsLiability ? -Math.Abs(actual) : actual;
        account.ReconcileTo(new Money(signed, account.Currency), await BalanceAsync(account, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Names are per owner: each person can have their own „Кеш“ or „Revolut“, and the shared accounts are one more
    /// owner. Only a second account of the same owner with the same name is refused.
    /// </summary>
    private async Task EnsureNameIsFreeAsync(string name, Ownership owner, Guid? except, CancellationToken cancellationToken)
    {
        var wanted = name?.Trim() ?? string.Empty;
        var taken = (await accounts.ListAsync(cancellationToken).ConfigureAwait(false))
            .Any(a => a.Id != except && a.Owner == owner && string.Equals(a.Name.Trim(), wanted, StringComparison.OrdinalIgnoreCase));
        if (taken)
        {
            throw new DomainException(owner.IsShared
                ? $"Вече има обща сметка „{wanted}“. Дай ѝ различно име."
                : $"Този човек вече има сметка „{wanted}“. Дай ѝ различно име.");
        }
    }
}
