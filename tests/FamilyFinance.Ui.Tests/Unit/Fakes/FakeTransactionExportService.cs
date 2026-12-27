using FamilyFinance.Application.Export;
using FamilyFinance.Application.Search;

namespace FamilyFinance.Ui.Tests.Unit.Fakes;

/// <summary>Remembers what was asked for and says <see cref="Count"/> transactions were written.</summary>
internal sealed class FakeTransactionExportService : ITransactionExportService
{
    public int Count { get; set; }

    public List<(TransactionSearch Search, ExportFormat Format)> Asked { get; } = [];

    public Task<int> ExportAsync(TransactionSearch search, ExportFormat format, Stream destination, CancellationToken cancellationToken)
    {
        Asked.Add((search, format));
        return Task.FromResult(Count);
    }
}
