using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Budgets;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Application.Reports;

/// <param name="Suggested">Average of the three months before, as a starting point for the plan.</param>
public sealed record BudgetRow(BudgetGroup Group, bool IsIncome, decimal? Planned, decimal Actual, decimal Suggested)
{
    /// <summary>How much better than planned: money left over on an expense row, extra money on an income row.</summary>
    public decimal? Difference => Planned is { } p ? (IsIncome ? Actual - p : p - Actual) : null;

    /// <summary>Spent more than planned, or earned less.</summary>
    public bool IsOff => Difference < 0m;
}

public sealed record BudgetView(int Year, int Month, IReadOnlyList<BudgetRow> Rows, bool IsSaved)
{
    public decimal PlannedNet => Rows.Where(r => r.IsIncome).Sum(r => r.Planned ?? 0m) - Rows.Where(r => !r.IsIncome).Sum(r => r.Planned ?? 0m);

    public decimal ActualNet => Rows.Where(r => r.IsIncome).Sum(r => r.Actual) - Rows.Where(r => !r.IsIncome).Sum(r => r.Actual);
}

/// <summary>Plans a month on Стойне's rows and compares it with the income statement of that month.</summary>
public sealed class BudgetService(IBudgetRepository budgets, IReportQueries reports, IUnitOfWork unitOfWork)
{
    private const int SuggestionMonths = 3;

    public async Task<BudgetView> GetAsync(int year, int month, OwnerFilter filter, CancellationToken cancellationToken)
    {
        var budget = await budgets.FindAsync(year, month, cancellationToken).ConfigureAwait(false);
        var actual = await reports.IncomeStatementAsync(year, month, filter, cancellationToken).ConfigureAwait(false);
        var history = new List<IncomeStatement>();
        var previous = new DateOnly(year, month, 1);
        for (var i = 0; i < SuggestionMonths; i++)
        {
            previous = previous.AddMonths(-1);
            history.Add(await reports.IncomeStatementAsync(previous.Year, previous.Month, filter, cancellationToken).ConfigureAwait(false));
        }

        var rows = IncomeStatementBuilder.IncomeOrder.Select(g => (Group: g, IsIncome: true))
            .Concat(IncomeStatementBuilder.ExpenseOrder.Select(g => (Group: g, IsIncome: false)))
            .Select(r => new BudgetRow(
                r.Group,
                r.IsIncome,
                budget?.Planned(r.Group),
                Side(actual, r.Group, r.IsIncome),
                decimal.Round(history.Average(h => Side(h, r.Group, r.IsIncome)), 0)))
            .ToList();
        return new BudgetView(year, month, rows, budget is not null);
    }

    public async Task SaveAsync(int year, int month, IReadOnlyDictionary<BudgetGroup, decimal?> planned, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(planned);
        var budget = await budgets.FindAsync(year, month, cancellationToken).ConfigureAwait(false);
        if (budget is null)
        {
            budget = new MonthlyBudget(Guid.NewGuid(), year, month);
            budgets.Add(budget);
        }

        foreach (var (group, amount) in planned)
        {
            budget.Plan(group, amount);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>"Other" exists on both sides; pick the side the row is on.</summary>
    private static decimal Side(IncomeStatement statement, BudgetGroup group, bool income) =>
        (income ? statement.Income : statement.Expenses).Where(l => l.Group == group).Sum(l => l.AmountEur);
}
