using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;

namespace FamilyFinance.Domain.Receipts;

public enum QuantityUnit
{
    Piece,
    Kilogram,
    Litre,
}

/// <summary>A fiscal receipt (касова бележка) with its line items. Aggregate root for its lines.</summary>
public sealed class Receipt : Entity
{
    private readonly List<ReceiptLine> _lines = [];
    private readonly List<string> _images = [];

    public Receipt(Guid id, string storeName, DateTimeOffset issuedAt, Money total, Ownership owner, string? storeEik = null, string? storeAddress = null)
        : base(id)
    {
        StoreName = Guard.NotBlank(storeName, nameof(storeName));
        IssuedAt = issuedAt;
        Total = Guard.Positive(total, nameof(total));
        Owner = owner;
        StoreEik = storeEik;
        StoreAddress = storeAddress;
    }

    private Receipt()
    {
        StoreName = string.Empty;
    }

    public string StoreName { get; private set; }

    public string? StoreEik { get; private set; }

    public string? StoreAddress { get; private set; }

    public DateTimeOffset IssuedAt { get; private set; }

    public Money Total { get; private set; }

    public Ownership Owner { get; private set; }

    /// <summary>
    /// Photos of the receipt (paths or blob keys). A long receipt may be photographed in parts, and the same
    /// receipt may be attached to several expenses when it was paid from more than one account.
    /// </summary>
    public IReadOnlyList<string> Images => _images;

    public Guid? MerchantId { get; private set; }

    public IReadOnlyList<ReceiptLine> Lines => _lines;

    /// <summary>
    /// The user looked at the payments and they are right even though they don't match the receipt (a bill shared with
    /// friends, a time typed in later), so Бележки → „Съмнителни“ leaves it out. Choosing other payments clears it.
    /// </summary>
    public bool PaymentsChecked { get; private set; }

    public Money LinesTotal =>
        _lines.Aggregate(Money.Zero(Total.Currency), (sum, line) => sum + line.LineTotal);

    /// <summary>True when the line items add up to the printed total (within one cent).</summary>
    public bool IsBalanced => Math.Abs((LinesTotal - Total).Amount) <= 0.01m;

    public ReceiptLine AddLine(string rawName, decimal quantity, QuantityUnit unit, Money unitPrice, Money lineTotal, Guid? productId = null)
    {
        if (unitPrice.Currency != Total.Currency || lineTotal.Currency != Total.Currency)
        {
            throw new CurrencyMismatchException(Total.Currency, unitPrice.Currency);
        }

        var line = new ReceiptLine(Guid.NewGuid(), _lines.Count + 1, rawName, quantity, unit, unitPrice, lineTotal, productId);
        _lines.Add(line);
        return line;
    }

    public void RemoveLine(Guid lineId)
    {
        var removed = _lines.RemoveAll(l => l.Id == lineId);
        if (removed == 0)
        {
            throw new DomainException($"Receipt line {lineId} not found.");
        }

        for (var i = 0; i < _lines.Count; i++)
        {
            _lines[i].Renumber(i + 1);
        }
    }

    /// <summary>Drops every line, so a receipt entered by hand can be written down again as corrected.</summary>
    public void ClearLines() => _lines.Clear();

    public void ChangeOwner(Ownership owner) => Owner = owner;

    public void MarkPaymentsChecked() => PaymentsChecked = true;

    public void UnmarkPaymentsChecked() => PaymentsChecked = false;

    public void AttachImage(string imageReference)
    {
        var image = Guard.NotBlank(imageReference, nameof(imageReference));
        if (!_images.Contains(image, StringComparer.Ordinal))
        {
            _images.Add(image);
        }
    }

    public void AssignMerchant(Guid merchantId) =>
        MerchantId = merchantId == Guid.Empty ? throw new DomainException("Merchant id must not be empty.") : merchantId;

    public void CorrectTotal(Money total) => Total = Guard.Positive(total, nameof(total));

    public void CorrectStore(string storeName, string? storeEik, string? storeAddress)
    {
        StoreName = Guard.NotBlank(storeName, nameof(storeName));
        StoreEik = storeEik;
        StoreAddress = storeAddress;
    }

    public void CorrectDate(DateTimeOffset issuedAt) => IssuedAt = issuedAt;
}
