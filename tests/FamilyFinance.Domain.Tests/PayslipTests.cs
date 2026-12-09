using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Payroll;

namespace FamilyFinance.Domain.Tests;

/// <summary>Invented figures laid out like a Bulgarian "СТИЛ Уеб" payslip (no real salary data in the repo).</summary>
public sealed class PayslipTests
{
    private static Payslip Sample(decimal statedNet = 1609.56m)
    {
        var slip = new Payslip(Guid.NewGuid(), Ownership.Shared, "Example Ltd", 2026, 10, Currency.Eur);
        slip.SetSummary(baseSalary: 2000m, insurableIncome: 2100m, statedNet: statedNet);
        slip.ReplaceLines(
        [
            new(101, "Основна заплата", PayslipLineKind.Earning, PayPurpose.None, 2000.00m, Quantity: "20 д"),
            new(102, "% клас", PayslipLineKind.Earning, PayPurpose.None, 100.00m, 5m),
            new(118, "Ваучер за храна", PayslipLineKind.Benefit, PayPurpose.None, 50.00m),
            new(301, "ДДФЛ", PayslipLineKind.Deduction, PayPurpose.IncomeTax, 181.06m, 10m),
            new(303, "ДЗПО в УПФ", PayslipLineKind.Deduction, PayPurpose.SecondPillarPension, 46.20m, 2.2m),
            new(304, "ЗО", PayslipLineKind.Deduction, PayPurpose.Health, 67.20m, 3.2m),
            new(311, "ДОО пенсии", PayslipLineKind.Deduction, PayPurpose.StatePension, 138.18m, 6.58m),
            new(312, "ДОО ОЗМ", PayslipLineKind.Deduction, PayPurpose.SicknessAndMaternity, 29.40m, 1.4m),
            new(313, "ДОО Безработица", PayslipLineKind.Deduction, PayPurpose.Unemployment, 8.40m, 0.4m),
            new(314, "Здравна застраховка фамилия", PayslipLineKind.Deduction, PayPurpose.Insurance, 20.00m),
            new(0, "ДОО", PayslipLineKind.EmployerContribution, PayPurpose.SocialSecurity, 229.32m, 10.92m),
            new(0, "ДОО фонд ТЗПБ", PayslipLineKind.EmployerContribution, PayPurpose.WorkAccident, 8.40m, 0.4m),
            new(0, "ДЗПО в УПФ", PayslipLineKind.EmployerContribution, PayPurpose.SecondPillarPension, 58.80m, 2.8m),
            new(0, "ЗО", PayslipLineKind.EmployerContribution, PayPurpose.Health, 100.80m, 4.8m),
        ]);
        return slip;
    }

    [Fact]
    public void Totals_AreDerivedFromLines_AndBenefitsStayOutOfGross()
    {
        var slip = Sample();

        Assert.Equal(Money.Eur(2100.00m), slip.Gross);
        Assert.Equal(Money.Eur(50.00m), slip.Benefits);
        Assert.Equal(Money.Eur(490.44m), slip.Deductions);
        Assert.Equal(Money.Eur(1609.56m), slip.Net);
        Assert.True(slip.IsConsistent);
    }

    [Fact]
    public void TaxBase_IsGrossMinusSocialContributions_NotMinusVoluntaryInsurance()
    {
        var slip = Sample();

        Assert.Equal(Money.Eur(1810.62m), slip.TaxBase);
        Assert.Equal(slip.TaxBase.Multiply(0.10m), slip.Withheld(PayPurpose.IncomeTax));
    }

    [Fact]
    public void TotalLabourCost_AddsEmployerContributions()
    {
        var slip = Sample();

        Assert.Equal(Money.Eur(397.32m), slip.EmployerContributions);
        Assert.Equal(Money.Eur(2497.32m), slip.TotalLabourCost);
        Assert.Equal(Money.Eur(105.00m), slip.Withheld(PayPurpose.SecondPillarPension) + slip.EmployerPaid(PayPurpose.SecondPillarPension));
    }

    [Fact]
    public void NetDiscrepancy_FlagsATypo()
    {
        var slip = Sample(statedNet: 1690.56m);

        Assert.False(slip.IsConsistent);
        Assert.Equal(Money.Eur(81.00m), slip.NetDiscrepancy);
    }

    [Theory]
    [InlineData(2026, 0)]
    [InlineData(2026, 13)]
    [InlineData(1999, 5)]
    public void InvalidPeriod_IsRejected(int year, int month) =>
        Assert.Throws<DomainException>(() => new Payslip(Guid.NewGuid(), Ownership.Shared, "Example Ltd", year, month, Currency.Eur));

    [Fact]
    public void NegativeLine_IsRejected() =>
        Assert.Throws<DomainException>(() => Sample().ReplaceLines([new(101, "Заплата", PayslipLineKind.Earning, PayPurpose.None, -1m)]));
}
