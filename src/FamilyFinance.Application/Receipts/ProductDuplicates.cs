using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Text;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Receipts;

namespace FamilyFinance.Application.Receipts;

/// <summary>One product in a group that looks like the same thing written differently.</summary>
public sealed record DuplicateProduct(Guid Id, string Name, string Category, int Purchases);

/// <summary>Products with the same words in another order or spelling and the same package size.</summary>
public sealed record DuplicateGroup(IReadOnlyList<DuplicateProduct> Products)
{
    /// <summary>The name to keep by default: the most bought one.</summary>
    public DuplicateProduct Suggested => Products.MaxBy(p => p.Purchases)!;
}

/// <summary>
/// Finds products made from receipts that are probably one product ("Хляб Добруджа Симид 830 г", "СИМИД ХЛЯБ
/// ДОБРУДЖА 830ГР"): the same words in any order, case or alphabet, and the same size. It only suggests; merging is
/// the user's choice, because "Бира Шьофенхофер грейпфрут" and "Бира Шьофенхофер" are not the same.
/// </summary>
public sealed partial class ProductDuplicateService(IProductRepository products, IReceiptQueries queries, ProductService productService)
{
    private static readonly HashSet<string> Units = ["г", "гр", "кг", "мл", "л", "бр", "g", "kg", "ml", "l", "x", "х"];

    public async Task<IReadOnlyList<DuplicateGroup>> FindAsync(CancellationToken cancellationToken)
    {
        var all = await products.ListAsync(cancellationToken).ConfigureAwait(false);
        var purchases = (await queries.ProductsAsync(OwnerFilter.Everyone, cancellationToken).ConfigureAwait(false)).ToDictionary(p => p.Id, p => p.Purchases);
        return all
            .Where(p => purchases.ContainsKey(p.Id))
            .GroupBy(Key)
            .Where(g => g.Key.Length > 0 && g.Count() > 1)
            .Select(g => new DuplicateGroup(g.Select(p => new DuplicateProduct(p.Id, p.Name, p.Category, purchases[p.Id]))
                .OrderByDescending(p => p.Purchases).ToList()))
            .OrderByDescending(g => g.Products.Sum(p => p.Purchases))
            .ToList();
    }

    /// <summary>Folds the others into the kept product (purchases, receipt names and shop links). Returns the kept id.</summary>
    public async Task<Guid> MergeAsync(Guid keepId, IReadOnlyCollection<Guid> others, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(others);
        var keep = (await products.ListAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(p => p.Id == keepId)
            ?? throw new NotFoundException("Product", keepId);
        var change = new ProductChange(keep.Name, keep.Category, new ProductSize(keep.ComparableUnit, keep.UnitsPerPackage));
        foreach (var id in others.Where(id => id != keepId))
        {
            await productService.SaveAsync(id, change, new Dictionary<Guid, string>(), cancellationToken).ConfigureAwait(false);
        }

        return keepId;
    }

    /// <summary>
    /// Sorted words, the numbers that aren't the package size (fat %, pieces, clothing size) and the comparable size:
    /// equal keys are probably the same product. "500 мл" and "0.5 л" agree through the size, "2.9%" and "4.5%" don't.
    /// </summary>
    public static string Key(Product product)
    {
        ArgumentNullException.ThrowIfNull(product);
        var words = NameWords.Words(product.Name, Units).Order(StringComparer.Ordinal).ToList();
        if (words.Count == 0)
        {
            return string.Empty;
        }

        var withoutSize = SizeText().Replace(product.Name, " ");
        var numbers = Number().Matches(withoutSize).Select(m => m.Value.Replace(',', '.')).Order(StringComparer.Ordinal);
        return $"{string.Join(' ', words)}|{string.Join(' ', numbers)}|{product.ComparableUnit}|{product.UnitsPerPackage:0.###}";
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"\d+(?:[.,]\d+)?\s*(?:кг|гр|г|мл|л|kg|g|ml|l)(?![\p{L}])", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex SizeText();

    [System.Text.RegularExpressions.GeneratedRegex(@"\d+(?:[.,]\d+)?")]
    private static partial System.Text.RegularExpressions.Regex Number();
}
