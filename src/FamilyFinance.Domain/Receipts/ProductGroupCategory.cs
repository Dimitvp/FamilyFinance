using FamilyFinance.Domain.Common;

namespace FamilyFinance.Domain.Receipts;

/// <summary>
/// A group of products from the receipts ("бира", "препарати") and the budget category they count in when a payment
/// is split by its receipt. Optional: a group without one stays in the payment's own category.
/// </summary>
public sealed class ProductGroupCategory : Entity
{
    public ProductGroupCategory(Guid id, string group, Guid budgetCategoryId)
        : base(id)
    {
        Group = Guard.NotBlank(group, nameof(group)).Trim();
        BudgetCategoryId = budgetCategoryId;
    }

    private ProductGroupCategory() => Group = string.Empty;

    /// <summary>The products' group as the receipts name it (<see cref="Product.Category"/>).</summary>
    public string Group { get; private set; }

    public Guid BudgetCategoryId { get; private set; }

    public void CountIn(Guid budgetCategoryId) => BudgetCategoryId = budgetCategoryId;
}
