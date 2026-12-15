using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>An expense category to count products in, or none (<see cref="Id"/> null) — shown as „Алкохол › Бира“.</summary>
public sealed record BudgetCategoryChoice(Guid? Id, string Name)
{
    /// <summary>"None" first, then every expense category by name, subcategories with their parent.</summary>
    public static IReadOnlyList<BudgetCategoryChoice> From(IReadOnlyList<CategoryOption> categories, string none)
    {
        ArgumentNullException.ThrowIfNull(categories);
        var byId = categories.ToDictionary(c => c.Id);
        return
        [
            new BudgetCategoryChoice(null, none),
            .. categories
                .Where(c => c.Kind == CategoryKind.Expense)
                .Select(c => new BudgetCategoryChoice(c.Id, c.ParentId is { } p && byId.TryGetValue(p, out var parent) ? $"{parent.Name} › {c.Name}" : c.Name))
                .OrderBy(c => c.Name, StringComparer.CurrentCulture),
        ];
    }

    public override string ToString() => Name;
}
