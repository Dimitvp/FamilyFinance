using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Receipts;

namespace FamilyFinance.Application.Receipts;

/// <summary>A product as the user edits it: name, category, package size and every purchase counted as it.</summary>
public sealed record ProductDetails(Guid Id, string Name, string Category, ProductSize Size, IReadOnlyList<PricePoint> Purchases, IReadOnlyList<string> Categories)
{
    /// <summary>The budget category the product counts in on its own, over its group's; null: as its group.</summary>
    public Guid? BudgetCategoryId { get; init; }
}

/// <summary>What the user set for a product. A name that another product already has merges the two.</summary>
public sealed record ProductChange(string Name, string Category, ProductSize Size);

/// <summary>
/// Hand corrections to products made from receipts: "Бира" is really "Бира Пиринско 0.5 л", the frankfurters are a
/// 240 g pack, or two products are the same. Receipts often don't print the brand, so the user can say it here.
/// </summary>
public sealed class ProductService(IProductRepository products, IReceiptRepository receipts, IReceiptQueries queries, IUnitOfWork unitOfWork)
{
    public async Task<ProductDetails> GetAsync(Guid productId, CancellationToken cancellationToken)
    {
        var all = await products.ListAsync(cancellationToken).ConfigureAwait(false);
        var product = all.FirstOrDefault(p => p.Id == productId) ?? throw new NotFoundException("Product", productId);
        var history = await queries.ProductHistoryAsync(productId, OwnerFilter.Everyone, cancellationToken).ConfigureAwait(false);
        var categories = all.Select(p => p.Category).Distinct(StringComparer.CurrentCultureIgnoreCase).Order(StringComparer.CurrentCulture).ToList();
        return new ProductDetails(product.Id, product.Name, product.Category, new ProductSize(product.ComparableUnit, product.UnitsPerPackage),
            history?.Points ?? [], categories)
        {
            BudgetCategoryId = product.BudgetCategoryId,
        };
    }

    /// <summary>
    /// First moves the purchases given a different name to that product (a new one when the name is new), then applies
    /// the change to the product. Returns the product's id afterwards — another one if it was merged, null if nothing was left of it.
    /// </summary>
    public async Task<Guid?> SaveAsync(Guid productId, ProductChange change, IReadOnlyDictionary<Guid, string> lineNames, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(lineNames);
        if (string.IsNullOrWhiteSpace(change.Name) || string.IsNullOrWhiteSpace(change.Category))
        {
            throw new DomainException("Продуктът трябва да има име и категория.");
        }

        var catalog = await ProductCatalog.LoadAsync(products, cancellationToken).ConfigureAwait(false);
        var product = catalog.Find(productId) ?? throw new NotFoundException("Product", productId);
        var lines = (await receipts.WithProductAsync(productId, cancellationToken).ConfigureAwait(false))
            .SelectMany(r => r.Lines)
            .Where(l => l.ProductId == productId)
            .ToList();

        foreach (var line in lines)
        {
            if (lineNames.TryGetValue(line.Id, out var name))
            {
                catalog.Assign(line, name);
            }
        }

        Guid? result;
        if (lines.All(l => l.ProductId != productId))
        {
            catalog.Remove(product);
            result = null;
        }
        else
        {
            product.ChangeCategory(change.Category.Trim());
            product.ChangeSize(change.Size);
            result = catalog.Rename(product, change.Name, lines).Id;
        }

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return result;
    }
}
