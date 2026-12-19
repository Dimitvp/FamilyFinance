using FamilyFinance.Application.Abstractions;

namespace FamilyFinance.Application.Receipts;

/// <summary>Corrections to imported receipts: which product a line is, that its payments are right, or removing a receipt.</summary>
public sealed class ReceiptService(IReceiptRepository receipts, IProductRepository products, IUnitOfWork unitOfWork)
{
    /// <summary>
    /// Re-points lines to the named products ("Мляко Верея 3% 1 л"); a name not seen before creates a product.
    /// Prices and personal inflation follow immediately.
    /// </summary>
    public async Task RenameProductsAsync(Guid receiptId, IReadOnlyDictionary<Guid, string> productNameByLine, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(productNameByLine);
        var receipt = await receipts.GetAsync(receiptId, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Receipt", receiptId);
        var catalog = await ProductCatalog.LoadAsync(products, cancellationToken).ConfigureAwait(false);
        foreach (var (lineId, name) in productNameByLine)
        {
            var line = receipt.Lines.FirstOrDefault(l => l.Id == lineId) ?? throw new NotFoundException("Receipt line", lineId);
            catalog.Assign(line, name);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The user says the payments are right although they don't match (<paramref name="isChecked"/> true), so the
    /// receipt is no longer flagged, or takes that back.
    /// </summary>
    public async Task MarkPaymentsCheckedAsync(Guid receiptId, bool isChecked, CancellationToken cancellationToken)
    {
        var receipt = await receipts.GetAsync(receiptId, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Receipt", receiptId);
        if (isChecked)
        {
            receipt.MarkPaymentsChecked();
        }
        else
        {
            receipt.UnmarkPaymentsChecked();
        }

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(Guid receiptId, CancellationToken cancellationToken)
    {
        var receipt = await receipts.GetAsync(receiptId, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Receipt", receiptId);
        receipts.Remove(receipt);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
