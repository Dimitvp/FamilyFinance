using FamilyFinance.Application.Abstractions;
using FamilyFinance.Domain.Receipts;

namespace FamilyFinance.Application.Receipts;

/// <param name="Group">The products' group as the receipts name it ("бира").</param>
/// <param name="Products">How many products are in it.</param>
/// <param name="BudgetCategoryId">The budget category it counts in; null: the payment's own.</param>
public sealed record ProductGroupBudget(string Group, int Products, Guid? BudgetCategoryId);

/// <summary>
/// Which budget category product groups — and single products — count in when a payment is split by its receipt.
/// Nothing here is required: a group left empty stays in the payment's category.
/// </summary>
public sealed class ProductBudgetService(IProductRepository products, IProductGroupCategoryRepository groups, IUnitOfWork unitOfWork)
{
    /// <summary>Every group that has products, by name.</summary>
    public async Task<IReadOnlyList<ProductGroupBudget>> GroupsAsync(CancellationToken cancellationToken)
    {
        var mappings = await groups.ListAsync(cancellationToken).ConfigureAwait(false);
        return [.. (await products.ListAsync(cancellationToken).ConfigureAwait(false))
            .GroupBy(p => p.Category.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new ProductGroupBudget(
                g.Key,
                g.Count(),
                mappings.Where(m => string.Equals(m.Group, g.Key, StringComparison.OrdinalIgnoreCase)).MinBy(m => m.Id)?.BudgetCategoryId))
            .OrderBy(g => g.Group, StringComparer.CurrentCulture)];
    }

    /// <summary>Sets the group's budget category; null takes it away. Leaves one setting per group.</summary>
    public async Task SetGroupAsync(string group, Guid? budgetCategoryId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(group);
        var same = (await groups.ListAsync(cancellationToken).ConfigureAwait(false))
            .Where(m => string.Equals(m.Group, group.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderBy(m => m.Id)
            .ToList();
        foreach (var extra in budgetCategoryId is null ? same : same.Skip(1))
        {
            groups.Remove(extra);
        }

        if (budgetCategoryId is { } category)
        {
            if (same.Count > 0)
            {
                same[0].CountIn(category);
            }
            else
            {
                groups.Add(new ProductGroupCategory(Guid.NewGuid(), group, category));
            }
        }

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sets one product's own budget category, over its group's (whisky among "напитки"); null: as its group.</summary>
    public async Task SetProductAsync(Guid productId, Guid? budgetCategoryId, CancellationToken cancellationToken)
    {
        var product = (await products.ListAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(p => p.Id == productId)
            ?? throw new NotFoundException("Product", productId);
        product.CountIn(budgetCategoryId);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
