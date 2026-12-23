namespace FamilyFinance.Domain.Receipts;

/// <summary>What one unit of a product cost. Prices in different units (per kg, per piece) can't be compared.</summary>
public readonly record struct ComparablePrice(decimal Amount, QuantityUnit Unit);

/// <summary>A product as its prices are compared: cucumbers per kg and cucumbers per piece are followed separately.</summary>
public readonly record struct PricedProduct(Guid ProductId, QuantityUnit Unit);
