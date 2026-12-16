using FamilyFinance.Application.Payroll;
using FamilyFinance.Application.Queries;

namespace FamilyFinance.Ui.Tests.Unit.Fakes;

/// <summary>Keeps regular incomes in memory and remembers what it was asked to change.</summary>
internal sealed class FakeIncomeSourceService : IIncomeSourceService
{
    public Dictionary<Guid, IncomeSourceInput> Sources { get; } = [];

    public List<IncomeSourceInput> Created { get; } = [];

    public List<(Guid Id, IncomeSourceInput Input)> Updated { get; } = [];

    public List<Guid> Deleted { get; } = [];

    public Task<IReadOnlyList<IncomeSourceView>> ListAsync(OwnerFilter filter, CancellationToken cancellationToken) =>
        throw new NotSupportedException("The editor does not list incomes.");

    public Task<IncomeSourceInput> GetForEditAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Sources[id]);

    public Task<Guid> CreateAsync(IncomeSourceInput input, CancellationToken cancellationToken)
    {
        Created.Add(input);
        return Task.FromResult(Guid.NewGuid());
    }

    public Task UpdateAsync(Guid id, IncomeSourceInput input, CancellationToken cancellationToken)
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
