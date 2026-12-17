using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Text;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Insurance;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Application.Insurance;

/// <summary>A transfer to the policy after its last statement.</summary>
public sealed record PolicyTransfer(DateOnly On, decimal Amount, string? From);

/// <param name="AccountName">The account the premiums are transferred to; null when none could be found.</param>
/// <param name="StatementTotal">Cash plus fund units at the statement's prices.</param>
/// <param name="Now">The statement plus every transfer after it - what the insurer holds, short of market moves.</param>
/// <param name="PaidInNow">Premiums paid up to the statement plus the transfers after it; null when the statement has no paid-in sum.</param>
/// <param name="WaitingNow">Money not yet invested: the statement's plus the transfers after it.</param>
/// <param name="Statements">Every statement, oldest first, for the policy's history.</param>
public sealed record PolicyMoney(
    Guid PolicyId,
    string? AccountName,
    DateOnly StatementDate,
    decimal StatementTotal,
    IReadOnlyList<PolicyTransfer> TransfersSince,
    decimal Now,
    decimal? PaidInNow,
    decimal WaitingNow,
    IReadOnlyList<PolicyValuation> Statements)
{
    /// <summary>Value above what was paid in, now.</summary>
    public decimal? GainNow => PaidInNow is { } paid ? Now - paid : null;
}

/// <summary>
/// How much money the insurer holds for the policy now. The insurer reports only a yearly statement (or one on
/// request), and premiums are often paid ahead of the schedule - so instead of checking due dates, the app adds the
/// transfers made to the policy's account after the last statement. Fund prices between statements aren't published
/// for these products, so market moves since the statement are not included.
/// The policy's account is of type "Застраховка с инвестиция" and shares a word with the insurer
/// ("Bulstrad" for "Булстрад Живот"), or is the only such account.
/// </summary>
public interface IPolicyPaymentsService
{
    Task<PolicyMoney> CheckAsync(Guid policyId, CancellationToken cancellationToken);

    Task RecordStatementAsync(Guid policyId, PolicyValuation statement, CancellationToken cancellationToken);

    Task RemoveStatementAsync(Guid policyId, DateOnly asOf, CancellationToken cancellationToken);
}

/// <inheritdoc cref="IPolicyPaymentsService"/>
public sealed class PolicyPaymentsService(
    IInsurancePolicyRepository policies, IAccountRepository accounts, ITransactionRepository transactions, TimeZoneInfo timeZone, IUnitOfWork unitOfWork)
    : IPolicyPaymentsService
{
    public async Task<PolicyMoney> CheckAsync(Guid policyId, CancellationToken cancellationToken)
    {
        var policy = await policies.GetAsync(policyId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Policy", policyId);
        var all = await accounts.ListAsync(cancellationToken).ConfigureAwait(false);
        var account = PolicyAccount(policy, all);
        var names = all.ToDictionary(a => a.Id, a => a.Name);
        var statement = policy.Valuation;
        var since = account is null
            ? []
            : (await transactions.ForAccountAsync(account.Id, cancellationToken).ConfigureAwait(false))
                .Where(t => t.Kind == TransactionKind.Transfer && t.TargetAccountId == account.Id && Day(t) > statement.AsOf)
                .OrderBy(t => t.OccurredAt)
                .Select(t => new PolicyTransfer(Day(t), (t.TargetAmount ?? t.Amount).Amount, names.GetValueOrDefault(t.AccountId)))
                .ToList();
        var transferred = since.Sum(t => t.Amount);
        return new PolicyMoney(policy.Id, account?.Name, statement.AsOf, statement.Total, since, statement.Total + transferred,
            statement.PaidIn + transferred, statement.Cash + transferred, policy.Statements);
    }

    /// <summary>Adds the yearly statement (or replaces one of the same date).</summary>
    public async Task RecordStatementAsync(Guid policyId, PolicyValuation statement, CancellationToken cancellationToken)
    {
        var policy = await policies.GetAsync(policyId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Policy", policyId);
        policy.RecordStatement(statement);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task RemoveStatementAsync(Guid policyId, DateOnly asOf, CancellationToken cancellationToken)
    {
        var policy = await policies.GetAsync(policyId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Policy", policyId);
        policy.RemoveStatement(asOf);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static Account? PolicyAccount(InsurancePolicy policy, IReadOnlyList<Account> all)
    {
        var candidates = all.Where(a => a.Type == AccountType.InsuranceInvestment).ToList();
        var insurer = NameWords.Words(policy.Insurer);
        return candidates.FirstOrDefault(a => NameWords.Words(a.Name).Intersect(insurer).Any())
            ?? (candidates.Count == 1 ? candidates[0] : null);
    }

    private DateOnly Day(Transaction t) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(t.OccurredAt, timeZone).DateTime);
}
