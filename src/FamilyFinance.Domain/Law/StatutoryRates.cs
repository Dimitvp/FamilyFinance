using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Payroll;
using FamilyFinance.Domain.Pensions;

namespace FamilyFinance.Domain.Law;

/// <summary>
/// The yearly figures of the social-security and tax laws the app calculates with (Bulgaria: ЗБДОО, КСО, ЗДДФЛ).
/// They change with each year's budget, so they are data the user can update rather than numbers in the code;
/// a set applies from <see cref="ValidFrom"/> until the next one. Amounts are in the base currency.
/// </summary>
public sealed class StatutoryRates : Entity
{
    public StatutoryRates(Guid id, DateOnly validFrom, decimal minimumInsurableIncome, decimal pensionsFundRate,
        decimal employeeContributions, decimal incomeTax, decimal maximumInsurableIncome, string? source = null)
        : base(id)
    {
        Change(validFrom, minimumInsurableIncome, pensionsFundRate, employeeContributions, incomeTax, maximumInsurableIncome, source);
    }

    private StatutoryRates()
        : base(Guid.NewGuid())
    {
    }

    public DateOnly ValidFrom { get; private set; }

    /// <summary>Minimum monthly insurable income of self-insured persons — what bought-back service is paid on.</summary>
    public decimal MinimumInsurableIncome { get; private set; }

    /// <summary>Rate of the "Пенсии" fund for people born after 1959 (0.148), paid on bought-back service.</summary>
    public decimal PensionsFundRate { get; private set; }

    /// <summary>The employee's own contributions on a payslip (ДОО, ОЗМ, безработица, ДЗПО, ЗО): 0.1378.</summary>
    public decimal EmployeeContributions { get; private set; }

    /// <summary>Flat income tax: 0.10.</summary>
    public decimal IncomeTax { get; private set; }

    /// <summary>Maximum monthly insurable income contributions stop at.</summary>
    public decimal MaximumInsurableIncome { get; private set; }

    /// <summary>Where the figures come from (law, issue of Държавен вестник).</summary>
    public string? Source { get; private set; }

    /// <summary>The rates as the payroll estimate uses them.</summary>
    public EmployeeRates Employee => new(EmployeeContributions, IncomeTax, MaximumInsurableIncome);

    /// <summary>The rates as buying back missing service uses them.</summary>
    public BuyBackRates BuyBack => new(MinimumInsurableIncome, PensionsFundRate);

    public void Change(DateOnly validFrom, decimal minimumInsurableIncome, decimal pensionsFundRate,
        decimal employeeContributions, decimal incomeTax, decimal maximumInsurableIncome, string? source)
    {
        MinimumInsurableIncome = Guard.Positive(minimumInsurableIncome, nameof(minimumInsurableIncome));
        MaximumInsurableIncome = Guard.Positive(maximumInsurableIncome, nameof(maximumInsurableIncome));
        if (MaximumInsurableIncome < MinimumInsurableIncome)
        {
            throw new DomainException("Максималният осигурителен доход не може да е под минималния.");
        }

        PensionsFundRate = Rate(pensionsFundRate, "Ставката за фонд „Пенсии“");
        EmployeeContributions = Rate(employeeContributions, "Личните осигуровки");
        IncomeTax = Rate(incomeTax, "Данъкът");
        ValidFrom = validFrom;
        Source = string.IsNullOrWhiteSpace(source) ? null : source.Trim();
    }

    /// <summary>The figures in force on a date: the latest set that started by then, or the earliest one before any.</summary>
    public static StatutoryRates? InForce(IEnumerable<StatutoryRates> all, DateOnly on)
    {
        ArgumentNullException.ThrowIfNull(all);
        var ordered = all.OrderBy(r => r.ValidFrom).ToList();
        return ordered.LastOrDefault(r => r.ValidFrom <= on) ?? ordered.FirstOrDefault();
    }

    /// <summary>
    /// Bulgaria's figures the app ships with, so a new installation works before anyone opens the settings:
    /// to 31.07.2026 the 2025 ones extended into 2026; from 01.08.2026 the 2026 ЗБДОО (ДВ бр. 68/28.07.2026).
    /// </summary>
    public static IReadOnlyList<StatutoryRates> BulgariaDefaults() =>
    [
        new(new Guid("6a1f8a52-58c3-4d36-9d6a-0d5c0b2f2601"), new DateOnly(2026, 1, 1), 550.66m, 0.148m, 0.1378m, 0.10m, 2111.64m,
            "2025 г., удължени за 2026 г. до приемането на бюджета (1 077 / 4 130 лв.)"),
        new(new Guid("6a1f8a52-58c3-4d36-9d6a-0d5c0b2f2608"), new DateOnly(2026, 8, 1), 620.20m, 0.148m, 0.1378m, 0.10m, 2300m,
            "ЗБДОО 2026, ДВ бр. 68 от 28.07.2026"),
    ];

    private static decimal Rate(decimal value, string what) =>
        value is > 0m and < 1m ? value : throw new DomainException($"{what} трябва да е между 0 и 100 %.");
}
