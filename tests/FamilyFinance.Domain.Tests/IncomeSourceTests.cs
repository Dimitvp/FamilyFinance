using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Payroll;

namespace FamilyFinance.Domain.Tests;

public sealed class IncomeSourceTests
{
    [Fact]
    public void Estimate_InvertsContributionsAndTax()
    {
        var gross = NetToGrossEstimator.Estimate(1000m, new EmployeeRates(0.1378m, 0.10m, 2300m))!.Value;

        // Forward check: gross − 13.78 % contributions − 10 % tax on the rest gives the net back (to the cent).
        var afterContributions = gross * (1m - 0.1378m);
        Assert.Equal(1000m, decimal.Round(afterContributions * 0.9m, 2));
    }

    [Fact]
    public void Estimate_AboveTheCap_IsNotGuessed() =>
        Assert.Null(NetToGrossEstimator.Estimate(5000m, new EmployeeRates(0.1378m, 0.10m, 2300m)));

    [Fact]
    public void GrossBelowNet_IsRejected() =>
        Assert.Throws<DomainException>(() => new IncomeSource(Guid.NewGuid(), "Заплата", Ownership.Shared, 1000m, 900m));
}
