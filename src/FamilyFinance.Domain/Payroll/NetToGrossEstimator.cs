namespace FamilyFinance.Domain.Payroll;

/// <summary>
/// Employee-side rates of an ordinary employment contract (from the year's statutory rates).
/// <paramref name="SocialContributions"/> is the sum of ДОО пенсии, ОЗМ, безработица, ДЗПО (УПФ) and ЗО;
/// <paramref name="InsurableIncomeCap"/> is the maximum insurable income the contributions stop at.
/// </summary>
public sealed record EmployeeRates(decimal SocialContributions, decimal IncomeTax, decimal InsurableIncomeCap);

/// <summary>
/// Estimates the gross behind a known net: net = gross × (1 − social) × (1 − tax).
/// Only an estimate: it assumes no other deductions, no benefits in kind and a gross under the insurable-income cap.
/// </summary>
public static class NetToGrossEstimator
{
    /// <returns>The estimated gross, or null when the result would exceed the cap (the simple formula no longer holds).</returns>
    public static decimal? Estimate(decimal net, EmployeeRates rates)
    {
        ArgumentNullException.ThrowIfNull(rates);
        if (net <= 0m)
        {
            return null;
        }

        var gross = decimal.Round(net / ((1m - rates.SocialContributions) * (1m - rates.IncomeTax)), 2, MidpointRounding.AwayFromZero);
        return gross <= rates.InsurableIncomeCap ? gross : null;
    }
}
