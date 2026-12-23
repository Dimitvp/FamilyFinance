using FamilyFinance.Domain.Common;

namespace FamilyFinance.Domain.Receipts;

/// <summary>
/// A normalized product ("Минерална вода Девин 1.5 л") that receipt lines from different stores map to.
/// Prices are compared per <see cref="ComparableUnit"/> so a 1.5 l and a 0.5 l bottle can be compared.
/// </summary>
public sealed class Product : Entity
{
    private readonly List<string> _aliases = [];
    private readonly List<ShopItem> _shopItems = [];

    public Product(Guid id, string name, string category, QuantityUnit comparableUnit, decimal unitsPerPackage = 1m)
        : base(id)
    {
        Name = Guard.NotBlank(name, nameof(name));
        Category = Guard.NotBlank(category, nameof(category));
        ComparableUnit = comparableUnit;
        UnitsPerPackage = Guard.Positive(unitsPerPackage, nameof(unitsPerPackage));
    }

    private Product()
    {
        Name = string.Empty;
        Category = string.Empty;
    }

    public string Name { get; private set; }

    public string Category { get; private set; }

    public QuantityUnit ComparableUnit { get; private set; }

    /// <summary>How many comparable units one package contains (1.5 for a 1.5 l bottle).</summary>
    public decimal UnitsPerPackage { get; private set; }

    /// <summary>Raw receipt names known to mean this product, used for automatic matching.</summary>
    public IReadOnlyList<string> Aliases => _aliases;

    /// <summary>The same product in the chains' published price lists, confirmed by the user.</summary>
    public IReadOnlyList<ShopItem> ShopItems => _shopItems;

    public void LinkShopItem(ShopItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!_shopItems.Any(i => i.Is(item.Chain, item.Name)))
        {
            _shopItems.Add(item);
        }
    }

    public void UnlinkShopItem(ShopItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        _shopItems.RemoveAll(i => i.Is(item.Chain, item.Name));
    }

    public void AddAlias(string rawName)
    {
        var alias = Guard.NotBlank(rawName, nameof(rawName));
        if (!_aliases.Contains(alias, StringComparer.OrdinalIgnoreCase))
        {
            _aliases.Add(alias);
        }
    }

    /// <summary>A product for a receipt line: weighed lines are priced per kg, packaged ones by the size in the name.</summary>
    public static Product ForLine(Guid id, string name, string category, QuantityUnit lineUnit)
    {
        var size = lineUnit == QuantityUnit.Kilogram ? new ProductSize(QuantityUnit.Kilogram, 1m) : ProductSize.Parse(name);
        return new Product(id, name, category, size.Unit, size.Amount);
    }

    /// <summary>Fuel moves a household's prices more than anything else, so inflation is shown with and without it.</summary>
    public bool IsFuel => Category.Contains("горив", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// What one unit (piece, kg or l) cost on this line. Lines measured in kg or l are already per unit; packaged ones
    /// are divided by the package size. The unit is the line's own, because the same product may be weighed in one shop
    /// and sold by the piece in another.
    /// </summary>
    /// <param name="paid">What the line cost after its discounts.</param>
    public ComparablePrice PriceOf(ReceiptLine line, decimal paid)
    {
        ArgumentNullException.ThrowIfNull(line);
        var perItem = paid / line.Quantity;
        return (line.Unit, ComparableUnit) switch
        {
            (QuantityUnit.Kilogram or QuantityUnit.Litre, _) => Price(perItem, line.Unit),
            // Imported receipts know only kg and pieces, so the litres of fuel come as pieces.
            (_, QuantityUnit.Piece) => Price(perItem, IsFuel ? QuantityUnit.Litre : QuantityUnit.Piece),
            _ when IsSoldLoose => Price(perItem, QuantityUnit.Piece),
            _ => Price(perItem / UnitsPerPackage, ComparableUnit),
        };
    }

    /// <summary>Weighed goods with no package size ("Краставици"): a line in pieces says nothing about the price per kg.</summary>
    private bool IsSoldLoose =>
        ComparableUnit == QuantityUnit.Kilogram && UnitsPerPackage == 1m && ProductSize.Parse(Name) == ProductSize.OnePiece;

    private static ComparablePrice Price(decimal amount, QuantityUnit unit) => new(decimal.Round(amount, 4), unit);

    /// <summary>The package size prices are compared by: 0.24 kg for a 240 g pack, 0.5 l for a can, or one piece.</summary>
    public void ChangeSize(ProductSize size)
    {
        ComparableUnit = size.Unit;
        UnitsPerPackage = Guard.Positive(size.Amount, nameof(size));
    }

    /// <summary>Takes over another product's receipt names and shop links when the two turn out to be the same.</summary>
    public void Absorb(Product other)
    {
        ArgumentNullException.ThrowIfNull(other);
        AddAlias(other.Name);
        foreach (var alias in other.Aliases)
        {
            AddAlias(alias);
        }

        foreach (var item in other.ShopItems)
        {
            LinkShopItem(item);
        }
    }

    public void Rename(string name) => Name = Guard.NotBlank(name, nameof(name));

    public void ChangeCategory(string category) => Category = Guard.NotBlank(category, nameof(category));
}
