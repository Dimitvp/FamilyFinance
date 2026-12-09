using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;

namespace FamilyFinance.Domain.Pensions;

/// <summary>
/// Inputs for the state pension (I pillar) as NOI reports them in its calculator / ЕПЕУ справка.
/// </summary>
/// <param name="AsOf">Date of the NOI data.</param>
/// <param name="ServiceYears">Осигурителен стаж — full years.</param>
/// <param name="ServiceMonths">Осигурителен стаж — remaining months (days are ignored, as NOI does).</param>
/// <param name="IndividualCoefficient">Индивидуален коефициент (full).</param>
/// <param name="ReducedCoefficient">The coefficient after the reduction for people insured in a УПФ; equal to the full one otherwise.</param>
/// <param name="NationalAverageIncome">СОД — average insurable income for the country over the last 12 months.</param>
/// <param name="AccrualPercentPerYear">Percent of the pension per year of service (1.35 reproduces NOI's figures in 2026).</param>
public sealed record StatePensionData(
    DateOnly AsOf,
    int ServiceYears,
    int ServiceMonths,
    decimal IndividualCoefficient,
    decimal ReducedCoefficient,
    decimal NationalAverageIncome,
    decimal AccrualPercentPerYear)
{
    public int ServiceInMonths => (ServiceYears * 12) + ServiceMonths;

    /// <summary>Share of the full coefficient kept after the УПФ reduction (e.g. 0.757).</summary>
    public decimal Reduction => IndividualCoefficient == 0m ? 1m : ReducedCoefficient / IndividualCoefficient;
}

/// <summary>The personal II-pillar account (УПФ).</summary>
/// <param name="FeePercent">Fee withheld from each contribution (3.75 % in 2026).</param>
/// <param name="PayoutYears">Years the account is assumed to be paid out over — an assumption, not the fund's actuarial table.</param>
public sealed record SecondPillarData(string Fund, DateOnly AsOf, decimal Balance, decimal FeePercent, int PayoutYears);

/// <summary>Everything needed to project one member's retirement income from the state and the II pillar.</summary>
public sealed class PensionProfile : Entity
{
    public PensionProfile(Guid id, Ownership owner, DateOnly retirementDate, int requiredServiceYears, StatePensionData state, SecondPillarData? secondPillar)
        : base(id)
    {
        Owner = owner;
        State = state;
        Update(retirementDate, requiredServiceYears, state, secondPillar);
    }

    private PensionProfile()
    {
        State = null!;
    }

    public Ownership Owner { get; private set; }

    public DateOnly RetirementDate { get; private set; }

    public int RequiredServiceYears { get; private set; }

    public StatePensionData State { get; private set; }

    public SecondPillarData? SecondPillar { get; private set; }

    public void ChangeOwner(Ownership owner) => Owner = owner;

    public void Update(DateOnly retirementDate, int requiredServiceYears, StatePensionData state, SecondPillarData? secondPillar)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (retirementDate <= state.AsOf)
        {
            throw new DomainException("Retirement date must be after the date of the NOI data.");
        }

        if (requiredServiceYears is < 1 or > 60 || state.ServiceYears < 0 || state.ServiceMonths is < 0 or > 11)
        {
            throw new DomainException("Service must be given as years and 0–11 months.");
        }

        if (state.IndividualCoefficient <= 0m || state.ReducedCoefficient <= 0m || state.ReducedCoefficient > state.IndividualCoefficient)
        {
            throw new DomainException("The reduced coefficient must be positive and not above the full one.");
        }

        Guard.Positive(state.NationalAverageIncome, nameof(state.NationalAverageIncome));
        Guard.Positive(state.AccrualPercentPerYear, nameof(state.AccrualPercentPerYear));
        if (secondPillar is not null && (secondPillar.Balance < 0m || secondPillar.FeePercent is < 0m or >= 100m || secondPillar.PayoutYears < 1))
        {
            throw new DomainException("II pillar balance, fee or payout years are out of range.");
        }

        RetirementDate = retirementDate;
        RequiredServiceYears = requiredServiceYears;
        State = state;
        SecondPillar = secondPillar;
    }
}
