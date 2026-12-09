namespace FamilyFinance.Domain.Insurance;

public sealed record SurrenderEstimate(DateOnly Date, int InsuranceYear, decimal FundsValue, decimal Cash, decimal FeePercent, decimal Fee, decimal Value);

/// <param name="Charges">Policy charges taken over the period: yearly fixed fees, end-of-year admin fees and risk premiums.</param>
public sealed record PolicyProjection(decimal AnnualReturnPercent, DateOnly Date, decimal Value, decimal Paid, decimal Charges);

/// <summary>
/// Paid / remaining instalments, surrender value and projections for an <see cref="InsurancePolicy"/>.
/// Projections step month by month: the funds grow, instalments are invested on their due dates, and on each
/// anniversary the closing year's admin fee and risk premium are taken, then the new year's fixed fee.
/// Assumptions (shown in the app): uninvested cash is treated as invested; the risk premium is the risk rate
/// times the sum at risk (sum insured minus account value).
/// </summary>
public static class PolicyCalculator
{
    public static int InsuranceYear(InsurancePolicy policy, DateOnly date)
    {
        ArgumentNullException.ThrowIfNull(policy);
        return date < policy.Start ? 0 : (MonthsBetween(policy.Start, date) / 12) + 1;
    }

    /// <summary>Instalments whose due date is on or before <paramref name="asOf"/> (the first is due on the start date).</summary>
    public static int InstalmentsDue(InsurancePolicy policy, DateOnly asOf)
    {
        ArgumentNullException.ThrowIfNull(policy);
        if (asOf < policy.Start)
        {
            return 0;
        }

        var step = 12 / policy.InstalmentsPerYear;
        var due = (MonthsBetween(policy.Start, asOf) / step) + 1;
        return Math.Min(due, policy.TotalInstalments);
    }

    public static SurrenderEstimate Surrender(InsurancePolicy policy, PolicyValuation valuation, DateOnly date)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(valuation);
        var year = InsuranceYear(policy, date);
        var surrenderFee = policy.Terms.SurrenderFeePercent(year);
        var percent = surrenderFee > 0m ? surrenderFee : policy.Terms.SurrenderAdminPercent;
        var fee = decimal.Round(valuation.FundsValue * percent / 100m, 2);
        return new SurrenderEstimate(date, year, valuation.FundsValue, valuation.Cash, percent, fee, valuation.Total - fee);
    }

    /// <summary>Account value on <paramref name="until"/> if the funds earn <paramref name="annualReturnPercent"/> a year after fund costs.</summary>
    public static PolicyProjection Project(InsurancePolicy policy, PolicyValuation valuation, DateOnly until, decimal annualReturnPercent)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(valuation);
        var monthly = Math.Pow(1d + ((double)annualReturnPercent / 100d), 1d / 12d);
        var value = (double)valuation.Total;
        double paid = 0, charges = 0;
        var step = 12 / policy.InstalmentsPerYear;

        for (var month = FirstOfNextMonth(valuation.AsOf); month <= until; month = month.AddMonths(1))
        {
            value *= monthly;
            var sinceStart = MonthsBetween(policy.Start, month);
            if (sinceStart > 0 && sinceStart % 12 == 0)
            {
                var closingYear = sinceStart / 12;
                var admin = value * (double)policy.Terms.AdminFeePercent(closingYear) / 100d;
                var risk = Math.Max(0d, (double)policy.SumInsured - value) * (double)policy.Terms.RiskRate(closingYear);
                value -= admin + risk;
                charges += admin + risk;
                if (closingYear < policy.TermYears)
                {
                    value -= (double)policy.Terms.YearlyFixedFee;
                    charges += (double)policy.Terms.YearlyFixedFee;
                }
            }

            if (sinceStart % step == 0 && sinceStart / step < policy.TotalInstalments)
            {
                value += (double)policy.Instalment;
                paid += (double)policy.Instalment;
            }
        }

        return new PolicyProjection(annualReturnPercent, until, Round(value), Round(paid), Round(charges));
    }

    /// <summary>
    /// The same instalments put into an index fund instead, starting from <paramref name="startingCapital"/>
    /// (e.g. the surrender value), with only the fund's yearly cost (TER) — a comparison scenario, not advice.
    /// </summary>
    public static decimal Alternative(InsurancePolicy policy, DateOnly from, decimal startingCapital, decimal annualReturnPercent, decimal terPercent)
    {
        ArgumentNullException.ThrowIfNull(policy);
        var monthly = Math.Pow((1d + ((double)annualReturnPercent / 100d)) * (1d - ((double)terPercent / 100d)), 1d / 12d);
        var value = (double)startingCapital;
        var step = 12 / policy.InstalmentsPerYear;
        for (var month = FirstOfNextMonth(from); month <= policy.End; month = month.AddMonths(1))
        {
            value *= monthly;
            var sinceStart = MonthsBetween(policy.Start, month);
            if (sinceStart % step == 0 && sinceStart / step < policy.TotalInstalments)
            {
                value += (double)policy.Instalment;
            }
        }

        return Round(value);
    }

    public static int MonthsBetween(DateOnly from, DateOnly to) =>
        ((to.Year - from.Year) * 12) + to.Month - from.Month - (to.Day < from.Day ? 1 : 0);

    private static DateOnly FirstOfNextMonth(DateOnly date) => new DateOnly(date.Year, date.Month, 1).AddMonths(1);

    private static decimal Round(double value) => decimal.Round((decimal)value, 2);
}
