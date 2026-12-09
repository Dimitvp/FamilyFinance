using FamilyFinance.Application.Abstractions;
using FamilyFinance.Domain.Receipts;

namespace FamilyFinance.Application.Receipts;

/// <summary>
/// All products by name for one unit of work: re-points a receipt line to the product with a given name,
/// creating it when the name is new (with the old product's category and a size read from the name).
/// </summary>
internal sealed class ProductCatalog
{
    private readonly IProductRepository _repository;
    private readonly Dictionary<string, Product> _byName;
    private readonly Dictionary<Guid, Product> _byId;

    private ProductCatalog(IProductRepository repository, IReadOnlyList<Product> products)
    {
        _repository = repository;
        _byName = products.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
        _byId = products.ToDictionary(p => p.Id);
    }

    public static async Task<ProductCatalog> LoadAsync(IProductRepository repository, CancellationToken cancellationToken) =>
        new(repository, await repository.ListAsync(cancellationToken).ConfigureAwait(false));

    public Product? Find(Guid id) => _byId.GetValueOrDefault(id);

    public Product? Find(string name) => _byName.GetValueOrDefault(name.Trim());

    /// <summary>Counts the line as the named product. Returns false when the name is blank or already the line's product.</summary>
    public bool Assign(ReceiptLine line, string rawName)
    {
        var name = rawName.Trim();
        var current = line.ProductId is { } id ? Find(id) : null;
        if (name.Length == 0 || string.Equals(current?.Name, name, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (Find(name) is not { } product)
        {
            product = Product.ForLine(Guid.NewGuid(), name, current?.Category ?? "друго", line.Unit);
            _repository.Add(product);
            _byName[name] = product;
            _byId[product.Id] = product;
        }

        product.AddAlias(line.RawName);
        line.MatchProduct(product.Id);
        return true;
    }

    /// <summary>Renames a product; when another product already has the name, they are one and this one is folded into it.</summary>
    public Product Rename(Product product, string rawName, IEnumerable<ReceiptLine> productLines)
    {
        var name = rawName.Trim();
        if (Find(name) is { } other && other.Id != product.Id)
        {
            other.Absorb(product);
            foreach (var line in productLines.Where(l => l.ProductId == product.Id))
            {
                line.MatchProduct(other.Id);
            }

            Remove(product);
            return other;
        }

        _byName.Remove(product.Name);
        product.Rename(name);
        _byName[product.Name] = product;
        return product;
    }

    public void Remove(Product product)
    {
        _byName.Remove(product.Name);
        _byId.Remove(product.Id);
        _repository.Remove(product);
    }
}
