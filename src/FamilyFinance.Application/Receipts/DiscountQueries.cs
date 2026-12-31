using FamilyFinance.Application.Export;
using FamilyFinance.Application.Queries;

namespace FamilyFinance.Application.Receipts;

/// <summary>What a store took off the prices in a period (Статистика → „Отстъпки“).</summary>
/// <param name="Paid">What all the receipts from the store in the period add up to, with a discount or not.</param>
/// <param name="Products">The products with a discount, most saved first.</param>
public sealed record StoreDiscounts(string Store, decimal Saved, decimal Paid, int Receipts, int DiscountedReceipts, IReadOnlyList<ProductDiscount> Products);

/// <param name="Name">Null for the discounts on whole receipts.</param>
/// <param name="Times">How many times it was bought with a discount.</param>
public sealed record ProductDiscount(string? Name, decimal Saved, int Times);

public interface IDiscountQueries
{
    /// <summary>
    /// The stores that gave a discount in the period, most saved first. Only receipts in the base currency count.
    /// </summary>
    Task<IReadOnlyList<StoreDiscounts>> DiscountsByStoreAsync(ExportPeriod period, OwnerFilter filter, CancellationToken cancellationToken);
}
