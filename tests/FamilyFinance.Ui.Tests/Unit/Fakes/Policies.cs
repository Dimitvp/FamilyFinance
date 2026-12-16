using FamilyFinance.Application.Insurance;
using FamilyFinance.Domain.Insurance;

namespace FamilyFinance.Ui.Tests.Unit.Fakes;

/// <summary>Insurance policies for the tests: plausible numbers, only the ids and statements matter.</summary>
internal static class Policies
{
    public static readonly DateOnly Start = new(2021, 3, 1);

    public static PolicyValuation Statement(DateOnly asOf, decimal paidIn) =>
        new(asOf, Cash: 40m, Funds: [new FundHolding("Глобален фонд", "BG9000000001", Units: 100m, Price: 12.5m)], PaidIn: paidIn);

    public static InsurancePolicyInput Input(string number = "LI-1") => new(
        OwnerMemberId: null,
        Number: number,
        Insurer: "Булстрад Живот",
        Start: Start,
        TermYears: 20,
        Instalment: 150m,
        InstalmentsPerYear: 4,
        SumInsured: 20000m,
        Terms: new PolicyTerms(30m, 5m, 1m, 3, [80m, 50m], 2m, [0.5m]),
        Valuation: Statement(new DateOnly(2026, 3, 1), paidIn: 3000m));

    public static InsuranceOverview Overview(Guid id)
    {
        var today = new DateOnly(2026, 6, 1);
        var surrender = new SurrenderEstimate(today, InsuranceYear: 6, FundsValue: 1250m, Cash: 40m, FeePercent: 10m, Fee: 129m, Value: 1161m);
        var projection = new PolicyProjection(AnnualReturnPercent: 3m, Date: Start.AddYears(20), Value: 15000m, Paid: 8400m, Charges: 900m);
        return new InsuranceOverview(
            Id: id,
            OwnerMemberId: null,
            Number: "LI-1",
            Insurer: "Булстрад Живот",
            Start: Start,
            End: Start.AddYears(20),
            SumInsured: 20000m,
            Instalment: 150m,
            InstalmentsPerYear: 4,
            TotalInstalments: 80,
            InsuranceYear: 6,
            InstalmentsPaid: 21,
            Paid: 3150m,
            PaidByValuation: 3000m,
            Remaining: 8850m,
            Valuation: Statement(new DateOnly(2026, 3, 1), paidIn: 3000m),
            AdminFeeNowPercent: 1m,
            AdminFeeLaterPercent: 1m,
            EarlyYears: 3,
            SurrenderToday: surrender,
            FeeChange: null,
            UntilFeeChange: null,
            Scenarios: [new PolicyScenario(3m, projection, Alternative: 16000m)],
            AlternativeName: InsuranceService.AlternativeName,
            AlternativeTerPercent: InsuranceService.AlternativeTer);
    }

    public static PolicyMoney Money(Guid id, params PolicyValuation[] statements) => new(
        PolicyId: id,
        AccountName: "Булстрад",
        StatementDate: statements[^1].AsOf,
        StatementTotal: statements[^1].Total,
        TransfersSince: [],
        Now: statements[^1].Total,
        PaidInNow: statements[^1].PaidIn,
        WaitingNow: statements[^1].Cash,
        Statements: statements);
}
