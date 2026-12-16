using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Currencies;
using FamilyFinance.Application.Investments;
using FamilyFinance.Domain.Common;

namespace FamilyFinance.Application.Pensions;

/// <summary>The investments at retirement for one real (after-inflation) yearly return.</summary>
/// <param name="MonthlyIncome">What the sum pays per month by the withdrawal rate, in today's money.</param>
public sealed record InvestmentScenario(decimal RealReturnPercent, decimal ValueAtRetirement, decimal MonthlyIncome);

/// <param name="MonthlyInvesting">Net buys of the last 12 months (or since the first buy, if later), per month — assumed to go on until retirement.</param>
/// <param name="Excluded">Positions in a currency without a rate, left out.</param>
public sealed record InvestmentsAtRetirement(
    decimal ValueToday,
    decimal MonthlyInvesting,
    int Months,
    decimal WithdrawalRatePercent,
    IReadOnlyList<InvestmentScenario> Scenarios,
    IReadOnlyList<string> Excluded);

/// <summary>
/// The third leg of income at retirement, next to the state pension and the УПФ: today's investments plus the current
/// monthly investing, grown at the same real returns as the II pillar scenarios, then drawn at a fixed yearly rate.
/// All in today's money; the return and the rate are assumptions, not forecasts.
/// </summary>
public interface IRetirementInvestmentsService
{
    /// <summary>The investments of <paramref name="owner"/> (the pension's member), not the whole family's.</summary>
    Task<InvestmentsAtRetirement> ProjectAsync(DateOnly retirement, CancellationToken cancellationToken, OwnerFilter? owner = null);
}

/// <inheritdoc cref="IRetirementInvestmentsService"/>
public sealed class RetirementInvestmentsService(PortfolioService portfolio, CurrencyService currencies, TimeProvider clock) : IRetirementInvestmentsService
{
    /// <summary>The common "4 % rule" (Bengen, 1994): a yearly withdrawal that lasted 30 years in US history.</summary>
    public const decimal WithdrawalRatePercent = 4m;

    private const decimal DaysPerMonth = 30.44m;

    /// <summary>The investments of <paramref name="owner"/> (the pension's member), not the whole family's.</summary>
    public async Task<InvestmentsAtRetirement> ProjectAsync(DateOnly retirement, CancellationToken cancellationToken, OwnerFilter? owner = null)
    {
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var positions = (await portfolio.GetAsync(withLivePrices: false, cancellationToken, owner).ConfigureAwait(false)).Positions;
        var rates = await currencies.RatesAsync(cancellationToken).ConfigureAwait(false);
        var excluded = new List<string>();
        decimal value = 0m, bought = 0m;
        var yearAgo = today.AddYears(-1);
        DateOnly? firstBuy = null;
        foreach (var p in positions)
        {
            var currency = new Currency(p.Currency);
            if (rates.ToBase(new Money(1000m, currency)) is not { } perThousand)
            {
                excluded.Add($"{p.Symbol} ({p.Currency}, няма курс)");
                continue;
            }

            var toBase = perThousand.Amount / 1000m;
            value += p.Value * toBase;
            var recent = p.Trades.Where(t => DateOnly.FromDateTime(t.TradedAt.Date) > yearAgo).ToList();
            bought += recent.Sum(t => (t.IsSale ? -1m : 1m) * t.Quantity * t.PricePerUnit) * toBase;
            foreach (var day in recent.Select(t => DateOnly.FromDateTime(t.TradedAt.Date)))
            {
                firstBuy = firstBuy is { } f && f <= day ? f : day;
            }
        }

        // Investing that started less than a year ago is averaged over the months since it started, not over 12.
        var span = firstBuy is { } first ? Math.Clamp((today.DayNumber - first.DayNumber) / DaysPerMonth, 1m, 12m) : 12m;

        var months = Math.Max(0, (retirement.Year - today.Year) * 12 + retirement.Month - today.Month);
        var monthly = Math.Max(0m, decimal.Round(bought / span, 2));
        var scenarios = PensionService.RealReturnScenarios
            .Select(r =>
            {
                var atRetirement = FutureValue(value, monthly, r, months);
                return new InvestmentScenario(r, decimal.Round(atRetirement, 0), decimal.Round(atRetirement * WithdrawalRatePercent / 100m / 12m, 2));
            })
            .ToList();
        return new InvestmentsAtRetirement(decimal.Round(value, 2), monthly, months, WithdrawalRatePercent, scenarios, excluded);
    }

    /// <summary>Today's sum and a monthly payment at the end of each month, compounded monthly at the yearly real return.</summary>
    public static decimal FutureValue(decimal today, decimal monthly, decimal yearlyPercent, int months)
    {
        var r = Math.Pow(1d + (double)yearlyPercent / 100d, 1d / 12d) - 1d;
        var growth = Math.Pow(1d + r, months);
        var payments = r == 0d ? months : (growth - 1d) / r;
        return (decimal)((double)today * growth + (double)monthly * payments);
    }
}
