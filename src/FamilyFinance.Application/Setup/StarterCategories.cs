using FamilyFinance.Application.Reports;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Application.Setup;

/// <summary>
/// A first set of categories for a new household: one per row of Стойне's budget table („Умни пари“), named as the
/// row, so the monthly budget fills in from the start. Every category can be renamed, split or removed later.
/// </summary>
public static class StarterCategories
{
    /// <summary>Withheld from pay; only useful with payslips, so not ticked by default.</summary>
    public static bool IsSuggested(CategoryData category) => category?.Group != BudgetGroup.TaxesAndContributions;

    public static IReadOnlyList<CategoryData> All { get; } =
    [
        Income(BudgetGroup.Salary),
        Income(BudgetGroup.Bonus),
        Income(BudgetGroup.PassiveIncome),
        new(BudgetGroupNames.Of(BudgetGroup.Other, isIncome: true), CategoryKind.Income, BudgetGroup.Other),
        Expense(BudgetGroup.Food),
        Expense(BudgetGroup.Utilities),
        Expense(BudgetGroup.LoanPayments),
        Expense(BudgetGroup.Children),
        Expense(BudgetGroup.DailySpending),
        Expense(BudgetGroup.HomeMaintenance),
        Expense(BudgetGroup.FuelAndRepairs),
        Expense(BudgetGroup.CarMaintenance),
        Expense(BudgetGroup.CarTaxesAndInsurance),
        Expense(BudgetGroup.Clothes),
        Expense(BudgetGroup.HomeInsurance),
        Expense(BudgetGroup.Holidays),
        Expense(BudgetGroup.Entertainment),
        Expense(BudgetGroup.SportAndCosmetics),
        Expense(BudgetGroup.TaxesAndContributions),
        new(BudgetGroupNames.Of(BudgetGroup.Other, isIncome: false), CategoryKind.Expense, BudgetGroup.Other),
    ];

    private static CategoryData Income(BudgetGroup group) => new(BudgetGroupNames.Of(group), CategoryKind.Income, group);

    private static CategoryData Expense(BudgetGroup group) => new(BudgetGroupNames.Of(group), CategoryKind.Expense, group);
}
