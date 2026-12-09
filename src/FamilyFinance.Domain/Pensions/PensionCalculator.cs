namespace FamilyFinance.Domain.Pensions;

public sealed record StatePensionEstimate(decimal Coefficient, decimal ServiceYears, decimal Percent, decimal MonthlyPension);

public sealed record SecondPillarEstimate(decimal RealReturnPercent, decimal BalanceAtRetirement, decimal MonthlyPayout);

/// <summary>
/// Retirement projections in today's money (national average income and contributions held constant).
/// I pillar: pension = СОД × ИК × (accrual % × years of service), with ИК reduced for УПФ members (чл. 70 КСО).
/// II pillar: monthly compounding of the balance and the net contribution at a real return.
/// </summary>
public static class PensionCalculator
{
    /// <summary>The pension NOI would grant on the data date if insurance stopped then ("ако спреш днес").</summary>
    public static StatePensionEstimate StatePensionToday(StatePensionData state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return StatePension(state, state.ReducedCoefficient, state.ServiceInMonths);
    }

    /// <summary>Service in months at retirement, assuming insurance without gaps from the data date.</summary>
    public static int ServiceAtRetirementInMonths(PensionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.State.ServiceInMonths + MonthsBetween(profile.State.AsOf, profile.RetirementDate);
    }

    /// <summary>Months of service missing at the retirement date (0 when enough).</summary>
    public static int ServiceShortfallInMonths(PensionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return Math.Max(0, (profile.RequiredServiceYears * 12) - ServiceAtRetirementInMonths(profile));
    }

    /// <summary>
    /// The coefficient at retirement if every future month earns <paramref name="futureIncomeRatio"/> times the national average.
    /// ИК is the average of monthly ratios, so past and future months are weighted by their count.
    /// Approximation: past months are taken as the months of service.
    /// </summary>
    public static decimal ProjectedCoefficient(PensionProfile profile, decimal futureIncomeRatio)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var past = profile.State.ServiceInMonths;
        var future = MonthsBetween(profile.State.AsOf, profile.RetirementDate);
        return ((profile.State.IndividualCoefficient * past) + (futureIncomeRatio * future)) / (past + future);
    }

    /// <summary>State pension at the retirement date with the given full coefficient (the УПФ reduction is applied).</summary>
    public static StatePensionEstimate StatePensionAtRetirement(PensionProfile profile, decimal fullCoefficient)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return StatePension(profile.State, fullCoefficient * profile.State.Reduction, ServiceAtRetirementInMonths(profile));
    }

    /// <summary>II pillar balance at retirement and the monthly payout over the assumed payout years.</summary>
    public static SecondPillarEstimate SecondPillarAtRetirement(PensionProfile profile, decimal monthlyGrossContribution, decimal realReturnPercent)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var pillar = profile.SecondPillar ?? throw new InvalidOperationException("No II pillar data.");
        var months = MonthsBetween(pillar.AsOf, profile.RetirementDate);
        var contribution = monthlyGrossContribution * (1m - (pillar.FeePercent / 100m));
        var rate = (double)realReturnPercent / 100d / 12d;
        var growth = Math.Pow(1d + rate, months);
        var balance = (double)pillar.Balance * growth + (rate == 0d ? (double)contribution * months : (double)contribution * (growth - 1d) / rate);
        var total = decimal.Round((decimal)balance, 2);
        return new SecondPillarEstimate(realReturnPercent, total, decimal.Round(total / (pillar.PayoutYears * 12), 2));
    }

    public static int MonthsBetween(DateOnly from, DateOnly to) =>
        Math.Max(0, ((to.Year - from.Year) * 12) + to.Month - from.Month);

    private static StatePensionEstimate StatePension(StatePensionData state, decimal coefficient, int serviceMonths)
    {
        // NOI rounds the percentage to two decimals (13 y 3 m × 1.35 % = 17.89 %).
        var years = serviceMonths / 12m;
        var percent = decimal.Round(years * state.AccrualPercentPerYear, 2, MidpointRounding.AwayFromZero);
        var pension = decimal.Round(state.NationalAverageIncome * coefficient * percent / 100m, 2, MidpointRounding.AwayFromZero);
        return new StatePensionEstimate(decimal.Round(coefficient, 4), decimal.Round(years, 2), percent, pension);
    }
}
