using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;

namespace FamilyFinance.Domain.SinkingFunds;

/// <summary>
/// A certain, recurring obligation (ток, каско, застраховка, HelenDoron...) — a "копчинка".
/// It is due in specific calendar months; between due dates money is set aside for it.
/// </summary>
/// <summary>A known amount for one calendar month (e.g. the actual electricity bill in January).</summary>
public sealed record MonthAmount(int Month, decimal Amount);

public sealed class ScheduledPayment : Entity
{
    private readonly List<int> _dueMonths = [];
    private readonly List<MonthAmount> _amountOverrides = [];

    public ScheduledPayment(Guid id, string name, Money amountPerPayment, IEnumerable<int> dueMonths, Ownership owner, Guid? categoryId = null)
        : base(id)
    {
        Name = Guard.NotBlank(name, nameof(name));
        AmountPerPayment = Guard.Positive(amountPerPayment, nameof(amountPerPayment));
        Owner = owner;
        CategoryId = categoryId;
        SetDueMonths(dueMonths);
    }

    private ScheduledPayment()
    {
        Name = string.Empty;
    }

    public string Name { get; private set; }

    public Money AmountPerPayment { get; private set; }

    public Ownership Owner { get; private set; }

    public Guid? CategoryId { get; private set; }

    public bool IsActive { get; private set; } = true;

    /// <summary>Calendar months (1–12) in which the payment is made. All 12 means a monthly bill.</summary>
    public IReadOnlyCollection<int> DueMonths => _dueMonths;

    public bool IsMonthly => _dueMonths.Count == 12;

    public Money AnnualCost =>
        _dueMonths.Aggregate(Money.Zero(AmountPerPayment.Currency), (sum, month) => sum + AmountDueIn(month));

    /// <summary>Amount paid in the given month (0 if not due). Honours per-month overrides such as an actual electricity bill.</summary>
    public Money AmountDueIn(int month)
    {
        ValidateMonth(month);
        if (!_dueMonths.Contains(month))
        {
            return Money.Zero(AmountPerPayment.Currency);
        }

        var overridden = _amountOverrides.Find(o => o.Month == month);
        return overridden is null ? AmountPerPayment : new Money(overridden.Amount, AmountPerPayment.Currency);
    }

    public void SetDueMonths(IEnumerable<int> dueMonths)
    {
        ArgumentNullException.ThrowIfNull(dueMonths);
        var months = dueMonths.ToList();
        months.ForEach(ValidateMonth);
        if (months.Count == 0)
        {
            throw new DomainException("A scheduled payment needs at least one due month.");
        }

        _dueMonths.Clear();
        _dueMonths.AddRange(months.Distinct().Order());
    }

    public void ChangeAmount(Money amountPerPayment) =>
        AmountPerPayment = Guard.Positive(amountPerPayment, nameof(amountPerPayment));

    public void OverrideAmount(int month, Money amount)
    {
        ValidateMonth(month);
        if (amount.Currency != AmountPerPayment.Currency)
        {
            throw new CurrencyMismatchException(AmountPerPayment.Currency, amount.Currency);
        }

        Guard.Positive(amount, nameof(amount));
        _amountOverrides.RemoveAll(o => o.Month == month);
        _amountOverrides.Add(new MonthAmount(month, amount.Amount));
    }

    public void ClearOverride(int month) => _amountOverrides.RemoveAll(o => o.Month == month);

    public IReadOnlyList<MonthAmount> AmountOverrides => _amountOverrides;

    public void ChangeOwner(Ownership owner) => Owner = owner;

    public void ChangeCategory(Guid? categoryId) => CategoryId = categoryId;

    public void Rename(string name) => Name = Guard.NotBlank(name, nameof(name));

    public void Deactivate() => IsActive = false;

    public void Activate() => IsActive = true;

    private static void ValidateMonth(int month)
    {
        if (month is < 1 or > 12)
        {
            throw new DomainException($"Month must be between 1 and 12 (was {month}).");
        }
    }
}
