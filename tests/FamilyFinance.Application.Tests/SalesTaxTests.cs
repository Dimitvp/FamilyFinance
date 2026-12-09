using FamilyFinance.Application.Investments;

namespace FamilyFinance.Application.Tests;

public sealed class SalesTaxTests
{
    [Fact]
    public void LossesReduceProfits_ThenTenPercentCosts_ThenTenPercentTax()
    {
        var result = SalesTax.For([300m, -100m, 50m]);

        Assert.Equal((350m, 100m, 225m, 22.50m), (result.Profits, result.Losses, result.TaxableIncome, result.Tax));
    }

    [Fact]
    public void AYearInLoss_OwesNothing() =>
        Assert.Equal(0m, SalesTax.For([-80m, 20m]).Tax);
}
