using FamilyFinance.Application.Insurance;
using FamilyFinance.Application.Queries;

namespace FamilyFinance.Ui.Tests.Unit.Fakes;

/// <summary>Answers with the policies it was given and remembers what it was asked to change.</summary>
internal sealed class FakeInsuranceService : IInsuranceService
{
    public List<InsuranceOverview> Overviews { get; } = [];

    public Dictionary<Guid, InsurancePolicyInput> Policies { get; } = [];

    /// <summary>Thrown by every change, as the domain throws when a rule is broken.</summary>
    public Exception? RejectChanges { get; set; }

    public List<InsurancePolicyInput> Created { get; } = [];

    public List<(Guid Id, InsurancePolicyInput Input)> Updated { get; } = [];

    public List<Guid> Deleted { get; } = [];

    public Task<IReadOnlyList<InsuranceOverview>> GetOverviewAsync(OwnerFilter filter, DateOnly today, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<InsuranceOverview>>([.. Overviews]);

    public Task<InsurancePolicyInput> GetForEditAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Policies[id]);

    public Task<Guid> CreateAsync(InsurancePolicyInput i, CancellationToken cancellationToken)
    {
        ThrowIfRejected();
        Created.Add(i);
        return Task.FromResult(Guid.NewGuid());
    }

    public Task UpdateAsync(Guid id, InsurancePolicyInput i, CancellationToken cancellationToken)
    {
        ThrowIfRejected();
        Updated.Add((id, i));
        return Task.CompletedTask;
    }

    public Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        ThrowIfRejected();
        Deleted.Add(id);
        return Task.CompletedTask;
    }

    private void ThrowIfRejected()
    {
        if (RejectChanges is { } error)
        {
            throw error;
        }
    }
}
