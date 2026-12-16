using FamilyFinance.Application.Law;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Law;

namespace FamilyFinance.Ui.Tests.Unit.Fakes;

/// <summary>Keeps the yearly law figures in memory, the newest first, and can refuse a save as the domain does.</summary>
internal sealed class FakeStatutoryRatesService : IStatutoryRatesService
{
    public List<StatutoryRatesView> Views { get; } = [];

    public StatutoryRatesInput Draft { get; set; } = Rates(new DateOnly(2027, 1, 1));

    /// <summary>Thrown by a save, as the domain throws when a rule is broken.</summary>
    public DomainException? RejectSave { get; set; }

    public List<Guid> Deleted { get; } = [];

    public Task<StatutoryRates> InForceAsync(CancellationToken cancellationToken) =>
        throw new NotSupportedException("The settings do not ask for the figures in force.");

    public Task<IReadOnlyList<StatutoryRatesView>> ListAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<StatutoryRatesView>>([.. Views]);

    public Task<Guid> SaveAsync(Guid? id, StatutoryRatesInput input, CancellationToken cancellationToken)
    {
        if (RejectSave is { } error)
        {
            throw error;
        }

        var saved = id ?? Guid.NewGuid();
        Views.RemoveAll(v => v.Id == saved);
        Views.Insert(0, new StatutoryRatesView(saved, input, InForce: false));
        return Task.FromResult(saved);
    }

    public Task<StatutoryRatesInput> DraftNextAsync(CancellationToken cancellationToken) => Task.FromResult(Draft);

    public Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        Deleted.Add(id);
        Views.RemoveAll(v => v.Id == id);
        return Task.CompletedTask;
    }

    public static StatutoryRatesInput Rates(DateOnly validFrom) => new(validFrom, 1077m, 14.8m, 13.78m, 10m, 4130m, "ЗБДОО");
}
