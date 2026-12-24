using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Domain.Inflation;

namespace FamilyFinance.Ui.Tests.Unit.Fakes;

/// <summary>
/// Receipts as the „Бележки“ page asks for them: <see cref="ListAsync"/> gives the receipts of the asked month,
/// <see cref="UnlinkedAsync"/> the ones not linked, from any month,
/// <see cref="SearchAsync"/> the ones whose store has the text. The price queries are not used by the page.
/// </summary>
internal sealed class FakeReceiptQueries : IReceiptQueries
{
    public List<ReceiptSummary> Receipts { get; } = [];

    public Task<IReadOnlyList<ReceiptSummary>> ListAsync(int year, int month, OwnerFilter filter, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ReceiptSummary>>(
            [.. Receipts.Where(r => r.IssuedAt.Year == year && r.IssuedAt.Month == month).OrderByDescending(r => r.IssuedAt)]);

    public Task<IReadOnlyList<ReceiptSummary>> UnlinkedAsync(OwnerFilter filter, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ReceiptSummary>>([.. Receipts.Where(r => !r.IsLinked).OrderByDescending(r => r.IssuedAt)]);

    /// <summary>The products a search says it found, by the receipt's id.</summary>
    public Dictionary<Guid, IReadOnlyList<string>> FoundProducts { get; } = [];

    public Task<IReadOnlyList<FoundReceipt>> SearchAsync(string text, OwnerFilter filter, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<FoundReceipt>>(
            [.. Receipts.Where(r => r.Merchant.Contains(text, StringComparison.OrdinalIgnoreCase)).OrderByDescending(r => r.IssuedAt)
                .Select(r => new FoundReceipt(r, FoundProducts.GetValueOrDefault(r.Id, [])))]);

    public Task<ReceiptDetail?> GetAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyList<ProductSummary>> ProductsAsync(OwnerFilter filter, CancellationToken cancellationToken) => throw new NotSupportedException();

    /// <summary>The purchases of each product, for the views that open them.</summary>
    public Dictionary<Guid, ProductHistory> Histories { get; } = [];

    public Task<ProductHistory?> ProductHistoryAsync(Guid productId, OwnerFilter filter, CancellationToken cancellationToken) =>
        Task.FromResult(Histories.GetValueOrDefault(productId));

    public Task<IReadOnlyList<MerchantPriceIndex>> MerchantIndexAsync(OwnerFilter filter, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<PersonalInflation> PersonalInflationAsync(OwnerFilter filter, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyList<ProductGroupSpending>> GroupSpendingAsync(int year, int month, OwnerFilter filter, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<IReadOnlyList<ProductGroupSpending>> GroupSpendingAsync(int year, int month, int months, OwnerFilter filter, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<IReadOnlyList<ReceiptPaymentChoice>> PaymentChoicesAsync(DateOnly day, Guid? receiptId, int days, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<ReceiptLabel?> ReceiptPaidByAsync(Guid transactionId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<ReceiptSuggestions> SuggestionsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
}
