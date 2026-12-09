using FamilyFinance.Application.Reports;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Application.Tests;

public sealed class IncomeStatementBuilderTests
{
    [Fact]
    public void Build_PutsEachAmountOnStoyneRows()
    {
        var statement = IncomeStatementBuilder.Build(2026, 11,
        [
            new(EntryKind.Income, BudgetGroup.Salary, 2534.65m),
            new(EntryKind.Withheld, BudgetGroup.Salary, 455.35m),
            new(EntryKind.Income, BudgetGroup.Utilities, 10m),
            new(EntryKind.Expense, BudgetGroup.Food, 600m),
            new(EntryKind.Refund, BudgetGroup.Food, 100m),
            new(EntryKind.LoanPayment, BudgetGroup.LoanPayments, 179.61m),
            new(EntryKind.Expense, BudgetGroup.Bonus, 5m),
        ]);

        Assert.Equal([BudgetGroup.Salary, BudgetGroup.Other], statement.Income.Select(l => l.Group));
        Assert.Equal(2990m, statement.Amount(BudgetGroup.Salary));
        Assert.Equal(
            [(BudgetGroup.TaxesAndContributions, 455.35m), (BudgetGroup.LoanPayments, 179.61m), (BudgetGroup.Food, 500m), (BudgetGroup.Other, 5m)],
            statement.Expenses.Select(l => (l.Group, l.AmountEur)));
        Assert.Equal((3000m, 1139.96m, 1860.04m, 62.0m), (statement.TotalIncome, statement.TotalExpenses, statement.NetCashFlow, statement.SavingsRatePercent!.Value));
        Assert.Equal(43.9m, statement.Expenses.Single(l => l.Group == BudgetGroup.Food).SharePercent);
    }

    [Fact]
    public void Build_WithNothing_IsEmptyWithoutSavingsRate()
    {
        var statement = IncomeStatementBuilder.Build(2026, 11, []);

        Assert.Empty(statement.Income);
        Assert.Null(statement.SavingsRatePercent);
    }
}
