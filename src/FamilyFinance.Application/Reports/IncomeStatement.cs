using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Application.Reports;

/// <summary>How an amount enters the statement.</summary>
public enum EntryKind
{
    Income,
    Expense,

    /// <summary>Money back for an expense: lowers its row.</summary>
    Refund,

    /// <summary>Transfer into a loan account: the „Вноски по кредити“ row.</summary>
    LoanPayment,

    /// <summary>Tax and contributions withheld from a salary that arrived net: added to the salary and shown as their own expense.</summary>
    Withheld,
}

public sealed record StatementEntry(EntryKind Kind, BudgetGroup Group, decimal AmountEur);

/// <param name="SharePercent">Share of total income (income rows) or of total expenses (expense rows).</param>
public sealed record StatementLine(BudgetGroup Group, decimal AmountEur, decimal SharePercent);

/// <summary>
/// Стойне's „Отчет за приходите и разходите“: income, expenses by his budget rows, and the net cash flow —
/// what is left to save. Taxes withheld from pay are shown on their own row, as in the book.
/// </summary>
public sealed record IncomeStatement(int Year, int Month, IReadOnlyList<StatementLine> Income, IReadOnlyList<StatementLine> Expenses)
{
    public decimal TotalIncome => Income.Sum(l => l.AmountEur);

    public decimal TotalExpenses => Expenses.Sum(l => l.AmountEur);

    public decimal NetCashFlow => TotalIncome - TotalExpenses;

    /// <summary>Net cash flow as a share of income (Стойне: pay yourself first, at least 10 %).</summary>
    public decimal? SavingsRatePercent => TotalIncome > 0m ? decimal.Round(NetCashFlow / TotalIncome * 100m, 1) : null;

    public decimal Amount(BudgetGroup group) =>
        Income.Concat(Expenses).Where(l => l.Group == group).Sum(l => l.AmountEur);
}

public static class IncomeStatementBuilder
{
    /// <summary>Income rows in the book's order; any other group with income counts as „Други приходи“.</summary>
    public static IReadOnlyList<BudgetGroup> IncomeOrder { get; } = [BudgetGroup.Salary, BudgetGroup.Bonus, BudgetGroup.PassiveIncome, BudgetGroup.Other];

    /// <summary>Expense rows in the order of Стойне's monthly statement, „Разни“ last.</summary>
    public static IReadOnlyList<BudgetGroup> ExpenseOrder { get; } =
    [
        BudgetGroup.TaxesAndContributions, BudgetGroup.Utilities, BudgetGroup.LoanPayments, BudgetGroup.Food, BudgetGroup.Children,
        BudgetGroup.DailySpending, BudgetGroup.HomeMaintenance, BudgetGroup.FuelAndRepairs, BudgetGroup.CarMaintenance,
        BudgetGroup.CarTaxesAndInsurance, BudgetGroup.Clothes, BudgetGroup.HomeInsurance, BudgetGroup.Holidays,
        BudgetGroup.Entertainment, BudgetGroup.SportAndCosmetics, BudgetGroup.Other,
    ];

    public static IncomeStatement Build(int year, int month, IEnumerable<StatementEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var income = new Dictionary<BudgetGroup, decimal>();
        var expenses = new Dictionary<BudgetGroup, decimal>();
        foreach (var e in entries)
        {
            switch (e.Kind)
            {
                case EntryKind.Income:
                    Add(income, IncomeOrder.Contains(e.Group) ? e.Group : BudgetGroup.Other, e.AmountEur);
                    break;
                case EntryKind.Expense:
                    Add(expenses, ExpenseRow(e.Group), e.AmountEur);
                    break;
                case EntryKind.Refund:
                    Add(expenses, ExpenseRow(e.Group), -e.AmountEur);
                    break;
                case EntryKind.LoanPayment:
                    Add(expenses, BudgetGroup.LoanPayments, e.AmountEur);
                    break;
                case EntryKind.Withheld:
                    Add(income, BudgetGroup.Salary, e.AmountEur);
                    Add(expenses, BudgetGroup.TaxesAndContributions, e.AmountEur);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(entries), e.Kind, "Unknown entry kind.");
            }
        }

        return new IncomeStatement(year, month, Lines(income, IncomeOrder), Lines(expenses, ExpenseOrder));
    }

    /// <summary>Income groups used on an expense (e.g. a mis-set category) land in „Разни“.</summary>
    private static BudgetGroup ExpenseRow(BudgetGroup group) => ExpenseOrder.Contains(group) ? group : BudgetGroup.Other;

    private static void Add(Dictionary<BudgetGroup, decimal> rows, BudgetGroup group, decimal amount) =>
        rows[group] = rows.GetValueOrDefault(group) + amount;

    private static List<StatementLine> Lines(Dictionary<BudgetGroup, decimal> rows, IReadOnlyList<BudgetGroup> order)
    {
        var total = rows.Values.Where(v => v > 0m).Sum();
        return order
            .Where(g => rows.TryGetValue(g, out var v) && v != 0m)
            .Select(g => new StatementLine(g, decimal.Round(rows[g], 2), total > 0m ? decimal.Round(rows[g] / total * 100m, 1) : 0m))
            .ToList();
    }
}

public interface IReportQueries
{
    Task<IncomeStatement> IncomeStatementAsync(int year, int month, Queries.OwnerFilter filter, CancellationToken cancellationToken);

    /// <summary>Latest payment into each loan account, by account id.</summary>
    Task<IReadOnlyDictionary<Guid, LoanPayment>> LoanPaymentsAsync(Queries.OwnerFilter filter, CancellationToken cancellationToken);

    /// <summary>
    /// What was recorded in each category over <paramref name="months"/> months from <paramref name="from"/>, in the
    /// base currency: income as income, spending net of refunds. Only the category itself, not its subcategories.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, decimal>> CategoryTotalsAsync(DateOnly from, int months, CancellationToken cancellationToken);
}
