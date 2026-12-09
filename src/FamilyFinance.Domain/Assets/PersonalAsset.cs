using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;

namespace FamilyFinance.Domain.Assets;

/// <summary>
/// Стойне splits assets into personal ones (used, bring no money, lose value) and financial ones (bring money).
/// Accounts and investments are financial assets already; these are the ones only the owner can value.
/// </summary>
public enum AssetKind
{
    Home,
    Car,
    Household,
    OtherPersonal,
    Gold,
    RealEstate,
    Business,
    OtherFinancial,
}

/// <summary>Something owned that is not an account: valued by hand at what it would sell for within about a month.</summary>
public sealed class PersonalAsset : Entity
{
    public PersonalAsset(Guid id, string name, AssetKind kind, Money value, DateOnly valuedOn, Ownership owner, string? note = null)
        : base(id)
    {
        Name = string.Empty;
        Update(name, kind, value, valuedOn, owner, note);
    }

    private PersonalAsset()
    {
        Name = string.Empty;
    }

    private List<string> _pricePages = [];

    public string Name { get; private set; }

    public AssetKind Kind { get; private set; }

    /// <summary>Quick-sale value (Стойне: the price it sells for in about a month, not the best offer).</summary>
    public Money Value { get; private set; }

    public DateOnly ValuedOn { get; private set; }

    public Ownership Owner { get; private set; }

    public string? Note { get; private set; }

    /// <summary>
    /// For gold and silver: how many pieces of the product on <see cref="PricePages"/> this is, so the value can follow
    /// the dealers' buyback price. Null means valued by hand.
    /// </summary>
    public int? Pieces { get; private set; }

    /// <summary>The product's pages at the dealers (see <see cref="Common.PricePages"/>); empty when valued by hand.</summary>
    public IReadOnlyList<string> PricePages => _pricePages;

    public bool IsFinancial => Kind is AssetKind.Gold or AssetKind.RealEstate or AssetKind.Business or AssetKind.OtherFinancial;

    /// <summary>A home or a property to let: these have a purchase price, a loan, rent and costs.</summary>
    public bool IsProperty => Kind is AssetKind.Home or AssetKind.RealEstate;

    /// <summary>Purchase, loan, rent and costs of a property; null for other assets or when not filled in.</summary>
    public PropertyDetails? Property { get; private set; }

    public void DescribeProperty(PropertyDetails? details)
    {
        if (details is not null && !IsProperty)
        {
            throw new DomainException("Данни за покупка, кредит и наем има само жилище или имот под наем.");
        }

        Property = details is null ? null : PropertyDetails.Checked(details);
    }

    public void Update(string name, AssetKind kind, Money value, DateOnly valuedOn, Ownership owner, string? note)
    {
        Name = Guard.NotBlank(name, nameof(name));
        if (value.Amount < 0m)
        {
            throw new DomainException("Стойността не може да е отрицателна; задълженията са кредити.");
        }

        Kind = kind;
        Value = value;
        ValuedOn = valuedOn;
        Owner = owner;
        Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (kind != AssetKind.Gold)
        {
            TrackBuyback(null, []);
        }

        if (!IsProperty)
        {
            Property = null;
        }
    }

    /// <summary>Follows the dealers' buyback for that many pieces of the product on the pages; null pieces = by hand.</summary>
    public void TrackBuyback(int? pieces, IReadOnlyList<string> pricePages)
    {
        ArgumentNullException.ThrowIfNull(pricePages);
        if (pieces is null)
        {
            Pieces = null;
            _pricePages = [];
            return;
        }

        if (pieces <= 0)
        {
            throw new DomainException("Броят трябва да е поне 1 (или празно за ръчна оценка).");
        }

        if (Kind != AssetKind.Gold)
        {
            throw new DomainException("Цена от изкупуване има само за злато и сребро.");
        }

        if (pricePages.Count == 0)
        {
            throw new DomainException("Добави страницата на продукта при търговеца (igold, Tavex), за да се чете цената му.");
        }

        Pieces = pieces;
        _pricePages = [.. pricePages];
    }

    /// <summary>Values the pieces at a dealer's buyback price for one piece.</summary>
    public void RevalueAtBuyback(Money buybackPerPiece, string dealer, DateOnly on)
    {
        if (Pieces is not { } pieces)
        {
            throw new DomainException("Активът не следи цена от изкупуване.");
        }

        var perPiece = Guard.Positive(buybackPerPiece.Amount, nameof(buybackPerPiece));
        Value = new Money(perPiece * pieces, buybackPerPiece.Currency);
        ValuedOn = on;
        Note = $"изкупуване {dealer}: {perPiece:0.00} {buybackPerPiece.Currency} × {pieces}";
    }
}
