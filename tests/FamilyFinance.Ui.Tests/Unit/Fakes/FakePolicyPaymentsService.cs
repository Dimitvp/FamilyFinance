using FamilyFinance.Application.Insurance;
using FamilyFinance.Domain.Insurance;

namespace FamilyFinance.Ui.Tests.Unit.Fakes;

/// <summary>Answers with the money it was given per policy and remembers the statements recorded and removed.</summary>
internal sealed class FakePolicyPaymentsService : IPolicyPaymentsService
{
    public Dictionary<Guid, PolicyMoney> Money { get; } = [];

    public List<Guid> Checked { get; } = [];

    /// <summary>Thrown when a statement is recorded, as the domain throws when a rule is broken.</summary>
    public Exception? RejectStatements { get; set; }

    public List<(Guid PolicyId, PolicyValuation Statement)> Recorded { get; } = [];

    public List<(Guid PolicyId, DateOnly AsOf)> Removed { get; } = [];

    public Task<PolicyMoney> CheckAsync(Guid policyId, CancellationToken cancellationToken)
    {
        Checked.Add(policyId);
        return Task.FromResult(Money[policyId]);
    }

    public Task RecordStatementAsync(Guid policyId, PolicyValuation statement, CancellationToken cancellationToken)
    {
        if (RejectStatements is { } error)
        {
            throw error;
        }

        Recorded.Add((policyId, statement));
        return Task.CompletedTask;
    }

    public Task RemoveStatementAsync(Guid policyId, DateOnly asOf, CancellationToken cancellationToken)
    {
        Removed.Add((policyId, asOf));
        return Task.CompletedTask;
    }
}
