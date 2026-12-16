using FamilyFinance.Application.Pensions;
using FamilyFinance.Application.Queries;

namespace FamilyFinance.Ui.Tests.Unit.Fakes;

/// <summary>Keeps pension profiles in memory and remembers what it was asked to change.</summary>
internal sealed class FakePensionService : IPensionService
{
    public Dictionary<Guid, PensionProfileInput> Profiles { get; } = [];

    public List<PensionProfileInput> Created { get; } = [];

    public List<(Guid Id, PensionProfileInput Input)> Updated { get; } = [];

    public List<Guid> Deleted { get; } = [];

    public Task<IReadOnlyList<PensionOverview>> GetOverviewAsync(OwnerFilter filter, CancellationToken cancellationToken) =>
        throw new NotSupportedException("The editor does not read the overview.");

    public Task<PensionProfileInput> GetForEditAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Profiles[id]);

    public Task<Guid> CreateAsync(PensionProfileInput input, CancellationToken cancellationToken)
    {
        Created.Add(input);
        return Task.FromResult(Guid.NewGuid());
    }

    public Task UpdateAsync(Guid id, PensionProfileInput input, CancellationToken cancellationToken)
    {
        Updated.Add((id, input));
        return Task.CompletedTask;
    }

    public Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        Deleted.Add(id);
        return Task.CompletedTask;
    }
}
