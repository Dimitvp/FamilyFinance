using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Domain.Budgets;

/// <summary>A planned amount on one of Стойне's budget rows.</summary>
public sealed record BudgetLine(BudgetGroup Group, decimal Amount);

/// <summary>
/// Стойне's „Месечен бюджет“: written at the end of a month for the next one (planned income and expenses
/// per row), then compared with what really happened. One budget per month for the household.
/// </summary>
public sealed class MonthlyBudget : Entity
{
    private readonly List<BudgetLine> _lines = [];

    public MonthlyBudget(Guid id, int year, int month)
        : base(id)
    {
        if (month is < 1 or > 12)
        {
            throw new DomainException($"Month must be 1–12 (was {month}).");
        }

        Year = year;
        Month = month;
    }

    private MonthlyBudget()
    {
    }

    public int Year { get; private set; }

    public int Month { get; private set; }

    public IReadOnlyList<BudgetLine> Lines => _lines;

    public decimal? Planned(BudgetGroup group) => _lines.FirstOrDefault(l => l.Group == group)?.Amount;

    /// <summary>Sets a row's planned amount; null or zero removes the row.</summary>
    public void Plan(BudgetGroup group, decimal? amount)
    {
        if (amount < 0m)
        {
            throw new DomainException("Планираната сума не може да е отрицателна.");
        }

        _lines.RemoveAll(l => l.Group == group);
        if (amount is > 0m)
        {
            _lines.Add(new BudgetLine(group, decimal.Round(amount.Value, 2)));
        }
    }
}
