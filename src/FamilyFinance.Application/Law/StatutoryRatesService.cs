using FamilyFinance.Application.Abstractions;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Law;

namespace FamilyFinance.Application.Law;

public interface IStatutoryRatesRepository
{
    Task<IReadOnlyList<StatutoryRates>> ListAsync(CancellationToken cancellationToken);

    void Add(StatutoryRates rates);

    void Remove(StatutoryRates rates);
}

/// <summary>Rates are percentages here (14.8), as the laws print them; the domain keeps fractions.</summary>
public sealed record StatutoryRatesInput(DateOnly ValidFrom, decimal MinimumInsurableIncome, decimal PensionsFundPercent,
    decimal EmployeeContributionsPercent, decimal IncomeTaxPercent, decimal MaximumInsurableIncome, string? Source);

public sealed record StatutoryRatesView(Guid Id, StatutoryRatesInput Values, bool InForce);

/// <summary>
/// The yearly law figures (Settings → Законови стойности): kept as data so each year's budget is an edit, not a new
/// version of the app. The set in force today is what payroll estimates and buying back service use.
/// </summary>
public interface IStatutoryRatesService
{
    Task<StatutoryRates> InForceAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<StatutoryRatesView>> ListAsync(CancellationToken cancellationToken);

    Task<Guid> SaveAsync(Guid? id, StatutoryRatesInput input, CancellationToken cancellationToken);

    Task<StatutoryRatesInput> DraftNextAsync(CancellationToken cancellationToken);

    Task DeleteAsync(Guid id, CancellationToken cancellationToken);
}

/// <inheritdoc cref="IStatutoryRatesService"/>
public sealed class StatutoryRatesService(IStatutoryRatesRepository rates, IUnitOfWork unitOfWork, TimeProvider clock) : IStatutoryRatesService
{
    public async Task<StatutoryRates> InForceAsync(CancellationToken cancellationToken) =>
        StatutoryRates.InForce(await rates.ListAsync(cancellationToken).ConfigureAwait(false), Today())
            ?? StatutoryRates.BulgariaDefaults()[^1];

    public async Task<IReadOnlyList<StatutoryRatesView>> ListAsync(CancellationToken cancellationToken)
    {
        var all = await rates.ListAsync(cancellationToken).ConfigureAwait(false);
        var current = StatutoryRates.InForce(all, Today());
        return [.. all.OrderByDescending(r => r.ValidFrom).Select(r => new StatutoryRatesView(r.Id, ToInput(r), r == current))];
    }

    public async Task<Guid> SaveAsync(Guid? id, StatutoryRatesInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var all = await rates.ListAsync(cancellationToken).ConfigureAwait(false);
        if (all.Any(r => r.Id != id && r.ValidFrom == input.ValidFrom))
        {
            throw new DomainException($"Вече има стойности от {input.ValidFrom:dd.MM.yyyy} — промени тях.");
        }

        var existing = id is { } known ? all.FirstOrDefault(r => r.Id == known) ?? throw new NotFoundException("StatutoryRates", known) : null;
        if (existing is null)
        {
            existing = new StatutoryRates(Guid.NewGuid(), input.ValidFrom, input.MinimumInsurableIncome, Fraction(input.PensionsFundPercent),
                Fraction(input.EmployeeContributionsPercent), Fraction(input.IncomeTaxPercent), input.MaximumInsurableIncome, input.Source);
            rates.Add(existing);
        }
        else
        {
            existing.Change(input.ValidFrom, input.MinimumInsurableIncome, Fraction(input.PensionsFundPercent),
                Fraction(input.EmployeeContributionsPercent), Fraction(input.IncomeTaxPercent), input.MaximumInsurableIncome, input.Source);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return existing.Id;
    }

    /// <summary>A new set from today, starting as a copy of the one in force, to correct with the new budget's figures.</summary>
    public async Task<StatutoryRatesInput> DraftNextAsync(CancellationToken cancellationToken) =>
        ToInput(await InForceAsync(cancellationToken).ConfigureAwait(false)) with { ValidFrom = Today(), Source = null };

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var all = await rates.ListAsync(cancellationToken).ConfigureAwait(false);
        var target = all.FirstOrDefault(r => r.Id == id) ?? throw new NotFoundException("StatutoryRates", id);
        if (all.Count == 1)
        {
            throw new DomainException("Това са единствените стойности — промени ги вместо да ги триеш.");
        }

        rates.Remove(target);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static StatutoryRatesInput ToInput(StatutoryRates r) => new(r.ValidFrom, r.MinimumInsurableIncome, r.PensionsFundRate * 100m,
        r.EmployeeContributions * 100m, r.IncomeTax * 100m, r.MaximumInsurableIncome, r.Source);

    private static decimal Fraction(decimal percent) => percent / 100m;

    private DateOnly Today() => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
}
