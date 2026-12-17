using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Insurance;

namespace FamilyFinance.Application.Insurance;

public sealed record InsurancePolicyInput(
    Guid? OwnerMemberId,
    string Number,
    string Insurer,
    DateOnly Start,
    int TermYears,
    decimal Instalment,
    int InstalmentsPerYear,
    decimal SumInsured,
    PolicyTerms Terms,
    PolicyValuation Valuation);

/// <param name="Policy">Projection of the policy to its end date at the scenario's return.</param>
/// <param name="Alternative">Surrender today and put the surrender value and the same instalments in an index ETF.</param>
public sealed record PolicyScenario(decimal AnnualReturnPercent, PolicyProjection Policy, decimal Alternative);

/// <param name="InstalmentsPaid">Instalments due by today according to the policy's schedule.</param>
/// <param name="FeeChange">Surrender at the start of the next insurance year, when the surrender fee or admin fee drops; null if nothing changes.</param>
public sealed record InsuranceOverview(
    Guid Id,
    Guid? OwnerMemberId,
    string Number,
    string Insurer,
    DateOnly Start,
    DateOnly End,
    decimal SumInsured,
    decimal Instalment,
    int InstalmentsPerYear,
    int TotalInstalments,
    int InsuranceYear,
    int InstalmentsPaid,
    decimal Paid,
    decimal PaidByValuation,
    decimal Remaining,
    PolicyValuation Valuation,
    decimal AdminFeeNowPercent,
    decimal AdminFeeLaterPercent,
    int EarlyYears,
    SurrenderEstimate SurrenderToday,
    SurrenderEstimate? FeeChange,
    PolicyProjection? UntilFeeChange,
    IReadOnlyList<PolicyScenario> Scenarios,
    string AlternativeName,
    decimal AlternativeTerPercent,
    decimal YearlyFixedFee = 0m);

/// <summary>Unit-linked life policies: what is paid, what is left, what it is worth today, on surrender and at the end.</summary>
public interface IInsuranceService
{
    Task<IReadOnlyList<InsuranceOverview>> GetOverviewAsync(OwnerFilter filter, DateOnly today, CancellationToken cancellationToken);

    Task<InsurancePolicyInput> GetForEditAsync(Guid id, CancellationToken cancellationToken);

    Task<Guid> CreateAsync(InsurancePolicyInput i, CancellationToken cancellationToken);

    Task UpdateAsync(Guid id, InsurancePolicyInput i, CancellationToken cancellationToken);

    Task DeleteAsync(Guid id, CancellationToken cancellationToken);
}

/// <inheritdoc cref="IInsuranceService"/>
public sealed class InsuranceService(IInsurancePolicyRepository policies, IUnitOfWork unitOfWork) : IInsuranceService
{
    /// <summary>Yearly fund returns after the funds' own costs - assumptions for comparison, not forecasts.</summary>
    public static readonly IReadOnlyList<decimal> ReturnScenarios = [0m, 3m, 6m];

    /// <summary>
    /// What the policy is compared with: a low-cost ETF on the S&amp;P 500 (TER 0.07 %, e.g. iShares Core S&amp;P 500 UCITS) -
    /// a common benchmark, not the user's own holding.
    /// </summary>
    public const string AlternativeName = "ETF върху S&P 500";

    public const decimal AlternativeTer = 0.07m;

    public async Task<IReadOnlyList<InsuranceOverview>> GetOverviewAsync(OwnerFilter filter, DateOnly today, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return (await policies.ListAsync(cancellationToken).ConfigureAwait(false))
            .Where(p => filter.Matches(p.Owner))
            .Select(p => Overview(p, today))
            .ToList();
    }

    public async Task<InsurancePolicyInput> GetForEditAsync(Guid id, CancellationToken cancellationToken)
    {
        var p = await FindAsync(id, cancellationToken).ConfigureAwait(false);
        return new InsurancePolicyInput(p.Owner.MemberId, p.Number, p.Insurer, p.Start, p.TermYears, p.Instalment, p.InstalmentsPerYear, p.SumInsured, p.Terms, p.Valuation);
    }

    public async Task<Guid> CreateAsync(InsurancePolicyInput i, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(i);
        var policy = new InsurancePolicy(Guid.NewGuid(), Ownership.FromNullable(i.OwnerMemberId), i.Number, i.Insurer, i.Start, i.TermYears, i.Instalment, i.InstalmentsPerYear, i.SumInsured, i.Terms, i.Valuation);
        policies.Add(policy);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return policy.Id;
    }

    public async Task UpdateAsync(Guid id, InsurancePolicyInput i, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(i);
        var policy = await FindAsync(id, cancellationToken).ConfigureAwait(false);
        policy.ChangeOwner(Ownership.FromNullable(i.OwnerMemberId));
        policy.Update(i.Number, i.Insurer, i.Start, i.TermYears, i.Instalment, i.InstalmentsPerYear, i.SumInsured, i.Terms, i.Valuation);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        policies.Remove(await FindAsync(id, cancellationToken).ConfigureAwait(false));
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static InsuranceOverview Overview(InsurancePolicy p, DateOnly today)
    {
        var year = PolicyCalculator.InsuranceYear(p, today);
        var paidCount = PolicyCalculator.InstalmentsDue(p, today);
        var surrenderToday = PolicyCalculator.Surrender(p, p.Valuation, today);

        // Next anniversary: a lower surrender fee or the lower admin fee may start there.
        var nextYearStart = p.Start.AddYears(year);
        SurrenderEstimate? feeChange = null;
        PolicyProjection? untilChange = null;
        var feeDrops = p.Terms.SurrenderFeePercent(year + 1) < p.Terms.SurrenderFeePercent(year) || p.Terms.AdminFeePercent(year + 1) < p.Terms.AdminFeePercent(year);
        if (feeDrops && nextYearStart < p.End)
        {
            untilChange = PolicyCalculator.Project(p, p.Valuation, nextYearStart, 0m);
            var projected = new PolicyValuation(nextYearStart, 0m, [new FundHolding("-", null, 1m, untilChange.Value)]);
            feeChange = PolicyCalculator.Surrender(p, projected, nextYearStart);
        }

        var scenarios = ReturnScenarios
            .Select(r => new PolicyScenario(
                r,
                PolicyCalculator.Project(p, p.Valuation, p.End, r),
                PolicyCalculator.Alternative(p, today, surrenderToday.Value, r, AlternativeTer)))
            .ToList();

        return new InsuranceOverview(
            p.Id, p.Owner.MemberId, p.Number, p.Insurer, p.Start, p.End, p.SumInsured, p.Instalment, p.InstalmentsPerYear, p.TotalInstalments,
            year, paidCount, paidCount * p.Instalment, PolicyCalculator.InstalmentsDue(p, p.Valuation.AsOf) * p.Instalment, (p.TotalInstalments - paidCount) * p.Instalment, p.Valuation,
            p.Terms.AdminFeePercent(year), p.Terms.AdminFeeLatePercent, p.Terms.EarlyYears,
            surrenderToday, feeChange, untilChange, scenarios, AlternativeName, AlternativeTer, p.Terms.YearlyFixedFee);
    }

    private async Task<InsurancePolicy> FindAsync(Guid id, CancellationToken cancellationToken) =>
        await policies.GetAsync(id, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Insurance policy", id);
}
