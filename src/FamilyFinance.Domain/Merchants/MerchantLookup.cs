namespace FamilyFinance.Domain.Merchants;

/// <summary>Finds the merchant a text means.</summary>
public static class MerchantLookup
{
    /// <summary>
    /// The merchant with exactly this name, otherwise one whose alias is part of the text. The exact name comes first:
    /// "Магазин Аванти" is that shop even when another one is known as "Аванти".
    /// </summary>
    public static Merchant? FindKnownAs(this IReadOnlyCollection<Merchant> merchants, string text)
    {
        ArgumentNullException.ThrowIfNull(merchants);
        return merchants.FirstOrDefault(m => string.Equals(m.DisplayName, text.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? merchants.FirstOrDefault(m => m.IsNamed(text))
            ?? merchants.FirstOrDefault(m => m.IsKnownAs(text));
    }
}
