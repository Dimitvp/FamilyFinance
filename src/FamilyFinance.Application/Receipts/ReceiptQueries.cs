using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Inflation;
using FamilyFinance.Domain.Receipts;

namespace FamilyFinance.Application.Receipts;

public sealed record ReceiptSummary(Guid Id, DateTimeOffset IssuedAt, string Merchant, string Store, decimal Total, string Currency, int Lines, bool IsLinked);

public sealed record ReceiptLineView(Guid Id, int Position, string RawName, Guid? ProductId, string? ProductName, decimal Quantity, QuantityUnit Unit, decimal UnitPrice, decimal Total);

/// <summary>An expense a receipt can be attached to; <paramref name="IsLinked"/> when it already pays this one.</summary>
/// <param name="PaysAnother">The other receipt this expense already pays, or null when it is free. Choosing it moves it to this receipt.</param>
public sealed record ReceiptPaymentChoice(
    Guid Id, DateTimeOffset OccurredAt, string Account, decimal Amount, string Currency, string Category, string? Note, bool IsLinked, ReceiptLabel? PaysAnother = null);

/// <summary>A receipt as named next to the expense that pays it: store, local issue time and total.</summary>
public sealed record ReceiptLabel(string Store, DateTimeOffset IssuedAt, decimal Total, string Currency);

public sealed record ReceiptSuggestions(IReadOnlyList<string> Stores, IReadOnlyList<string> Products);

public sealed record ReceiptPaymentView(DateTimeOffset OccurredAt, string Account, decimal Amount, string Currency, string? Note);

/// <param name="PaymentsChecked">The user marked the payments as right although they don't match the receipt.</param>
public sealed record ReceiptDetail(
    Guid Id,
    DateTimeOffset IssuedAt,
    string Merchant,
    string Store,
    string? LegalName,
    decimal Total,
    string Currency,
    decimal LinesTotal,
    IReadOnlyList<string> Images,
    IReadOnlyList<ReceiptLineView> Lines,
    IReadOnlyList<ReceiptPaymentView> Payments,
    bool PaymentsChecked = false);

/// <param name="Unit">The unit most purchases are priced in (per kg, per l or per piece); the prices are in it.</param>
public sealed record ProductSummary(
    Guid Id,
    string Name,
    string Category,
    QuantityUnit Unit,
    int Purchases,
    decimal Spent,
    decimal LastPrice,
    DateOnly LastDate,
    string LastMerchant,
    decimal MinPrice,
    string MinMerchant,
    decimal MaxPrice);

/// <summary>One purchase of a product: the receipt line, its name as printed, and the price per comparable unit.</summary>
public sealed record PricePoint(DateOnly Date, string Merchant, decimal PricePerUnit, QuantityUnit Unit, decimal Quantity, decimal Total, Guid ReceiptId, Guid LineId, string RawName);

public sealed record MerchantPrice(string Merchant, int Count, decimal MinPrice, decimal AveragePrice, decimal LastPrice, DateOnly LastDate);

public sealed record ProductHistory(Guid Id, string Name, QuantityUnit Unit, IReadOnlyList<PricePoint> Points, IReadOnlyList<MerchantPrice> ByMerchant);

/// <summary>
/// How a store's prices compare with the other stores' for the same products around the same days: 100 = the same,
/// 92 = 8 % cheaper.
/// </summary>
/// <param name="Purchases">How many purchases in the store could be compared.</param>
/// <param name="HasEnoughData">False when the purchases are too few for the index to mean anything.</param>
public sealed record MerchantPriceIndex(string Merchant, decimal Index, int ComparedProducts, int Purchases, bool HasEnoughData)
{
    /// <summary>The compared products, cheapest here (against the other stores) first.</summary>
    public IReadOnlyList<MerchantProductPrice> Products { get; init; } = [];
}

