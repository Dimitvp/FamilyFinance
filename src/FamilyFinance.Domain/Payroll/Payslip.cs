using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;

namespace FamilyFinance.Domain.Payroll;

/// <summary>Where a payslip line sits on the slip.</summary>
public enum PayslipLineKind
{
    /// <summary>Paid in money and counted in "Всичко начисления" (основна заплата, клас, отпуск, бонус).</summary>
    Earning,

    /// <summary>Shown on the slip but not paid in cash or counted in the gross (ваучер за храна, FiHealth, прегледи).</summary>
    Benefit,

    /// <summary>Withheld from the employee's gross (ДДФЛ, осигуровки, допълнителна здравна застраховка).</summary>
    Deduction,

    /// <summary>Paid by the employer on top of the gross; part of the total labour cost.</summary>
    EmployerContribution,
}

/// <summary>What the money is for — the answer to "за какво ми удържат".</summary>
public enum PayPurpose
{
    None,
    IncomeTax,
    StatePension,
    SecondPillarPension,
    Health,
    SicknessAndMaternity,
    Unemployment,
    WorkAccident,

    /// <summary>The employer's ДОО line, which bundles pension, sickness and unemployment.</summary>
    SocialSecurity,
    Insurance,
}

/// <param name="Code">Code printed on the slip (101, 301…); 0 when the slip has none.</param>
/// <param name="Rate">Percentage as printed (6.58 means 6.58 %), when the line is a rate.</param>
/// <param name="Quantity">Days or other measure as printed ("20 д").</param>
public sealed record PayslipLine(int Code, string Name, PayslipLineKind Kind, PayPurpose Purpose, decimal Amount, decimal? Rate = null, string? Quantity = null);

/// <summary>
/// One month's payslip. Gross, deductions and net are derived from the lines, so the totals printed on the slip
/// become a check: <see cref="NetDiscrepancy"/> shows a typo the moment the lines stop adding up.
/// </summary>
public sealed class Payslip : Entity
{
    private readonly List<PayslipLine> _lines = [];

    public Payslip(Guid id, Ownership owner, string employer, int year, int month, Currency currency)
        : base(id)
    {
        Owner = owner;
        Employer = Guard.NotBlank(employer, nameof(employer));
        SetPeriod(year, month);
        Currency = currency;
    }

    private Payslip()
    {
        Employer = string.Empty;
        Currency = Currency.Eur;
    }

    public Ownership Owner { get; private set; }

    public string Employer { get; private set; }

    public int Year { get; private set; }

    public int Month { get; private set; }

    public Currency Currency { get; private set; }

    public decimal BaseSalary { get; private set; }

    /// <summary>Осигурителен доход: the capped base the contributions are calculated on.</summary>
    public decimal InsurableIncome { get; private set; }

    /// <summary>Нетна сума за получаване as printed on the slip.</summary>
    public decimal StatedNet { get; private set; }

    public IReadOnlyList<PayslipLine> Lines => _lines;

    public Money Gross => Sum(PayslipLineKind.Earning);

    public Money Benefits => Sum(PayslipLineKind.Benefit);

    public Money Deductions => Sum(PayslipLineKind.Deduction);

    public Money EmployerContributions => Sum(PayslipLineKind.EmployerContribution);

    public Money Net => Gross - Deductions;

    /// <summary>Брутно + осигуровки на работодателя: what the job costs the employer.</summary>
    public Money TotalLabourCost => Gross + EmployerContributions;

    /// <summary>Gross minus the employee's social contributions; the base for the 10 % flat tax.</summary>
    public Money TaxBase => Gross - Withheld(p => p is not PayPurpose.IncomeTax and not PayPurpose.Insurance);

    public Money NetDiscrepancy => new Money(StatedNet, Currency) - Net;

    public bool IsConsistent => NetDiscrepancy.IsZero;

    public Money Withheld(PayPurpose purpose) => Withheld(p => p == purpose);

    public Money EmployerPaid(PayPurpose purpose) =>
        Total(_lines.Where(l => l.Kind == PayslipLineKind.EmployerContribution && l.Purpose == purpose));

    public void SetPeriod(int year, int month)
    {
        if (year is < 2000 or > 2100)
        {
            throw new DomainException($"Year {year} is out of range.");
        }

        if (month is < 1 or > 12)
        {
            throw new DomainException($"Month must be between 1 and 12 (was {month}).");
        }

        Year = year;
        Month = month;
    }

    public void SetSummary(decimal baseSalary, decimal insurableIncome, decimal statedNet)
    {
        if (baseSalary < 0m || insurableIncome < 0m || statedNet < 0m)
        {
            throw new DomainException("Payslip amounts must not be negative.");
        }

        BaseSalary = baseSalary;
        InsurableIncome = insurableIncome;
        StatedNet = statedNet;
    }

    public void ReplaceLines(IEnumerable<PayslipLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var list = lines.ToList();
        foreach (var line in list)
        {
            Guard.NotBlank(line.Name, nameof(line.Name));
            if (line.Amount < 0m)
            {
                throw new DomainException($"Line „{line.Name}“ must not be negative.");
            }
        }

        _lines.Clear();
        _lines.AddRange(list);
    }

    public void ChangeEmployer(string employer) => Employer = Guard.NotBlank(employer, nameof(employer));

    public void ChangeOwner(Ownership owner) => Owner = owner;

    private Money Withheld(Func<PayPurpose, bool> purpose) =>
        Total(_lines.Where(l => l.Kind == PayslipLineKind.Deduction && purpose(l.Purpose)));

    private Money Sum(PayslipLineKind kind) => Total(_lines.Where(l => l.Kind == kind));

    private Money Total(IEnumerable<PayslipLine> lines) => new(lines.Sum(l => l.Amount), Currency);
}
