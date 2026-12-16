using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Payroll;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Application.Payroll;

public sealed record PayslipInput(
    Guid? OwnerMemberId,
    string Employer,
    int Year,
    int Month,
    decimal BaseSalary,
    decimal InsurableIncome,
    decimal StatedNet,
    IReadOnlyList<PayslipLine> Lines);

/// <summary>
/// Where one month's gross went. Employee-side groups add up to the gross:
/// Net + IncomeTax + StatePension + SecondPillar + Health + OtherSocial + Insurance = Gross.
/// </summary>
public sealed record PayslipSummary(
    Guid Id,
    int Year,
    int Month,
    string Employer,
    Guid? OwnerMemberId,
    decimal Gross,
    decimal Net,
    decimal IncomeTax,
    decimal StatePension,
    decimal SecondPillar,
    decimal Health,
    decimal OtherSocial,
    decimal Insurance,
    decimal Benefits,
    decimal EmployerContributions,
    decimal EmployerSecondPillar,
    decimal TotalLabourCost,
    decimal InsurableIncome,
    decimal NetDiscrepancy,
    decimal? ReceivedOnAccount)
{
    /// <summary>Net on the slip minus what actually arrived on the account (null when no salary income was found).</summary>
    public decimal? ReceivedDifference => ReceivedOnAccount is { } received ? received - Net : null;
}

public sealed record PayrollOverview(int Year, IReadOnlyList<int> Years, IReadOnlyList<PayslipSummary> Months, PayslipSummary? Total);

/// <summary>Payslips: CRUD plus the "колко ми удържат и за какво" breakdown by month and year.</summary>
public interface IPayrollService
{
    Task<PayrollOverview> GetOverviewAsync(int? year, OwnerFilter filter, CancellationToken cancellationToken);

    Task<PayslipInput> GetForEditAsync(Guid id, CancellationToken cancellationToken);

    Task<Guid> CreateAsync(PayslipInput input, CancellationToken cancellationToken);

    Task UpdateAsync(Guid id, PayslipInput input, CancellationToken cancellationToken);

    Task DeleteAsync(Guid id, CancellationToken cancellationToken);
}

