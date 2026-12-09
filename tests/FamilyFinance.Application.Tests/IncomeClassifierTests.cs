using FamilyFinance.Application.IncomeReview;

namespace FamilyFinance.Application.Tests;

public sealed class IncomeClassifierTests
{
    [Theory]
    [InlineData("От входа, касиер", IncomeTreatment.KeepIncome, IncomeClassifier.TreasurerCategory)]
    [InlineData("На заем от входа", IncomeTreatment.Loan, "входа")]
    [InlineData("На заем от иван", IncomeTreatment.Loan, "иван")]
    [InlineData("Мишо за покрива", IncomeTreatment.HeldForOthers, null)]
    [InlineData("Данъци Валя", IncomeTreatment.HeldForOthers, null)]
    [InlineData("Възстановяване fihealth", IncomeTreatment.Refund, "Health")]
    [InlineData("Възст. На р-ди за мед. Стоки и услуги", IncomeTreatment.Refund, "Health")]
    [InlineData("Рефънд за плуването", IncomeTreatment.Refund, "Sport")]
    [InlineData("Върната фланелка лидъл", IncomeTreatment.Refund, "Apparel")]
    [InlineData("От Ванката за пицата", IncomeTreatment.Refund, "Food")]
    [InlineData("Мими ми връща за прожектора", IncomeTreatment.Refund, "Other")]
    [InlineData("Начално салдо", IncomeTreatment.BalanceAdjustment, null)]
    [InlineData("Ваучери", IncomeTreatment.KeepIncome, null)]
    [InlineData("Изплащане на лихва", IncomeTreatment.KeepIncome, null)]
    [InlineData(null, IncomeTreatment.KeepIncome, null)]
    public void Guess_ReadsTheNote(string? note, IncomeTreatment treatment, string? hint)
    {
        var guess = IncomeClassifier.Guess(note);

        Assert.Equal(treatment, guess.Treatment);
        Assert.Equal(hint, guess.Hint);
    }
}
