using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;

namespace FamilyFinance.Domain.Receipts;

public enum QuantityUnit
{
    Piece,
    Kilogram,
    Litre,
}

/// <summary>A line and what it really cost, after the discounts printed on lines of their own.</summary>
public sealed record PaidLine(ReceiptLine Line, decimal Paid);

/// <summary>What was taken off a line's price; the line is the discount's own when it is for the whole receipt.</summary>
public sealed record LineDiscount(ReceiptLine Line, decimal Amount)
{
    public bool IsForWholeReceipt => Line.LineTotal.Amount < 0m;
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

    /// <summary>
    /// The lines with what was paid for each: a discount on a line of its own is taken off the same product, or else off
    /// the line above it. A discount too big for that line is for the whole receipt and changes no product's price.
    /// Lines that cost nothing in the end are left out.
    /// </summary>
    public IReadOnlyList<PaidLine> PaidLines()
    {
        return [.. SettledLines().Where(l => l.Paid > 0m).Select(l => new PaidLine(l.Line, l.Paid))];
    }

    /// <summary>
    /// What the store took off, by line: the discount in the line itself and those printed under it. A discount for the
    /// whole receipt stands on its own line. A product given back is no discount.
    /// </summary>
    public IReadOnlyList<LineDiscount> Discounts() =>
        [.. SettledLines().Where(l => l.Discount > 0m).Select(l => new LineDiscount(l.Line, l.Discount))];

    /// <summary>The lines in order, with every discount or return on a line of its own put where it belongs.</summary>
    private List<SettledLine> SettledLines()
    {
        var lines = _lines.OrderBy(l => l.Position).ToList();
        var settled = lines.Select(l => new SettledLine(l)).ToList();
        for (var i = 0; i < lines.Count; i++)
        {
            var amount = -lines[i].LineTotal.Amount;
            if (amount <= 0m)
            {
                continue;
            }

            var target = DiscountedBy(i, lines) is { } t ? settled[t] : null;
            var isReturn = target is not null && target.Line.ProductId is { } id && id == lines[i].ProductId && amount >= target.Paid;
            if (target is null || amount > target.Paid)
            {
                settled[i].Discount = isReturn ? 0m : amount;
                continue;
            }

            target.Paid -= amount;
            target.Discount = isReturn ? 0m : target.Discount + amount;
        }

        return settled;
    }

    /// <summary>The line a discount is for: the nearest one above with the same product, any with it, or the one right above.</summary>
    private static int? DiscountedBy(int discount, List<ReceiptLine> lines)
    {
        var above = Enumerable.Range(0, discount).Reverse().Where(IsGoods).ToList();
        var below = Enumerable.Range(discount + 1, lines.Count - discount - 1).Where(IsGoods);
        return above.Concat(below).Where(IsSameProduct).Concat(above).Select(i => (int?)i).FirstOrDefault();

        bool IsGoods(int i) => lines[i].LineTotal.Amount > 0m;
        bool IsSameProduct(int i) => lines[i].ProductId is { } id && id == lines[discount].ProductId;
    }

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

    /// <summary>The printed total. It is in the currency of the lines, so another currency is accepted only once they are cleared.</summary>
    public void CorrectTotal(Money total)
    {
        if (_lines.Count > 0 && total.Currency != Total.Currency)
        {
            throw new CurrencyMismatchException(Total.Currency, total.Currency);
        }

        Total = Guard.Positive(total, nameof(total));
    }

    public void CorrectStore(string storeName, string? storeEik, string? storeAddress)
    {
        StoreName = Guard.NotBlank(storeName, nameof(storeName));
        StoreEik = storeEik;
        StoreAddress = storeAddress;
    }

    public void CorrectDate(DateTimeOffset issuedAt) => IssuedAt = issuedAt;

    private sealed class SettledLine(ReceiptLine line)
    {
        public ReceiptLine Line { get; } = line;

        public decimal Paid { get; set; } = Math.Max(0m, line.LineTotal.Amount);

        public decimal Discount { get; set; } = line.Discount;
    }
}
