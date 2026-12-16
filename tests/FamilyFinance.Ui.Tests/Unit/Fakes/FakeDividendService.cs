using FamilyFinance.Application.Export;
using FamilyFinance.Application.Investments;
using FamilyFinance.Application.Queries;

namespace FamilyFinance.Ui.Tests.Unit.Fakes;

/// <summary>Remembers the dividends it was asked to add; the year views are not needed by the editor.</summary>
internal sealed class FakeDividendService : IDividendService
{
    public List<DividendInput> Added { get; } = [];

    public Task<DividendYearView> ListAsync(int year, OwnerFilter filter, CancellationToken cancellationToken) =>
        throw new NotSupportedException("The editor does not list dividends.");

    public Task<Guid> AddAsync(DividendInput input, CancellationToken cancellationToken)
    {
        Added.Add(input);
        return Task.FromResult(Guid.NewGuid());
    }

    public Task DeleteAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException("The editor does not delete.");

    public Task<DividendImportResult> ImportAsync(IReadOnlyList<BrokerDividend> paid, Func<string, Guid?> accountFor, CancellationToken cancellationToken) =>
        throw new NotSupportedException("The editor does not import.");

    public Task<int> ExportAsync(int year, OwnerFilter filter, ExportFormat format, Stream destination, CancellationToken cancellationToken) =>
        throw new NotSupportedException("The editor does not export.");
}
