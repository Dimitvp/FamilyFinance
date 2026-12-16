using FamilyFinance.Application.Assets;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Assets;

namespace FamilyFinance.Ui.Tests.Unit.Fakes;

/// <summary>Answers with the properties it was given.</summary>
internal sealed class FakePropertyService : IPropertyService
{
    public List<PropertyView> Properties { get; } = [];

    public Task<IReadOnlyList<PropertyView>> ListAsync(OwnerFilter filter, DateOnly today, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PropertyView>>([.. Properties]);

    public Task SaveDetailsAsync(Guid assetId, PropertyDetails details, CancellationToken cancellationToken) =>
        throw new NotSupportedException("The page does not change details.");

    public Task RevalueAsync(Guid assetId, decimal value, DateOnly valuedOn, CancellationToken cancellationToken) =>
        throw new NotSupportedException("The page does not revalue.");
}
