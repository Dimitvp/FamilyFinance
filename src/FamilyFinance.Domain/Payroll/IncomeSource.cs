using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;

namespace FamilyFinance.Domain.Payroll;

/// <summary>
/// A regular income known only by its monthly net (e.g. a salary without payslips in the app).
/// The gross is kept when known; otherwise it can be estimated with <see cref="NetToGrossEstimator"/>.
/// </summary>
public sealed class IncomeSource : Entity
{
    public IncomeSource(Guid id, string name, Ownership owner, decimal netMonthly, decimal? grossMonthly = null)
        : base(id)
    {
        Name = Guard.NotBlank(name, nameof(name));
        Owner = owner;
        ChangeAmounts(netMonthly, grossMonthly);
    }

    private IncomeSource()
    {
        Name = string.Empty;
    }

    public string Name { get; private set; }

    public Ownership Owner { get; private set; }

    public decimal NetMonthly { get; private set; }

    /// <summary>Null when the gross is not known.</summary>
    public decimal? GrossMonthly { get; private set; }

    public bool IsActive { get; private set; } = true;

    public void Rename(string name) => Name = Guard.NotBlank(name, nameof(name));

    public void ChangeOwner(Ownership owner) => Owner = owner;

    public void ChangeAmounts(decimal netMonthly, decimal? grossMonthly)
    {
        Guard.Positive(netMonthly, nameof(netMonthly));
        if (grossMonthly is { } gross && gross < netMonthly)
        {
            throw new DomainException("Gross cannot be smaller than net.");
        }

        NetMonthly = netMonthly;
        GrossMonthly = grossMonthly;
    }

    public void Deactivate() => IsActive = false;

    public void Activate() => IsActive = true;
}
