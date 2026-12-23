using FamilyFinance.Application.Export;
using FamilyFinance.Application.Queries;

namespace FamilyFinance.Ui.Tests.Unit.Fakes;

/// <summary>Remembers the period asked for and says <see cref="Count"/> receipts were written.</summary>
internal sealed class FakeReceiptExportService : IReceiptExportService
{
    public int Count { get; set; }

    public List<(ExportPeriod Period, ExportFormat Format)> Asked { get; } = [];

    public Task<int> ExportAsync(ExportPeriod period, OwnerFilter filter, ExportFormat format, Stream destination, CancellationToken cancellationToken)
    {
        Asked.Add((period, format));
        return Task.FromResult(Count);
    }
}
