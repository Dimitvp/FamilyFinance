using FamilyFinance.Domain.Common;

namespace FamilyFinance.Domain.Receipts;

/// <summary>
/// A group of products from the receipts ("бира", "мляко и млечни"): products name it in <see cref="Product.Category"/>.
/// It may say which budget category its products count in — then a payment with a receipt is counted in the reports
/// by what it bought (variant „В“), without being split into records. Optional: a group without one stays in the
/// payment's own category. A group used by products needs no row here; one is made when it is named or given a
/// category.
/// </summary>
public sealed class ProductGroup : Entity
{
    public ProductGroup(Guid id, string name, Guid? budgetCategoryId = null)
        : base(id)
    {
        Name = Guard.NotBlank(name, nameof(name)).Trim();
        BudgetCategoryId = budgetCategoryId;
    }

    private ProductGroup() => Name = string.Empty;

    public string Name { get; private set; }

    /// <summary>The budget category the group's products count in; null: the payment's own.</summary>
    public Guid? BudgetCategoryId { get; private set; }

    public void Rename(string name) => Name = Guard.NotBlank(name, nameof(name)).Trim();

    public void CountIn(Guid? budgetCategoryId) => BudgetCategoryId = budgetCategoryId;
}
