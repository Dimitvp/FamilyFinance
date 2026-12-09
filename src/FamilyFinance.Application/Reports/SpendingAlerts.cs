using System.Globalization;

namespace FamilyFinance.Application.Reports;

/// <summary>Spending in one category (top level): each past month, the month looked at, and single expenses.</summary>
/// <param name="PastMonths">Totals of the months before, oldest first (0 when nothing was spent).</param>
/// <param name="PastExpenses">Each single expense of those months.</param>
/// <param name="ThisMonth">The month's expenses so far: what, how much.</param>
public sealed record CategoryHistory(string Category, IReadOnlyList<decimal> PastMonths, IReadOnlyList<decimal> PastExpenses, IReadOnlyList<(string Title, decimal Amount)> ThisMonth);

public enum AlertKind
{
    /// <summary>The category is well above its usual month — already, not by a forecast.</summary>
    CategoryAboveUsual,

    /// <summary>One expense far bigger than the category's usual ones.</summary>
    LargeExpense,
}

public sealed record SpendingAlert(AlertKind Kind, string Category, string Message, decimal Amount);

/// <summary>
/// Unusual spending (idea from BlinkBudget, ROADMAP 7), judged only on what already happened: a category that
/// has gone over half again its usual month (the median of the months before, so one odd month does not move
/// "usual"), and a single expense over three times the category's usual expense. Small amounts are ignored, so the
/// alerts stay few.
/// </summary>
public static class SpendingAlerts
{
    public const int Months = 6;
    public const decimal CategoryFactor = 1.5m;
    public const decimal CategoryMinimumExcess = 50m;
    public const decimal ExpenseFactor = 3m;
    public const decimal ExpenseMinimum = 100m;
    private static readonly CultureInfo Bulgarian = CultureInfo.GetCultureInfo("bg-BG");

    public static IReadOnlyList<SpendingAlert> Find(IReadOnlyList<CategoryHistory> categories, string currencySymbol)
    {
        ArgumentNullException.ThrowIfNull(categories);
        var alerts = new List<SpendingAlert>();
        foreach (var c in categories)
        {
            var spent = c.ThisMonth.Sum(e => e.Amount);
            var active = c.PastMonths.Where(m => m > 0m).ToList();
            if (active.Count * 2 >= c.PastMonths.Count && active.Count > 0) // a category with a usual month
            {
                var usual = Median(c.PastMonths);
                if (spent > usual * CategoryFactor && spent - usual >= CategoryMinimumExcess)
                {
                    alerts.Add(new SpendingAlert(AlertKind.CategoryAboveUsual, c.Category,
                        string.Create(Bulgarian, $"{c.Category}: {spent:N2} {currencySymbol} този месец — обикновено около {usual:N0} {currencySymbol}."), spent - usual));
                }
            }

            if (c.PastExpenses.Count >= 3)
            {
                var typical = Median(c.PastExpenses);
                foreach (var (title, amount) in c.ThisMonth.Where(e => e.Amount >= ExpenseMinimum && e.Amount > typical * ExpenseFactor))
                {
                    alerts.Add(new SpendingAlert(AlertKind.LargeExpense, c.Category,
                        string.Create(Bulgarian, $"„{title}“ за {amount:N2} {currencySymbol} — обичайният разход в {c.Category} е около {typical:N0} {currencySymbol}."), amount));
                }
            }
        }

        return [.. alerts.OrderByDescending(a => a.Amount)];
    }

    public static decimal Median(IReadOnlyList<decimal> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Count == 0)
        {
            return 0m;
        }

        var sorted = values.Order().ToList();
        var middle = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2m;
    }
}
