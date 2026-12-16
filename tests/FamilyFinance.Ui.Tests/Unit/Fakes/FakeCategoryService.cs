using FamilyFinance.Application.Categories;

namespace FamilyFinance.Ui.Tests.Unit.Fakes;

/// <summary>Answers with the usage it was given and remembers what it was asked to change.</summary>
internal sealed class FakeCategoryService : ICategoryService
{
    public CategoryUsage Usage { get; set; } = new(0, 0, 0, 0);

    public List<CategoryInput> Created { get; } = [];

    public List<(Guid Id, CategoryInput Input)> Updated { get; } = [];

    public List<(Guid Id, Guid? ReplacementId)> Deleted { get; } = [];

    public Task<Guid> CreateAsync(CategoryInput input, CancellationToken cancellationToken)
    {
        Created.Add(input);
        return Task.FromResult(Guid.NewGuid());
    }

    public Task UpdateAsync(Guid id, CategoryInput input, CancellationToken cancellationToken)
    {
        Updated.Add((id, input));
        return Task.CompletedTask;
    }

    public Task<CategoryUsage> UsageAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Usage);

    public Task DeleteAsync(Guid id, Guid? replacementId, CancellationToken cancellationToken)
    {
        Deleted.Add((id, replacementId));
        return Task.CompletedTask;
    }
}
