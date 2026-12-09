using FamilyFinance.Domain.Common;

namespace FamilyFinance.Domain.Assets;

/// <summary>
/// What makes a home or a flat to let more than a value: what it cost, the loan on it, and which categories hold its
/// rent and its costs (данък сгради, такса смет, застраховка, ремонти), so its return can be worked out.
/// </summary>
/// <param name="PurchasePrice">What it cost, in the asset's currency; null when not known.</param>
/// <param name="LoanAccountId">The mortgage's loan account; its balance is what is still owed on the property.</param>
/// <param name="RentCategoryId">The income category the rent is recorded in.</param>
/// <param name="CostCategoryId">The expense category for the property's own costs.</param>
public sealed record PropertyDetails(
    decimal? PurchasePrice = null,
    DateOnly? PurchasedOn = null,
    Guid? LoanAccountId = null,
    Guid? RentCategoryId = null,
    Guid? CostCategoryId = null)
{
    public static PropertyDetails Checked(PropertyDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        return details.PurchasePrice is <= 0m
            ? throw new DomainException("Цената на покупка трябва да е положителна (или празно).")
            : details;
    }
}

/// <summary>One valuation of an asset; together they show how its value moved.</summary>
public sealed class AssetValuation : Entity
{
    public AssetValuation(Guid id, Guid assetId, DateOnly valuedOn, Money value)
        : base(id)
    {
        AssetId = assetId;
        ValuedOn = valuedOn;
        Value = value.Amount >= 0m ? value : throw new DomainException("Стойността не може да е отрицателна.");
    }

    private AssetValuation()
    {
    }

    public Guid AssetId { get; private set; }

    public DateOnly ValuedOn { get; private set; }

    public Money Value { get; private set; }
}
