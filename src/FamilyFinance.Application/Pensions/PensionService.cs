using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Payroll;
using FamilyFinance.Domain.Pensions;

namespace FamilyFinance.Application.Pensions;

public sealed record PensionProfileInput(Guid? OwnerMemberId, DateOnly RetirementDate, int RequiredServiceYears, StatePensionData State, SecondPillarData? SecondPillar);

/// <param name="MonthlyContribution">Gross monthly contribution (employee + employer) before the fund's fee.</param>
/// <param name="ContributionSource">Where the contribution comes from, shown next to it.</param>
public sealed record SecondPillarView(
    string Fund,
    DateOnly AsOf,
    decimal Balance,
    decimal MonthlyContribution,
    decimal FeePercent,
    string ContributionSource,
    int PayoutYears,
    IReadOnlyList<SecondPillarEstimate> Scenarios);

/// <param name="KeepCoefficient">State pension if the coefficient stays as NOI reports it today.</param>
/// <param name="CurrentTrend">State pension if every future month earns like the latest payslip (null without a payslip).</param>
public sealed record PensionOverview(
    Guid ProfileId,
    Guid? OwnerMemberId,
    DateOnly StateAsOf,
    DateOnly RetirementDate,
    int MonthsToRetirement,
    int ServiceNowMonths,
    int ServiceAtRetirementMonths,
    int RequiredServiceYears,
    int ShortfallMonths,
    DateOnly FullServiceDate,
    decimal NationalAverageIncome,
    decimal IndividualCoefficient,
    decimal Reduction,
    decimal AccrualPercentPerYear,
    StatePensionEstimate Today,
    StatePensionEstimate KeepCoefficient,
    decimal? CurrentIncomeRatio,
    StatePensionEstimate? CurrentTrend,
    SecondPillarView? SecondPillar);

/// <summary>Retirement projections for a member: I pillar from NOI data, II pillar from the УПФ account and the latest payslip.</summary>
public interface IPensionService
{
    Task<IReadOnlyList<PensionOverview>> GetOverviewAsync(OwnerFilter filter, CancellationToken cancellationToken);

    Task<PensionProfileInput> GetForEditAsync(Guid id, CancellationToken cancellationToken);

    Task<Guid> CreateAsync(PensionProfileInput input, CancellationToken cancellationToken);

    Task UpdateAsync(Guid id, PensionProfileInput input, CancellationToken cancellationToken);

    Task DeleteAsync(Guid id, CancellationToken cancellationToken);
}

/// <inheritdoc cref="IPensionService"/>
public sealed class PensionService(IPensionProfileRepository profiles, IPayslipRepository payslips, IUnitOfWork unitOfWork) : IPensionService
{
    /// <summary>Real (after-inflation, after-fee) yearly returns used as scenarios — assumptions, not forecasts.</summary>
    public static readonly IReadOnlyList<decimal> RealReturnScenarios = [2.0m, 3.5m, 5.0m];

    public async Task<IReadOnlyList<PensionOverview>> GetOverviewAsync(OwnerFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var slips = await payslips.ListAsync(cancellationToken).ConfigureAwait(false);
        return (await profiles.ListAsync(cancellationToken).ConfigureAwait(false))
            .Where(p => filter.Matches(p.Owner))
            .Select(p => Project(p, slips.Where(s => s.Owner == p.Owner).OrderBy(s => s.Year).ThenBy(s => s.Month).LastOrDefault()))
            .ToList();
    }

    public async Task<PensionProfileInput> GetForEditAsync(Guid id, CancellationToken cancellationToken)
    {
        var p = await FindAsync(id, cancellationToken).ConfigureAwait(false);
        return new PensionProfileInput(p.Owner.MemberId, p.RetirementDate, p.RequiredServiceYears, p.State, p.SecondPillar);
    }

    public async Task<Guid> CreateAsync(PensionProfileInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var profile = new PensionProfile(Guid.NewGuid(), Ownership.FromNullable(input.OwnerMemberId), input.RetirementDate, input.RequiredServiceYears, input.State, input.SecondPillar);
        profiles.Add(profile);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return profile.Id;
    }

    public async Task UpdateAsync(Guid id, PensionProfileInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var profile = await FindAsync(id, cancellationToken).ConfigureAwait(false);
        profile.ChangeOwner(Ownership.FromNullable(input.OwnerMemberId));
        profile.Update(input.RetirementDate, input.RequiredServiceYears, input.State, input.SecondPillar);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        profiles.Remove(await FindAsync(id, cancellationToken).ConfigureAwait(false));
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static PensionOverview Project(PensionProfile p, Payslip? latest)
    {
        var shortfall = PensionCalculator.ServiceShortfallInMonths(p);
        decimal? ratio = latest is null ? null : decimal.Round(latest.InsurableIncome / p.State.NationalAverageIncome, 4);
        var trend = ratio is { } r ? PensionCalculator.StatePensionAtRetirement(p, PensionCalculator.ProjectedCoefficient(p, r)) : null;

        return new PensionOverview(
            p.Id,
            p.Owner.MemberId,
            p.State.AsOf,
            p.RetirementDate,
            PensionCalculator.MonthsBetween(p.State.AsOf, p.RetirementDate),
            p.State.ServiceInMonths,
            PensionCalculator.ServiceAtRetirementInMonths(p),
            p.RequiredServiceYears,
            shortfall,
            p.RetirementDate.AddMonths(shortfall),
            p.State.NationalAverageIncome,
            p.State.IndividualCoefficient,
            p.State.Reduction,
            p.State.AccrualPercentPerYear,
            PensionCalculator.StatePensionToday(p.State),
            PensionCalculator.StatePensionAtRetirement(p, p.State.IndividualCoefficient),
            ratio,
            trend,
            SecondPillar(p, latest));
    }

    private static SecondPillarView? SecondPillar(PensionProfile p, Payslip? latest)
    {
        if (p.SecondPillar is not { } pillar)
        {
            return null;
        }

        var contribution = latest is null
            ? 0m
            : (latest.Withheld(PayPurpose.SecondPillarPension) + latest.EmployerPaid(PayPurpose.SecondPillarPension)).Amount;
        var source = latest is null
            ? "няма фиш — без нови вноски"
            : $"по фиша за {latest.Month:00}.{latest.Year}: твои + на работодателя";
        var scenarios = RealReturnScenarios.Select(r => PensionCalculator.SecondPillarAtRetirement(p, contribution, r)).ToList();
        return new SecondPillarView(pillar.Fund, pillar.AsOf, pillar.Balance, contribution, pillar.FeePercent, source, pillar.PayoutYears, scenarios);
    }

    private async Task<PensionProfile> FindAsync(Guid id, CancellationToken cancellationToken) =>
        await profiles.GetAsync(id, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Pension profile", id);
}
