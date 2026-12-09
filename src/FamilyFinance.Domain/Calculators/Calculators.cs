using FamilyFinance.Domain.Common;

namespace FamilyFinance.Domain.Calculators;

/// <summary>One year of a growth projection: what was paid in by then and what it is worth.</summary>
public sealed record GrowthYear(int Year, decimal Contributed, decimal Value)
{
    public decimal Growth => Value - Contributed;
}

/// <summary>Result of <see cref="CompoundGrowth.Project"/>.</summary>
public sealed record GrowthProjection(IReadOnlyList<GrowthYear> Years)
{
    public GrowthYear Final => Years[^1];
}

/// <summary>
/// Compound interest with a monthly contribution („сложна лихва“): the annual return is compounded monthly and each
/// contribution is added at the end of its month, as with a monthly DCA.
/// </summary>
public static class CompoundGrowth
{
    public const int MaxYears = 80;

    public static GrowthProjection Project(decimal start, decimal monthly, decimal annualRatePercent, int years)
    {
        if (start < 0m || monthly < 0m)
        {
            throw new DomainException("Сумите не могат да са отрицателни.");
        }

        if (years is < 1 or > MaxYears)
        {
            throw new DomainException($"Годините трябва да са между 1 и {MaxYears}.");
        }

        var monthlyRate = annualRatePercent / 100m / 12m;
        var value = start;
        var contributed = start;
        var result = new List<GrowthYear>(years);
        for (var year = 1; year <= years; year++)
        {
            for (var month = 0; month < 12; month++)
            {
                value += value * monthlyRate + monthly;
                contributed += monthly;
            }

            result.Add(new GrowthYear(year, decimal.Round(contributed, 2), decimal.Round(value, 2)));
        }

        return new GrowthProjection(result);
    }
}

/// <summary>An annuity loan (equal monthly payments) — the usual Bulgarian consumer and mortgage loan.</summary>
public sealed record LoanPlan(decimal Principal, decimal MonthlyPayment, int Months)
{
    public decimal TotalPaid => MonthlyPayment * Months;

    public decimal TotalInterest => TotalPaid - Principal;

    public static LoanPlan Annuity(decimal principal, decimal annualRatePercent, int months)
    {
        Guard.Positive(principal, nameof(principal));
        if (months < 1)
        {
            throw new DomainException("Срокът трябва да е поне един месец.");
        }

        if (annualRatePercent < 0m)
        {
            throw new DomainException("Лихвата не може да е отрицателна.");
        }

        var rate = (double)(annualRatePercent / 100m / 12m);
        var payment = rate == 0d
            ? principal / months
            : (decimal)((double)principal * rate / (1d - Math.Pow(1d + rate, -months)));
        return new LoanPlan(principal, decimal.Round(payment, 2), months);
    }
}

/// <summary>
/// Rental property returns as „Умни пари“ counts them: net yield = (yearly rent − yearly costs) / price, and the
/// payback period = price / yearly net income. The book calls a net yield above 5 % good and 17–22 years a good payback.
/// </summary>
public sealed record RentalYield(decimal Price, decimal MonthlyRent, decimal YearlyCosts)
{
    public const decimal GoodNetYieldPercent = 5m;

    public const decimal GoodPaybackYears = 22m;

    public decimal YearlyRent => MonthlyRent * 12m;

    public decimal YearlyNetIncome => YearlyRent - YearlyCosts;

    public decimal GrossYieldPercent => YearlyRent / Price * 100m;

    public decimal NetYieldPercent => YearlyNetIncome / Price * 100m;

    /// <summary>Years for the net income to pay the price back; null when the property earns nothing.</summary>
    public decimal? PaybackYears => YearlyNetIncome > 0m ? Price / YearlyNetIncome : null;

    public bool IsGood => NetYieldPercent > GoodNetYieldPercent;

    public static RentalYield Of(decimal price, decimal monthlyRent, decimal yearlyCosts)
    {
        Guard.Positive(price, nameof(price));
        if (monthlyRent < 0m || yearlyCosts < 0m)
        {
            throw new DomainException("Наемът и разходите не могат да са отрицателни.");
        }

        return new RentalYield(price, monthlyRent, yearlyCosts);
    }
}

/// <summary>
/// A profit over some days turned into a yearly percentage, as the book does it:
/// (profit × 365 / (invested × days)) × 100 — simple, not compounded, so short periods are comparable with a deposit.
/// </summary>
public static class AnnualizedReturn
{
    public static decimal Percent(decimal invested, decimal profit, int days)
    {
        Guard.Positive(invested, nameof(invested));
        if (days < 1)
        {
            throw new DomainException("Периодът трябва да е поне един ден.");
        }

        return profit * 365m / (invested * days) * 100m;
    }
}

/// <summary>
/// Living off investments with a fixed withdrawal rate („процент на теглене“): the capital that gives a wanted monthly
/// income, and the income a capital gives. 4 % a year is the usual rule of thumb (the Trinity study, US data over
/// 30 years) — not a guarantee, and not from „Умни пари“.
/// </summary>
public static class WithdrawalRate
{
    public const decimal RuleOfThumbPercent = 4m;

    public static decimal CapitalFor(decimal monthlyIncome, decimal ratePercent)
    {
        Guard.Positive(monthlyIncome, nameof(monthlyIncome));
        Guard.Positive(ratePercent, nameof(ratePercent));
        return monthlyIncome * 12m / (ratePercent / 100m);
    }

    public static decimal MonthlyIncomeFrom(decimal capital, decimal ratePercent)
    {
        Guard.Positive(ratePercent, nameof(ratePercent));
        if (capital < 0m)
        {
            throw new DomainException("Капиталът не може да е отрицателен.");
        }

        return capital * (ratePercent / 100m) / 12m;
    }
}
