using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Receipts;

namespace FamilyFinance.Ui.Tests.Unit.Fakes;

/// <summary>The receipts the test says look wrong, newest first.</summary>
internal sealed class FakeReceiptLinkAudit : IReceiptLinkAudit
{
    public List<SuspiciousReceipt> Suspicious { get; } = [];

    public Task<IReadOnlyList<SuspiciousReceipt>> FindSuspiciousAsync(OwnerFilter filter, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<SuspiciousReceipt>>([.. Suspicious.OrderByDescending(s => s.Receipt.IssuedAt)]);

    public Task<IReadOnlyList<ReceiptLinkProblem>> ProblemsAsync(Guid receiptId, CancellationToken cancellationToken) =>
        Task.FromResult(Suspicious.FirstOrDefault(s => s.Receipt.Id == receiptId)?.Problems ?? []);
}
