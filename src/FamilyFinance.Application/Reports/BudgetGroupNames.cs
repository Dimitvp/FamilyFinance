using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Application.Reports;

/// <summary>Rows of Стойне's budget table as he names them in „Умни пари“.</summary>
public static class BudgetGroupNames
{
    /// <summary>„Други“ reads as „Други приходи“ or „Разни“ depending on the side (null: by the row alone).</summary>
    public static string Of(BudgetGroup group, bool? isIncome) => group == BudgetGroup.Other && isIncome is { } income
        ? (income ? "Други приходи" : "Разни")
        : Of(group);

    public static string Of(BudgetGroup group) => group switch
    {
        BudgetGroup.TaxesAndContributions => "Данъци и осигуровки",
        BudgetGroup.Salary => "Заплата",
        BudgetGroup.Bonus => "Бонуси",
        BudgetGroup.PassiveIncome => "Пасивен доход",
        BudgetGroup.Utilities => "Битови сметки",
        BudgetGroup.LoanPayments => "Вноски по кредити",
        BudgetGroup.Food => "Храна",
        BudgetGroup.Children => "Деца",
        BudgetGroup.DailySpending => "Ежедневни разходи",
        BudgetGroup.HomeMaintenance => "Поддръжка на дома",
        BudgetGroup.FuelAndRepairs => "Гориво и ремонти",
        BudgetGroup.CarMaintenance => "Поддръжка на колата",
        BudgetGroup.CarTaxesAndInsurance => "Данъци и застраховки на колата",
        BudgetGroup.Clothes => "Дрехи",
        BudgetGroup.HomeInsurance => "Застраховка на дома",
        BudgetGroup.Holidays => "Почивки",
        BudgetGroup.Entertainment => "Развлечения",
        BudgetGroup.SportAndCosmetics => "Спорт и козметика",
        BudgetGroup.Interest => "Лихви",
        _ => "Други",
    };
}
