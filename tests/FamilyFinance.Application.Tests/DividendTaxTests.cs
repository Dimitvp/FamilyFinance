using FamilyFinance.Application.Investments;

namespace FamilyFinance.Application.Tests;

public sealed class DividendTaxTests
{
    [Fact]
    public void NothingKeptAbroad_TheWholeFivePercentIsDueHere() =>
        Assert.Equal((5m, 0m, 5m), Parts(DividendTax.For(gross: 100m, withheldAbroad: 0m)));

    [Fact]
    public void LessThanFivePercentKeptAbroad_OnlyTheDifferenceIsDue() =>
        Assert.Equal((5m, 2m, 3m), Parts(DividendTax.For(gross: 100m, withheldAbroad: 2m)));

    [Fact]
    public void MoreThanFivePercentKeptAbroad_NothingIsDue_AndNothingComesBack() =>
        // e.g. 15 % kept on a US dividend: the credit stops at the Bulgarian 5 %.
        Assert.Equal((5m, 5m, 0m), Parts(DividendTax.For(gross: 100m, withheldAbroad: 15m)));

    private static (decimal Tax, decimal Credit, decimal Due) Parts(DividendTaxLine line) => (line.BulgarianTax, line.Credit, line.DueInBulgaria);
}
