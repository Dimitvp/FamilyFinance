using FamilyFinance.Domain.Common;

namespace FamilyFinance.Domain.Receipts;

/// <summary>
/// An article as a store chain lists it in the KZP open price data ("Лидл", "Pirinsko Бира 4,4% алк. 9,8°Р").
/// The retailer's own product code differs between chains and isn't an EAN, so the chain's name for it is the key.
/// </summary>
public sealed record ShopItem
{
    public ShopItem(string chain, string name)
    {
        Chain = Guard.NotBlank(chain, nameof(chain)).Trim();
        Name = Guard.NotBlank(name, nameof(name)).Trim();
    }

    public string Chain { get; }

    public string Name { get; }

    public bool Is(string chain, string name) =>
        string.Equals(Chain, chain.Trim(), StringComparison.OrdinalIgnoreCase)
        && string.Equals(Name, name.Trim(), StringComparison.OrdinalIgnoreCase);
}
