using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Receipts;

namespace FamilyFinance.Application.Receipts;

/// <param name="Name">The group as products name it.</param>
/// <param name="Products">How many products are in it (a named group may have none yet).</param>
/// <param name="BudgetCategoryId">The budget category it counts in; null: the payment's own.</param>
public sealed record ProductGroupInfo(string Name, int Products, Guid? BudgetCategoryId)
{
    /// <summary>The group a product gets when nothing better is known; it never counts in another category.</summary>
    public const string Other = "друго";

    public bool IsOther => string.Equals(Name, Other, StringComparison.OrdinalIgnoreCase);
}

/// <param name="Suggestion">A group guessed from the name, for a product in „друго“; null when not sure.</param>
public sealed record GroupedProduct(Guid Id, string Name, string Group, int Purchases, decimal Spent, string? Suggestion);

/// <summary>
/// Категории → „Групи продукти“: the groups of products from the receipts - renamed, merged, made, the products
/// moved between them - and which budget category each counts in. Nothing here is required.
/// </summary>
public sealed class ProductGroupService(
    IProductRepository products, IProductGroupRepository groups, IReceiptQueries receipts, IUnitOfWork unitOfWork)
{
    /// <summary>Every group with products or a name of its own; „друго“ first while it has products, then by name.</summary>
    public async Task<IReadOnlyList<ProductGroupInfo>> GroupsAsync(CancellationToken cancellationToken)
    {
        var all = await products.ListAsync(cancellationToken).ConfigureAwait(false);
        var named = await groups.ListAsync(cancellationToken).ConfigureAwait(false);
        var counts = all.GroupBy(p => p.Category.Trim(), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        return [.. counts.Keys.Concat(named.Select(g => g.Name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(name => new ProductGroupInfo(name, counts.GetValueOrDefault(name), Row(named, name)?.BudgetCategoryId))
            .OrderBy(g => g.IsOther && g.Products > 0 ? 0 : 1)
            .ThenBy(g => g.Name, StringComparer.CurrentCulture)];
    }

    /// <summary>The group's products, most bought first; in „друго“ each with a guess from its name.</summary>
    public async Task<IReadOnlyList<GroupedProduct>> ProductsAsync(string group, CancellationToken cancellationToken)
    {
        var all = await receipts.ProductsAsync(OwnerFilter.Everyone, cancellationToken).ConfigureAwait(false);
        var known = all.Where(p => !IsOther(p.Category)).Select(p => (p.Name, p.Category)).ToList();
        var names = (await GroupsAsync(cancellationToken).ConfigureAwait(false)).Select(g => g.Name).Where(n => !IsOther(n)).ToList();
        return [.. all
            .Where(p => string.Equals(p.Category.Trim(), group.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(p => p.Purchases).ThenBy(p => p.Name, StringComparer.CurrentCulture)
            .Select(p => new GroupedProduct(p.Id, p.Name, p.Category, p.Purchases, p.Spent,
                IsOther(p.Category) ? GroupSuggester.Suggest(p.Name, known, names) : null))];
    }

    /// <summary>What the receipt editor needs to fill in a line's group as the product is typed.</summary>
    public async Task<GroupHints> HintsAsync(CancellationToken cancellationToken)
    {
        var all = await products.ListAsync(cancellationToken).ConfigureAwait(false);
        var names = (await GroupsAsync(cancellationToken).ConfigureAwait(false)).Select(g => g.Name).ToList();
        return new GroupHints(all.Select(p => (p.Name, p.Category)).ToList(), names);
    }

    /// <summary>Which budget category the group counts in; null: the payment's own.</summary>
    public async Task SetBudgetAsync(string group, Guid? budgetCategoryId, CancellationToken cancellationToken)
    {
        var row = await RowAsync(group, cancellationToken).ConfigureAwait(false);
        if (row is null)
        {
            groups.Add(new ProductGroup(Guid.NewGuid(), group, budgetCategoryId));
        }
        else
        {
            row.CountIn(budgetCategoryId);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A new, empty group to move products into.</summary>
    public async Task CreateAsync(string name, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if ((await GroupsAsync(cancellationToken).ConfigureAwait(false)).Any(g => Same(g.Name, name)))
        {
            return;
        }

        groups.Add(new ProductGroup(Guid.NewGuid(), name));
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Renames a group - or, to the name of another one, merges it there: its products move, and the other keeps its
    /// budget category (taking this one's if it had none).
    /// </summary>
    public async Task RenameAsync(string from, string to, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(to);
        to = to.Trim();
        foreach (var product in (await products.ListAsync(cancellationToken).ConfigureAwait(false)).Where(p => Same(p.Category, from)))
        {
            product.ChangeCategory(to);
        }

        var named = await groups.ListAsync(cancellationToken).ConfigureAwait(false);
        var source = named.Where(g => Same(g.Name, from)).OrderBy(g => g.Id).ToList();
        var target = Same(from, to) ? null : Row(named, to);
        if (target is null && source.Count > 0)
        {
            source[0].Rename(to);
            source.RemoveAt(0);
        }
        else if (target is not null && target.BudgetCategoryId is null)
        {
            target.CountIn(source.Select(s => s.BudgetCategoryId).FirstOrDefault(c => c is not null));
        }

        foreach (var extra in source)
        {
            groups.Remove(extra);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Moves products to groups (product id → group), all at once.</summary>
    public async Task MoveAsync(IReadOnlyDictionary<Guid, string> moves, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(moves);
        foreach (var product in (await products.ListAsync(cancellationToken).ConfigureAwait(false)).Where(p => moves.ContainsKey(p.Id)))
        {
            if (moves[product.Id] is { Length: > 0 } group && !Same(product.Category, group))
            {
                product.ChangeCategory(group.Trim());
            }
        }

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static bool IsOther(string group) => Same(group, ProductGroupInfo.Other);

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>The oldest row of a group (two devices may have named it at the same time).</summary>
    private static ProductGroup? Row(IEnumerable<ProductGroup> named, string name) =>
        named.Where(g => Same(g.Name, name)).MinBy(g => g.Id);

    private async Task<ProductGroup?> RowAsync(string name, CancellationToken cancellationToken) =>
        Row(await groups.ListAsync(cancellationToken).ConfigureAwait(false), name);
}

/// <summary>
/// Guesses a product's group from its name, only when the guess is safe: products already in a group that start with
/// the same word ("Бира Апостол" → where "Бира Загорка" and "Бира Шумен" are), or a group named like that word. None
/// otherwise - the person chooses.
/// </summary>
public static class GroupSuggester
{
    public static string? Suggest(string name, IEnumerable<(string Name, string Group)> known, IEnumerable<string> groups)
    {
        ArgumentNullException.ThrowIfNull(known);
        ArgumentNullException.ThrowIfNull(groups);
        if (FirstWord(name) is not { } first)
        {
            return null;
        }

        var votes = known
            .Where(k => FirstWord(k.Name) == first)
            .GroupBy(k => k.Group.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => (Group: g.Key, Count: g.Count()))
            .OrderByDescending(v => v.Count)
            .ToList();
        if (votes.Count > 0)
        {
            // Only a clear winner: two groups as common as each other means it is not safe to guess.
            return votes.Count == 1 || votes[0].Count > votes[1].Count ? votes[0].Group : null;
        }

        // "Бира …" with a group "бира" (or "Банани" with "банани"): the word and the group share their stem.
        return groups.FirstOrDefault(g => FirstWord(g) is { } word && Stem(word) == Stem(first));
    }

    /// <summary>The first word of at least three letters, lower case ("бира" from "Бира Schöfferhofer кен 0.5 л").</summary>
    private static string? FirstWord(string text) =>
        text.Split([' ', ',', '.', '-', '(', ')', '/', '„', '“', '"'], StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.ToLowerInvariant())
            .FirstOrDefault(w => w.Length >= 3 && w.All(char.IsLetter));

    /// <summary>The word without its Bulgarian plural or article ending, so „банани“ meets „банан“.</summary>
    private static string Stem(string word) => word.Length > 4 ? word[..Math.Max(4, word.Length - 2)] : word;
}

/// <summary>
/// A line's group as its product is typed: a known product's own group, else a safe guess from the name
/// (<see cref="GroupSuggester"/>), else nothing - the person writes it or leaves it („друго“).
/// </summary>
public sealed class GroupHints
{
    private readonly Dictionary<string, string> _known;
    private readonly List<(string Name, string Group)> _grouped;

    public GroupHints(IReadOnlyCollection<(string Name, string Group)> products, IReadOnlyList<string> groups)
    {
        ArgumentNullException.ThrowIfNull(products);
        _known = products.GroupBy(p => p.Name.Trim(), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Group, StringComparer.OrdinalIgnoreCase);
        _grouped = [.. products.Where(p => !string.Equals(p.Group.Trim(), ProductGroupInfo.Other, StringComparison.OrdinalIgnoreCase))];
        Groups = groups;
    }

    public static GroupHints Empty { get; } = new([], []);

    public IReadOnlyList<string> Groups { get; }

    /// <returns>The group, and whether it is a guess (a new product) rather than the product's own.</returns>
    public (string? Group, bool Guessed) For(string product)
    {
        var name = product.Trim();
        if (name.Length == 0)
        {
            return (null, false);
        }

        if (_known.TryGetValue(name, out var group))
        {
            return (group, false);
        }

        return GroupSuggester.Suggest(name, _grouped, Groups.Where(g => !string.Equals(g, ProductGroupInfo.Other, StringComparison.OrdinalIgnoreCase))) is { } guess
            ? (guess, true)
            : (null, false);
    }
}