/// <param name="Here">Average price per unit in this store.</param>
/// <param name="Elsewhere">Average price per unit in the other stores around the same days.</param>
public sealed record MerchantProductPrice(Guid ProductId, string Name, QuantityUnit Unit, decimal Here, decimal Elsewhere)
{
    /// <summary>How much more (+) or less (−) the product costs here than elsewhere, in percent.</summary>
    public decimal DifferencePercent => Elsewhere == 0m ? 0m : decimal.Round((Here / Elsewhere - 1m) * 100m, 1);
}

/// <summary>The personal price index over everything bought, and over everything but fuel.</summary>
/// <param name="WithoutFuel">Empty when no fuel was bought, as it would only repeat <paramref name="All"/>.</param>
public sealed record PersonalInflation(IReadOnlyList<MonthlyIndexPoint> All, IReadOnlyList<MonthlyIndexPoint> WithoutFuel);

/// <summary>Receipts, prices per product and personal inflation. Prices are compared in EUR only.</summary>
public interface IReceiptQueries
{
    Task<IReadOnlyList<ReceiptSummary>> ListAsync(int year, int month, OwnerFilter filter, CancellationToken cancellationToken);

    /// <summary>Every receipt that no transaction pays, whatever its month; newest first.</summary>
    Task<IReadOnlyList<ReceiptSummary>> UnlinkedAsync(OwnerFilter filter, CancellationToken cancellationToken);

    /// <summary>The receipts of any month found by store, product or total (see <see cref="ReceiptSearch"/>); newest first.</summary>
    Task<IReadOnlyList<FoundReceipt>> SearchAsync(string text, OwnerFilter filter, CancellationToken cancellationToken);

    Task<ReceiptDetail?> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<ProductSummary>> ProductsAsync(OwnerFilter filter, CancellationToken cancellationToken);

    Task<ProductHistory?> ProductHistoryAsync(Guid productId, OwnerFilter filter, CancellationToken cancellationToken);

    Task<IReadOnlyList<MerchantPriceIndex>> MerchantIndexAsync(OwnerFilter filter, CancellationToken cancellationToken);

    Task<PersonalInflation> PersonalInflationAsync(OwnerFilter filter, CancellationToken cancellationToken);

    /// <summary>What was bought in the month, by the products' groups from the receipts (Статистика → „По продукти“).</summary>
    Task<IReadOnlyList<ProductGroupSpending>> GroupSpendingAsync(int year, int month, OwnerFilter filter, CancellationToken cancellationToken);

    /// <summary>The same for <paramref name="months"/> months from the given one (12 from January: the year).</summary>
    Task<IReadOnlyList<ProductGroupSpending>> GroupSpendingAsync(int year, int month, int months, OwnerFilter filter, CancellationToken cancellationToken);

    /// <summary>
    /// Expenses within <paramref name="days"/> days of <paramref name="day"/>, plus those already paying
    /// <paramref name="receiptId"/>; nearest first. One that pays another receipt says which (often the same receipt
    /// entered twice), so it can still be found and moved.
    /// </summary>
    Task<IReadOnlyList<ReceiptPaymentChoice>> PaymentChoicesAsync(DateOnly day, Guid? receiptId, int days, CancellationToken cancellationToken);

    /// <summary>The receipt this transaction pays, or null when it pays none (or the receipt is gone).</summary>
    Task<ReceiptLabel?> ReceiptPaidByAsync(Guid transactionId, CancellationToken cancellationToken);

    /// <summary>Names to suggest while typing: stores (each by its one name; the text of a receipt only when it has no merchant) and products.</summary>
    Task<ReceiptSuggestions> SuggestionsAsync(CancellationToken cancellationToken);
}

/// <summary>
/// One group of products ("бира", "мляко и млечни") in a month: what its receipt lines add up to. Only receipts in
/// the base currency count; a line with no product goes to "без продукт".
/// </summary>
public sealed record ProductGroupSpending(string Group, decimal Amount, int Lines, IReadOnlyList<ProductSpending> Products);

/// <summary>One product in a group's month: how much of it was bought, how often, for how much.</summary>
public sealed record ProductSpending(string Name, decimal Quantity, QuantityUnit Unit, int Purchases, decimal Amount);
