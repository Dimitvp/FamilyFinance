using FamilyFinance.Application.Pensions;

namespace FamilyFinance.Application.Tests;

public sealed class RetirementInvestmentsTests
{
    [Fact]
    public void FutureValue_GrowsTheSumAndThePayments()
    {
        Assert.Equal(1000m + 12m * 100m, decimal.Round(RetirementInvestmentsService.FutureValue(1000m, 100m, 0m, 12), 2));
        // 10 000 at 5 % a year for 10 years: 10 000 × 1.05^10 = 16 288.95
        Assert.Equal(16288.95m, decimal.Round(RetirementInvestmentsService.FutureValue(10000m, 0m, 5m, 120), 2));
        // 100 a month for a year at 12.68 % a year (1 % a month): 100 × (1.01^12 − 1) / 0.01 = 1 268.25
        Assert.Equal(1268.25m, decimal.Round(RetirementInvestmentsService.FutureValue(0m, 100m, 12.682503m, 12), 2));
    }
}
