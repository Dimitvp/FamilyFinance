namespace FamilyFinance.Domain.Receipts;

/// <summary>Tells a changed price from another thing sold under the same name.</summary>
public static class SameGoods
{
    /// <summary>
    /// A price more than twice another is hardly the same thing at another price: corn out of season, a cake against
    /// a biscuit, a mistyped quantity. Compared, one such purchase can outweigh all the others.
    /// </summary>
    private const decimal MaxRatio = 2m;

    public static bool CanCompare(decimal price, decimal other) => price <= other * MaxRatio && other <= price * MaxRatio;
}
