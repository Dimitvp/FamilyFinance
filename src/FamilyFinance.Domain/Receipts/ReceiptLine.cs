using FamilyFinance.Domain.Common;

namespace FamilyFinance.Domain.Receipts;

public sealed class ReceiptLine : Entity
{
    internal ReceiptLine(Guid id, int position, string rawName, decimal quantity, QuantityUnit unit, Money unitPrice, Money lineTotal, Guid? productId)
        : base(id)
    {
        Position = position;
        RawName = Guard.NotBlank(rawName, nameof(rawName));
        Quantity = Guard.Positive(quantity, nameof(quantity));
        Unit = unit;
        UnitPrice = unitPrice;
        LineTotal = lineTotal;
        ProductId = productId;
    }

    private ReceiptLine()
    {
        RawName = string.Empty;
    }

    public int Position { get; private set; }

    /// <summary>Name exactly as printed on the receipt (e.g. "Devin изв.вода 1.5").</summary>
    public string RawName { get; private set; }

    public decimal Quantity { get; private set; }

    public QuantityUnit Unit { get; private set; }

    public Money UnitPrice { get; private set; }

    /// <summary>Amount paid for the line after any line discount; may be negative for a discount line.</summary>
    public Money LineTotal { get; private set; }

    /// <summary>
    /// How much less than quantity × price the line cost; zero for a line with no discount and for a discount on a line of
    /// its own. A cent of difference is the rounding of a weighed product, not a discount.
    /// </summary>
    public decimal Discount
    {
        get
        {
            var off = decimal.Round(Quantity * UnitPrice.Amount, 2, MidpointRounding.AwayFromZero) - LineTotal.Amount;
            return LineTotal.Amount >= 0m && off > 0.01m ? off : 0m;
        }
    }

    /// <summary>Normalized product this line was matched to; drives price history and personal inflation.</summary>
    public Guid? ProductId { get; private set; }

    public void MatchProduct(Guid productId) =>
        ProductId = productId == Guid.Empty ? throw new DomainException("Product id must not be empty.") : productId;

    public void Unmatch() => ProductId = null;

    internal void Renumber(int position) => Position = position;
}
