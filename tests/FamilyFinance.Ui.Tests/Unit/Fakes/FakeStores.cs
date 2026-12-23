using FamilyFinance.Application.Receipts;

namespace FamilyFinance.Ui.Tests.Unit.Fakes;

/// <summary>The stores the test gives; remembers which were given one name.</summary>
internal sealed class FakeStores : IStoreQueries, IStoreNameService
{
    public List<StoreSummary> Stores { get; } = [];

    public List<(IReadOnlyCollection<Guid> Ids, string Name)> Named { get; } = [];

    /// <summary>Thrown instead of saving, when set.</summary>
    public Exception? Failure { get; set; }

    public Guid Add(string name, int receipts, params string[] otherNames)
    {
        var id = Guid.NewGuid();
        Stores.Add(new StoreSummary(id, name, receipts, receipts == 0 ? null : new DateOnly(2026, 12, 1), otherNames));
        return id;
    }

    public Task<IReadOnlyList<StoreSummary>> ListAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<StoreSummary>>([.. Stores]);

    public Task UseNameAsync(IReadOnlyCollection<Guid> storeIds, string name, CancellationToken cancellationToken)
    {
        if (Failure is not null)
        {
            return Task.FromException(Failure);
        }

        Named.Add((storeIds, name));
        return Task.CompletedTask;
    }
}
