using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Accounts;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;

namespace FamilyFinance.Ui.Tests.Unit.Fakes;

/// <summary>Accounts kept in memory, each with the balance the records would give it.</summary>
internal sealed class FakeAccounts : IAccountRepository, IAccountService
{
    private readonly Dictionary<Guid, (Account Account, decimal Balance)> _accounts = [];

    public List<AccountInput> Created { get; } = [];

    public List<(Guid Id, AccountInput Input)> Updated { get; } = [];

    public List<Guid> Archived { get; } = [];

    public void Add(Account account, decimal balance) => _accounts[account.Id] = (account, balance);

    public Task<IReadOnlyList<Account>> ListAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Account>>([.. _accounts.Values.Select(a => a.Account)]);

    public Task<Account?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(_accounts.TryGetValue(id, out var a) ? a.Account : null);

    void IAccountRepository.Add(Account account) => throw new NotSupportedException("The view models add through the service.");

    public void Remove(Account account) => throw new NotSupportedException("The view models delete through the deletion service.");

    public Task<Money> BalanceAsync(Account account, CancellationToken cancellationToken) =>
        Task.FromResult(new Money(_accounts[account.Id].Balance, account.Currency));

    public Task<Guid> CreateAsync(AccountInput input, CancellationToken cancellationToken)
    {
        Created.Add(input);
        return Task.FromResult(Guid.NewGuid());
    }

    public Task UpdateAsync(Guid id, AccountInput input, CancellationToken cancellationToken)
    {
        Updated.Add((id, input));
        return Task.CompletedTask;
    }

    public Task ArchiveAsync(Guid id, CancellationToken cancellationToken)
    {
        Archived.Add(id);
        return Task.CompletedTask;
    }
}
