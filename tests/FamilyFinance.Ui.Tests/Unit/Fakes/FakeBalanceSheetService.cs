using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Reports;

namespace FamilyFinance.Ui.Tests.Unit.Fakes;

/// <summary>Keeps hand-valued assets in memory and remembers what it was asked to save or delete.</summary>
internal sealed class FakeBalanceSheetService : IBalanceSheetService
{
    public Dictionary<Guid, AssetInput> Assets { get; } = [];

    public List<(Guid? Id, AssetInput Input)> Saved { get; } = [];

    public List<Guid> Deleted { get; } = [];

    public Task<BalanceSheet> GetAsync(OwnerFilter filter, DateOnly today, CancellationToken cancellationToken) =>
        throw new NotSupportedException("The asset editor does not read the balance sheet.");

    public Task<Guid> SaveAssetAsync(Guid? id, AssetInput input, CancellationToken cancellationToken)
    {
        Saved.Add((id, input));
        return Task.FromResult(id ?? Guid.NewGuid());
    }

    public Task<AssetInput> GetAssetAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Assets[id]);

    public Task DeleteAssetAsync(Guid id, CancellationToken cancellationToken)
    {
        Deleted.Add(id);
        return Task.CompletedTask;
    }
}
