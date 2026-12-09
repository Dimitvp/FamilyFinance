using FamilyFinance.Application.Queries;

namespace FamilyFinance.Application.Reports;

/// <summary>How many months of the household's usual spending the emergency fund covers (Стойне: 3–6).</summary>
/// <param name="AverageExpense">Average spending per month over <paramref name="Months"/>.</param>
/// <param name="Counted">The months the average is taken over.</param>
public sealed record EmergencyCoverage(decimal? Months, decimal AverageExpense, IReadOnlyList<MonthTotals> Counted)
{
    public const int Window = 6;

    /// <summary>
    /// The fund (today's balance) over the average of the last <see cref="Window"/> complete months before
    /// <paramref name="today"/>. The current month is left out: a few days of spending would make it look covered for
    /// longer, and the figure would jump on the first of each month. Months without spending (before records begin)
    /// are skipped. It does not depend on the month being looked at elsewhere in the app.
    /// </summary>
    /// <param name="completeMonths">Totals of the <see cref="Window"/> months that ended before today's month.</param>
    public static EmergencyCoverage Of(decimal fund, IReadOnlyList<MonthTotals> completeMonths)
    {
        ArgumentNullException.ThrowIfNull(completeMonths);
        var withSpending = completeMonths.Where(m => m.ExpenseEur > 0m).ToList();
        if (withSpending.Count == 0)
        {
            return new EmergencyCoverage(null, 0m, withSpending);
        }

        var average = withSpending.Average(m => m.ExpenseEur);
        return new EmergencyCoverage(fund > 0m ? decimal.Round(fund / average, 1) : null, decimal.Round(average, 2), withSpending);
    }

    /// <summary>The last month to count: the one before today's.</summary>
    public static DateOnly LastCompleteMonth(DateOnly today) => new DateOnly(today.Year, today.Month, 1).AddMonths(-1);
}
