using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Payroll;

namespace FamilyFinance.Application.Payroll;

public sealed record IncomeSourceInput(string Name, Guid? OwnerMemberId, decimal NetMonthly, decimal? GrossMonthly);

/// <param name="Gross">Known gross, or the estimate when <paramref name="IsGrossEstimated"/>; null when neither is possible.</param>
public sealed record IncomeSourceView(Guid Id, string Name, Guid? OwnerMemberId, decimal NetMonthly, decimal? Gross, bool IsGrossEstimated);

/// <summary>Regular incomes known only by their net (e.g. the spouse's salary): CRUD and the gross estimate.</summary>
public interface IIncomeSourceService
{
    Task<IReadOnlyList<IncomeSourceView>> ListAsync(OwnerFilter filter, CancellationToken cancellationToken);

    Task<IncomeSourceInput> GetForEditAsync(Guid id, CancellationToken cancellationToken);

    Task<Guid> CreateAsync(IncomeSourceInput input, CancellationToken cancellationToken);

    Task UpdateAsync(Guid id, IncomeSourceInput input, CancellationToken cancellationToken);

    Task DeleteAsync(Guid id, CancellationToken cancellationToken);
}

/// <inheritdoc cref="IIncomeSourceService"/>
public sealed class IncomeSourceService(IIncomeSourceRepository sources, Law.IStatutoryRatesService statutory, IUnitOfWork unitOfWork)
    : IIncomeSourceService
{
    public async Task<IReadOnlyList<IncomeSourceView>> ListAsync(OwnerFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var rates = (await statutory.InForceAsync(cancellationToken).ConfigureAwait(false)).Employee;
        return (await sources.ListAsync(cancellationToken).ConfigureAwait(false))
            .Where(s => s.IsActive && filter.Matches(s.Owner))
            .Select(s => ToView(s, rates))
            .ToList();
    }

    public async Task<IncomeSourceInput> GetForEditAsync(Guid id, CancellationToken cancellationToken)
    {
        var s = await FindAsync(id, cancellationToken).ConfigureAwait(false);
        return new IncomeSourceInput(s.Name, s.Owner.MemberId, s.NetMonthly, s.GrossMonthly);
    }

    public async Task<Guid> CreateAsync(IncomeSourceInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var source = new IncomeSource(Guid.NewGuid(), input.Name, Ownership.FromNullable(input.OwnerMemberId), input.NetMonthly, input.GrossMonthly);
        sources.Add(source);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return source.Id;
    }

    public async Task UpdateAsync(Guid id, IncomeSourceInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var source = await FindAsync(id, cancellationToken).ConfigureAwait(false);
        source.Rename(input.Name);
        source.ChangeOwner(Ownership.FromNullable(input.OwnerMemberId));
        source.ChangeAmounts(input.NetMonthly, input.GrossMonthly);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        sources.Remove(await FindAsync(id, cancellationToken).ConfigureAwait(false));
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static IncomeSourceView ToView(IncomeSource s, EmployeeRates rates)
    {
        var estimate = s.GrossMonthly is null ? NetToGrossEstimator.Estimate(s.NetMonthly, rates) : null;
        return new IncomeSourceView(s.Id, s.Name, s.Owner.MemberId, s.NetMonthly, s.GrossMonthly ?? estimate, s.GrossMonthly is null && estimate is not null);
    }

    private async Task<IncomeSource> FindAsync(Guid id, CancellationToken cancellationToken) =>
        await sources.GetAsync(id, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Income source", id);
}
