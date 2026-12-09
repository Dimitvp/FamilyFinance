using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Reviews;

namespace FamilyFinance.Application.Tests;

public sealed class MonthFactsTests
{
    private static readonly MonthSummary November = new(2026, 11, IncomeEur: 3_000m, ExpenseEur: 2_100m, Items: [], LoanPaymentsEur: 300m);

    [Fact]
    public void LeftOverAndSavingsRate_CountLoanInstallments()
    {
        var facts = MonthFactsBuilder.Build(November, [], [], []);

        Assert.Equal(600m, facts.LeftOverEur);
        Assert.Equal(20m, facts.SavingsRatePercent);
        Assert.Null(facts.PreviousSpendingEur);
        Assert.Null(facts.UsualSpendingEur);
    }

    [Fact]
    public void UsualSpending_IgnoresEmptyMonths()
    {
        IReadOnlyList<MonthTotals> past =
        [
            new(2026, 8, 0m, 0m),
            new(2026, 9, 3_000m, 1_800m),
            new(2026, 10, 3_000m, 2_000m),
        ];

        var facts = MonthFactsBuilder.Build(November, past, [], []);

        Assert.Equal(2_000m, facts.PreviousSpendingEur);
        Assert.Equal(1_900m, facts.UsualSpendingEur);
    }

    [Fact]
    public void CategoryChanges_ShowTheBiggestMovesOnly()
    {
        IReadOnlyList<CategorySpending> now = [Spent("Храна", 700m), Spent("Ресторанти", 260m), Spent("Транспорт", 105m), Spent("Ток", 90m)];
        IReadOnlyList<CategorySpending> before = [Spent("Храна", 600m), Spent("Ресторанти", 120m), Spent("Транспорт", 100m), Spent("Дрехи", 150m)];

        var facts = MonthFactsBuilder.Build(November, [], now, before);

        Assert.Equal(["Ресторанти", "Храна", "Ток"], facts.SpentMore.Select(c => c.Category));
        Assert.Equal(140m, facts.SpentMore[0].ChangeEur);
        Assert.Equal(["Дрехи"], facts.SpentLess.Select(c => c.Category)); // transport moved by 5 €, too little to show
    }

    [Fact]
    public void ReviewText_HasTheNumbersAndNotes()
    {
        var facts = MonthFactsBuilder.Build(November, [], [], []);
        var view = new MonthlyReviewView(facts, "Платихме вноската навреме", "По-малко поръчки за храна", [], null);

        var text = ReviewText.For(view, "€");

        Assert.Contains("Приходи: 3 000 €", text.Replace(' ', ' '), StringComparison.Ordinal);
        Assert.Contains("(20 % от дохода)", text, StringComparison.Ordinal);
        Assert.Contains("По-малко поръчки за храна", text, StringComparison.Ordinal);
    }

    private static CategorySpending Spent(string category, decimal amount) => new(Guid.NewGuid(), category, amount, 0m, 1);
}
