using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;

namespace FamilyFinance.Domain.Insurance;

/// <summary>Units of one fund held in the policy, at a known price.</summary>
public sealed record FundHolding(string Fund, string? Isin, decimal Units, decimal Price)
{
    public decimal Value => decimal.Round(Units * Price, 2);
}

/// <summary>
/// Statement of the personal account ("Състояние на личната сметка"): money waiting to be invested plus fund units,
/// on a date. <paramref name="PaidIn"/> is every premium paid up to that date (the sum of "Платена сума" in the
/// payment plan), so the statement shows what the money earned.
/// </summary>
public sealed record PolicyValuation(DateOnly AsOf, decimal Cash, IReadOnlyList<FundHolding> Funds, decimal? PaidIn = null)
{
    public decimal FundsValue => Funds.Sum(f => f.Value);

    public decimal Total => Cash + FundsValue;

    /// <summary>Value above what was paid in (after the policy's charges); null without <see cref="PaidIn"/>.</summary>
    public decimal? Gain => PaidIn is { } paid ? Total - paid : null;
}

/// <summary>
/// Charges from the policy's general conditions (Приложение № 1). Percentages as printed (5.85 means 5.85 %).
/// </summary>
/// <param name="YearlyFixedFee">Charged at the start of every insurance year.</param>
/// <param name="AdminFeeEarlyPercent">Charged on the fund value at the end of each of the first <paramref name="EarlyYears"/> years.</param>
/// <param name="AdminFeeLatePercent">The same charge from the year after <paramref name="EarlyYears"/>.</param>
/// <param name="SurrenderFeePercents">Surrender fee on the units, by insurance year (index 0 = year 1); none after the list ends.</param>
/// <param name="SurrenderAdminPercent">Charged on surrendered units once the surrender fee no longer applies.</param>
/// <param name="RiskRates">Yearly risk rate by insurance year (рискова таблица), applied to the sum at risk.</param>
public sealed record PolicyTerms(
    decimal YearlyFixedFee,
    decimal AdminFeeEarlyPercent,
    decimal AdminFeeLatePercent,
    int EarlyYears,
    IReadOnlyList<decimal> SurrenderFeePercents,
    decimal SurrenderAdminPercent,
    IReadOnlyList<decimal> RiskRates)
{
    public decimal AdminFeePercent(int insuranceYear) => insuranceYear <= EarlyYears ? AdminFeeEarlyPercent : AdminFeeLatePercent;

    public decimal SurrenderFeePercent(int insuranceYear) =>
        insuranceYear >= 1 && insuranceYear <= SurrenderFeePercents.Count ? SurrenderFeePercents[insuranceYear - 1] : 0m;

    public decimal RiskRate(int insuranceYear) =>
        RiskRates.Count == 0 ? 0m : RiskRates[Math.Clamp(insuranceYear, 1, RiskRates.Count) - 1];
}

/// <summary>A life insurance linked to investment funds (unit-linked), paid in equal instalments.</summary>
public sealed class InsurancePolicy : Entity
{
    public InsurancePolicy(Guid id, Ownership owner, string number, string insurer, DateOnly start, int termYears,
        decimal instalment, int instalmentsPerYear, decimal sumInsured, PolicyTerms terms, PolicyValuation valuation)
        : base(id)
    {
        Owner = owner;
        Number = Guard.NotBlank(number, nameof(number));
        Insurer = Guard.NotBlank(insurer, nameof(insurer));
        Terms = terms;
        Valuation = valuation;
        Update(number, insurer, start, termYears, instalment, instalmentsPerYear, sumInsured, terms, valuation);
    }

    private InsurancePolicy()
    {
        Number = string.Empty;
        Insurer = string.Empty;
        Terms = null!;
        Valuation = null!;
    }

    public Ownership Owner { get; private set; }

    public string Number { get; private set; }

    public string Insurer { get; private set; }

    public DateOnly Start { get; private set; }

    public int TermYears { get; private set; }

    public decimal Instalment { get; private set; }

    public int InstalmentsPerYear { get; private set; }

    /// <summary>Застрахователна сума — paid on death if higher than the account.</summary>
    public decimal SumInsured { get; private set; }

    public PolicyTerms Terms { get; private set; }

    private readonly List<PolicyValuation> _statements = [];

    /// <summary>The latest statement.</summary>
    public PolicyValuation Valuation { get; private set; }

    /// <summary>Every statement entered, oldest first (the latest is <see cref="Valuation"/>).</summary>
    public IReadOnlyList<PolicyValuation> Statements =>
        _statements.Any(s => s.AsOf == Valuation.AsOf) ? _statements.OrderBy(s => s.AsOf).ToList() : [.. _statements.Append(Valuation).OrderBy(s => s.AsOf)];

    /// <summary>Keeps a statement in the history (replacing one of the same date); the newest becomes the current one.</summary>
    public void RecordStatement(PolicyValuation statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        if (statement.Cash < 0m || statement.PaidIn < 0m || statement.Funds.Any(f => f.Units < 0m || f.Price < 0m))
        {
            throw new DomainException("Сумите, дяловете и цените не може да са отрицателни.");
        }

        if (_statements.Count == 0 && Valuation is not null && Valuation.AsOf != statement.AsOf)
        {
            _statements.Add(Valuation);
        }

        _statements.RemoveAll(s => s.AsOf == statement.AsOf);
        _statements.Add(statement);
        Valuation = _statements.MaxBy(s => s.AsOf)!;
    }

    /// <summary>Removes a statement entered by mistake; the policy keeps at least one.</summary>
    public void RemoveStatement(DateOnly asOf)
    {
        var all = Statements.ToList();
        if (all.Count <= 1)
        {
            throw new DomainException("Полицата трябва да има поне едно извлечение.");
        }

        _statements.Clear();
        _statements.AddRange(all.Where(s => s.AsOf != asOf));
        Valuation = _statements.MaxBy(s => s.AsOf)!;
    }

    public DateOnly End => Start.AddYears(TermYears).AddDays(-1);

    public int TotalInstalments => TermYears * InstalmentsPerYear;

    public void ChangeOwner(Ownership owner) => Owner = owner;

    public void Update(string number, string insurer, DateOnly start, int termYears, decimal instalment, int instalmentsPerYear,
        decimal sumInsured, PolicyTerms terms, PolicyValuation valuation)
    {
        ArgumentNullException.ThrowIfNull(terms);
        ArgumentNullException.ThrowIfNull(valuation);
        if (termYears is < 1 or > 60 || instalmentsPerYear is not (1 or 2 or 4 or 12))
        {
            throw new DomainException("Term must be 1–60 years and instalments 1, 2, 4 or 12 a year.");
        }

        Guard.Positive(instalment, nameof(instalment));
        if (sumInsured < 0m || valuation.Cash < 0m || valuation.Funds.Any(f => f.Units < 0m || f.Price < 0m))
        {
            throw new DomainException("Amounts, units and prices must not be negative.");
        }

        Number = Guard.NotBlank(number, nameof(number));
        Insurer = Guard.NotBlank(insurer, nameof(insurer));
        Start = start;
        TermYears = termYears;
        Instalment = instalment;
        InstalmentsPerYear = instalmentsPerYear;
        SumInsured = sumInsured;
        Terms = terms;
        if (Valuation is null)
        {
            Valuation = valuation;
        }
        else
        {
            RecordStatement(valuation);
        }
    }

    /// <summary>Replaces the statement, e.g. with fresh unit prices.</summary>
    public void Revalue(PolicyValuation valuation) => Valuation = valuation ?? throw new ArgumentNullException(nameof(valuation));
}
