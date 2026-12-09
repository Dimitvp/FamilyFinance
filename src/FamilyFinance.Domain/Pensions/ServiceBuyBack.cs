namespace FamilyFinance.Domain.Pensions;

/// <summary>What one month of bought-back service is paid on and at what rate (from the year's statutory rates).</summary>
public sealed record BuyBackRates(decimal MinimumInsurableIncome, decimal PensionsFundRate)
{
    public decimal PerMonth => decimal.Round(MinimumInsurableIncome * PensionsFundRate, 2);
}

/// <summary>
/// Paying for missing service at retirement (чл. 9а, ал. 2 и 4 КСО): up to 5 years, declared in the pension
/// application once the retirement age is reached; NOI works out the amount, the person pays it all, and the months
/// count as third-category service for the pension under чл. 68, ал. 1–2.
/// Contributions are on the minimum monthly insurable income for self-insured persons at the rate of the
/// "Пенсии" fund: 14.8 % for people born after 1959, 19.8 % for those born before 1960.
/// </summary>
/// <param name="MissingMonths">Service short of the requirement at the retirement date.</param>
/// <param name="CostPerMonth">Today's price of one month, with the year's rates.</param>
/// <param name="PaybackMonths">Months of state pension the payment costs.</param>
public sealed record ServiceBuyBack(int MissingMonths, bool Allowed, decimal CostPerMonth, decimal Cost, decimal? PaybackMonths)
{
    public const int MaxMonths = 60;

    public static ServiceBuyBack For(int missingMonths, decimal monthlyStatePension, BuyBackRates rates)
    {
        ArgumentNullException.ThrowIfNull(rates);
        var missing = Math.Max(0, missingMonths);
        var perMonth = rates.PerMonth;
        var cost = perMonth * missing;
        return new ServiceBuyBack(missing, missing is > 0 and <= MaxMonths, perMonth, cost,
            monthlyStatePension > 0m ? decimal.Round(cost / monthlyStatePension, 1) : null);
    }
}
