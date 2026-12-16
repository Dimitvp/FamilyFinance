using FamilyFinance.Application.Abstractions;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Application.Categories;

/// <summary>What the category form sends. Icon and Color null mean "pick automatically from the name".</summary>
public sealed record CategoryInput(string Name, CategoryKind Kind, Guid? ParentId, string? Icon, string? Color, BudgetGroup BudgetGroup);

/// <summary>How many records point to a category, so the UI can ask where they should go before deleting it.</summary>
public sealed record CategoryUsage(int Transactions, int Subcategories, int ScheduledPayments, int Merchants)
{
    public bool IsUsed => Transactions + ScheduledPayments + Merchants > 0;
}

/// <summary>Categories: create, change, how much uses one and delete it (moving what used it elsewhere).</summary>
public interface ICategoryService
{
    Task<Guid> CreateAsync(CategoryInput input, CancellationToken cancellationToken);

    Task UpdateAsync(Guid id, CategoryInput input, CancellationToken cancellationToken);

    Task<CategoryUsage> UsageAsync(Guid id, CancellationToken cancellationToken);

    Task DeleteAsync(Guid id, Guid? replacementId, CancellationToken cancellationToken);
}

/// <inheritdoc cref="ICategoryService"/>
public sealed class CategoryService(
    ICategoryRepository categories,
    ITransactionRepository transactions,
    IScheduledPaymentRepository scheduledPayments,
    IMerchantRepository merchants,
    IUnitOfWork unitOfWork) : ICategoryService
{
    public async Task<Guid> CreateAsync(CategoryInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var all = await categories.ListAsync(cancellationToken).ConfigureAwait(false);
        var category = new Category(Guid.NewGuid(), input.Name, input.Kind, budgetGroup: input.BudgetGroup);
        Apply(category, input, all);
        categories.Add(category);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return category.Id;
    }

    /// <summary>The kind (expense/income) is fixed once created: changing it would silently flip existing records.</summary>
    public async Task UpdateAsync(Guid id, CategoryInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var all = await categories.ListAsync(cancellationToken).ConfigureAwait(false);
        var category = all.FirstOrDefault(c => c.Id == id) ?? throw new NotFoundException("Category", id);
        if (input.ParentId is not null && all.Any(c => c.ParentId == id))
        {
            throw new DomainException("Категория с подкатегории не може да стане подкатегория. Премести първо подкатегориите ѝ.");
        }

        Apply(category, input, all);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<CategoryUsage> UsageAsync(Guid id, CancellationToken cancellationToken)
    {
        var all = await categories.ListAsync(cancellationToken).ConfigureAwait(false);
        var payments = await scheduledPayments.ListAsync(cancellationToken).ConfigureAwait(false);
        return new CategoryUsage(
            (await transactions.WithCategoryAsync(id, cancellationToken).ConfigureAwait(false)).Count,
            all.Count(c => c.ParentId == id),
            payments.Count(p => p.CategoryId == id),
            (await merchants.WithDefaultCategoryAsync(id, cancellationToken).ConfigureAwait(false)).Count);
    }

    /// <summary>
    /// Deletes a category. Its records move to <paramref name="replacementId"/>, which is required when anything
    /// uses the category. Subcategories must be moved or deleted first, so nothing disappears by surprise.
    /// </summary>
    public async Task DeleteAsync(Guid id, Guid? replacementId, CancellationToken cancellationToken)
    {
        var all = await categories.ListAsync(cancellationToken).ConfigureAwait(false);
        var category = all.FirstOrDefault(c => c.Id == id) ?? throw new NotFoundException("Category", id);
        if (all.Any(c => c.ParentId == id))
        {
            throw new DomainException("Категорията има подкатегории — изтрий ги или ги премести първо.");
        }

        var usage = await UsageAsync(id, cancellationToken).ConfigureAwait(false);
        if (usage.IsUsed)
        {
            var replacement = replacementId is { } r ? all.FirstOrDefault(c => c.Id == r) : null;
            if (replacement is null || replacement.Id == id)
            {
                throw new DomainException($"Категорията се ползва от {usage.Transactions} записа — избери къде да се преместят.");
            }

            if (replacement.Kind != category.Kind)
            {
                throw new DomainException("Записите могат да се преместят само в категория от същия вид (разход/приход).");
            }

            await MoveRecordsAsync(id, replacement.Id, cancellationToken).ConfigureAwait(false);
        }

        categories.Remove(category);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task MoveRecordsAsync(Guid from, Guid to, CancellationToken cancellationToken)
    {
        foreach (var t in await transactions.WithCategoryAsync(from, cancellationToken).ConfigureAwait(false))
        {
            t.Recategorize(to);
        }

        foreach (var p in (await scheduledPayments.ListAsync(cancellationToken).ConfigureAwait(false)).Where(p => p.CategoryId == from))
        {
            p.ChangeCategory(to);
        }

        foreach (var m in await merchants.WithDefaultCategoryAsync(from, cancellationToken).ConfigureAwait(false))
        {
            m.SetDefaultCategory(to);
        }
    }

    private static void Apply(Category category, CategoryInput input, IReadOnlyList<Category> all)
    {
        var name = input.Name?.Trim() ?? string.Empty;
        var parent = input.ParentId is { } p ? all.FirstOrDefault(c => c.Id == p) ?? throw new NotFoundException("Category", p) : null;
        if (all.Any(c => c.Id != category.Id && c.ParentId == parent?.Id && c.Kind == category.Kind
                         && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new DomainException($"Вече има категория „{name}“ на това място.");
        }

        category.Rename(name);
        category.MoveUnder(parent);
        category.ChangeIcon(input.Icon);
        category.ChangeColor(input.Color);
        category.AssignBudgetGroup(input.BudgetGroup);
    }
}