/// <inheritdoc cref="IPayrollService"/>
public sealed class PayrollService(IPayslipRepository payslips, ITransactionQueries transactions, IUnitOfWork unitOfWork, Currencies.BaseCurrency baseCurrency)
    : IPayrollService
{
    /// <summary>Income categories that hold the salary transfer (Money Manager uses "💰 Salary").</summary>
    private static readonly string[] SalaryCategoryNames = ["salary", "заплат"];

    public async Task<PayrollOverview> GetOverviewAsync(int? year, OwnerFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var visible = (await payslips.ListAsync(cancellationToken).ConfigureAwait(false)).Where(p => filter.Matches(p.Owner)).ToList();
        var years = visible.Select(p => p.Year).Distinct().OrderDescending().ToList();
        var selectedYear = year is { } y && years.Contains(y) ? y : years.FirstOrDefault(DateTime.Today.Year);

        var months = new List<PayslipSummary>();
        foreach (var slip in visible.Where(p => p.Year == selectedYear).OrderBy(p => p.Month))
        {
            var received = await ReceivedSalaryAsync(slip, cancellationToken).ConfigureAwait(false);
            months.Add(Summarize(slip, received));
        }

        return new PayrollOverview(selectedYear, years, months, months.Count == 0 ? null : Add(months));
    }

    public async Task<PayslipInput> GetForEditAsync(Guid id, CancellationToken cancellationToken)
    {
        var slip = await FindAsync(id, cancellationToken).ConfigureAwait(false);
        return new PayslipInput(slip.Owner.MemberId, slip.Employer, slip.Year, slip.Month, slip.BaseSalary, slip.InsurableIncome, slip.StatedNet, slip.Lines.ToList());
    }

    public async Task<Guid> CreateAsync(PayslipInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var slip = new Payslip(Guid.NewGuid(), Ownership.FromNullable(input.OwnerMemberId), input.Employer, input.Year, input.Month, baseCurrency.Value);
        Apply(slip, input);
        payslips.Add(slip);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return slip.Id;
    }

    public async Task UpdateAsync(Guid id, PayslipInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var slip = await FindAsync(id, cancellationToken).ConfigureAwait(false);
        slip.ChangeOwner(Ownership.FromNullable(input.OwnerMemberId));
        slip.ChangeEmployer(input.Employer);
        slip.SetPeriod(input.Year, input.Month);
        Apply(slip, input);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        payslips.Remove(await FindAsync(id, cancellationToken).ConfigureAwait(false));
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    internal static void Apply(Payslip slip, PayslipInput input)
    {
        slip.SetSummary(input.BaseSalary, input.InsurableIncome, input.StatedNet);
        slip.ReplaceLines(input.Lines);
    }

    private static PayslipSummary Summarize(Payslip p, decimal? received) => new(
        p.Id,
        p.Year,
        p.Month,
        p.Employer,
        p.Owner.MemberId,
        p.Gross.Amount,
        p.Net.Amount,
        p.Withheld(PayPurpose.IncomeTax).Amount,
        p.Withheld(PayPurpose.StatePension).Amount,
        p.Withheld(PayPurpose.SecondPillarPension).Amount,
        p.Withheld(PayPurpose.Health).Amount,
        (p.Withheld(PayPurpose.SicknessAndMaternity) + p.Withheld(PayPurpose.Unemployment) + p.Withheld(PayPurpose.WorkAccident) + p.Withheld(PayPurpose.SocialSecurity)).Amount,
        p.Withheld(PayPurpose.Insurance).Amount + p.Withheld(PayPurpose.None).Amount,
        p.Benefits.Amount,
        p.EmployerContributions.Amount,
        p.EmployerPaid(PayPurpose.SecondPillarPension).Amount,
        p.TotalLabourCost.Amount,
        p.InsurableIncome,
        p.NetDiscrepancy.Amount,
        received);

    private static PayslipSummary Add(List<PayslipSummary> m)
    {
        var withReceived = m.Where(x => x.ReceivedOnAccount is not null).ToList();
        return new(
            Guid.Empty, m[0].Year, 0, string.Empty, null,
            m.Sum(x => x.Gross), m.Sum(x => x.Net), m.Sum(x => x.IncomeTax), m.Sum(x => x.StatePension), m.Sum(x => x.SecondPillar),
            m.Sum(x => x.Health), m.Sum(x => x.OtherSocial), m.Sum(x => x.Insurance), m.Sum(x => x.Benefits),
            m.Sum(x => x.EmployerContributions), m.Sum(x => x.EmployerSecondPillar), m.Sum(x => x.TotalLabourCost),
            m.Sum(x => x.InsurableIncome), m.Sum(x => x.NetDiscrepancy),
            withReceived.Count == m.Count ? withReceived.Sum(x => x.ReceivedOnAccount) : null);
    }

    /// <summary>A month's salary is paid at the start of the next month, so look there.</summary>
    private async Task<decimal?> ReceivedSalaryAsync(Payslip slip, CancellationToken cancellationToken)
    {
        var payday = new DateOnly(slip.Year, slip.Month, 1).AddMonths(1);
        var owner = slip.Owner.MemberId is { } member ? OwnerFilter.Of(member) : OwnerFilter.Shared;
        var income = await transactions.GetByCategoryAsync(payday.Year, payday.Month, TransactionKind.Income, owner, cancellationToken).ConfigureAwait(false);
        var salary = income.Where(c => SalaryCategoryNames.Any(n => c.Category.Contains(n, StringComparison.OrdinalIgnoreCase))).ToList();
        return salary.Count == 0 ? null : salary.Sum(c => c.AmountEur);
    }

    private async Task<Payslip> FindAsync(Guid id, CancellationToken cancellationToken) =>
        await payslips.GetAsync(id, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Payslip", id);
}
