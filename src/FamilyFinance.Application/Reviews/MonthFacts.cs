using FamilyFinance.Application.Queries;

namespace FamilyFinance.Application.Reviews;

/// <summary>A category that changed most against the month before (positive: spent more).</summary>
public sealed record CategoryChange(string Category, decimal ThisMonthEur, decimal PreviousMonthEur)
{
    public decimal ChangeEur => ThisMonthEur - PreviousMonthEur;
}

/// <param name="LeftOverEur">Income minus spending and loan installments.</param>
/// <param name="SavingsRatePercent">Left over as a share of income; null without income.</param>
/// <param name="UsualSpendingEur">The average spending of the months before that had any; null without them.</param>
/// <param name="SpentMore">Categories that grew most against the month before, biggest first.</param>
/// <param name="SpentLess">Categories that fell most, biggest drop first.</param>
public sealed record MonthFacts(
    DateOnly Month,
    decimal IncomeEur,
    decimal SpendingEur,
    decimal LoanPaymentsEur,
    decimal LeftOverEur,
    decimal? SavingsRatePercent,
    decimal? PreviousSpendingEur,
    decimal? UsualSpendingEur,
    IReadOnlyList<CategoryChange> SpentMore,
    IReadOnlyList<CategoryChange> SpentLess)
{
    public bool HasData => IncomeEur != 0m || SpendingEur != 0m || LoanPaymentsEur != 0m;
}

/// <summary>The numbers a month-end review starts from, compared with the month before and the usual month.</summary>
public static class MonthFactsBuilder
{
    /// <summary>How many past months make "usual".</summary>
    public const int UsualMonths = 6;

    public const int ChangesShown = 3;

    /// <summary>Changes smaller than this are noise, not something to talk about.</summary>
    public const decimal MinimumChangeEur = 20m;

    /// <param name="past">The months before, oldest first (as many as there are, up to <see cref="UsualMonths"/>).</param>
    public static MonthFacts Build(
        MonthSummary month,
        IReadOnlyList<MonthTotals> past,
        IReadOnlyList<CategorySpending> thisMonth,
        IReadOnlyList<CategorySpending> previousMonth)
    {
        ArgumentNullException.ThrowIfNull(month);
        ArgumentNullException.ThrowIfNull(past);
        ArgumentNullException.ThrowIfNull(thisMonth);
        ArgumentNullException.ThrowIfNull(previousMonth);

        var active = past.Where(m => m.IncomeEur != 0m || m.ExpenseEur != 0m).ToList();
        var previous = past.Count > 0 && active.Contains(past[^1]) ? past[^1].ExpenseEur : (decimal?)null;
        decimal? usual = active.Count == 0 ? null : active.Average(m => m.ExpenseEur);
        decimal? rate = month.IncomeEur > 0m ? month.NetEur / month.IncomeEur * 100m : null;

        var changes = Changes(thisMonth, previousMonth);
        return new MonthFacts(
            new DateOnly(month.Year, month.Month, 1),
            month.IncomeEur,
            month.ExpenseEur,
            month.LoanPaymentsEur,
            month.NetEur,
            rate,
            previous,
            usual,
            [.. changes.Where(c => c.ChangeEur >= MinimumChangeEur).OrderByDescending(c => c.ChangeEur).Take(ChangesShown)],
            [.. changes.Where(c => -c.ChangeEur >= MinimumChangeEur).OrderBy(c => c.ChangeEur).Take(ChangesShown)]);
    }

    private static List<CategoryChange> Changes(IReadOnlyList<CategorySpending> thisMonth, IReadOnlyList<CategorySpending> previousMonth)
    {
        var now = Totals(thisMonth);
        var before = Totals(previousMonth);
        return [.. now.Keys.Union(before.Keys, StringComparer.Ordinal)
            .Select(name => new CategoryChange(name, now.GetValueOrDefault(name), before.GetValueOrDefault(name)))];
    }

    private static Dictionary<string, decimal> Totals(IReadOnlyList<CategorySpending> categories) =>
        categories.GroupBy(c => c.Category, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Sum(c => c.AmountEur), StringComparer.Ordinal);
}
