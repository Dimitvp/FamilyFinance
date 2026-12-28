using FamilyFinance.Application.Abstractions;
using FamilyFinance.Domain.Common;

namespace FamilyFinance.Application.Receipts;

/// <summary>Corrections to imported receipts: which product a line is, which payment paid it, that its payments are right, or removing a receipt.</summary>
public sealed class ReceiptService(IReceiptRepository receipts, IProductRepository products, ITransactionRepository transactions, IUnitOfWork unitOfWork)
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

    /// <summary>
    /// The user chose the payment the check found as likelier (<see cref="BetterPaymentExists"/>): it now pays the
    /// receipt instead of <paramref name="linkedId"/>, which is left with no receipt. Done only on the user's click.
    /// </summary>
    public async Task ReplacePaymentAsync(Guid receiptId, Guid linkedId, Guid betterId, CancellationToken cancellationToken)
    {
        var receipt = await receipts.GetAsync(receiptId, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Receipt", receiptId);
        var linked = await transactions.GetAsync(linkedId, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Transaction", linkedId);
        var better = await transactions.GetAsync(betterId, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Transaction", betterId);
        if (linked.ReceiptId != receipt.Id)
        {
            throw new DomainException("Плащането вече не е закачено за тази бележка.");
        }

        if (better.ReceiptId is not null)
        {
            throw new DomainException("Другото плащане междувременно е закачено за бележка.");
        }

        linked.DetachReceipt();
        better.AttachReceipt(receipt.Id);
        receipt.UnmarkPaymentsChecked();
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The user chose to swap the payments the check found crosswise (<see cref="PaymentsSwapped"/>): each receipt
    /// takes the other one's payment. Done only on the user's click.
    /// </summary>
    public async Task SwapPaymentsAsync(Guid receiptId, Guid mineId, Guid otherReceiptId, Guid theirsId, CancellationToken cancellationToken)
    {
        var receipt = await receipts.GetAsync(receiptId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Receipt", receiptId);
        var other = await receipts.GetAsync(otherReceiptId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Receipt", otherReceiptId);
        var mine = await transactions.GetAsync(mineId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Transaction", mineId);
        var theirs = await transactions.GetAsync(theirsId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Transaction", theirsId);
        if (mine.ReceiptId != receipt.Id || theirs.ReceiptId != other.Id)
        {
            throw new DomainException("Плащанията междувременно са сменени.");
        }

        mine.AttachReceipt(other.Id);
        theirs.AttachReceipt(receipt.Id);
        receipt.UnmarkPaymentsChecked();
        other.UnmarkPaymentsChecked();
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
