using FamilyFinance.Application.Abstractions;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Shopping;

namespace FamilyFinance.Application.Shopping;

public sealed record ShoppingGroupView(Guid Id, string Name);

/// <summary>The parts of the shop the lists are grouped by: made, renamed, put in the shop's order and removed.</summary>
public sealed class ShoppingGroupService(IShoppingGroupRepository groups, IShoppingListRepository lists, IUnitOfWork unitOfWork)
{
    /// <summary>A start that fits most supermarkets; each can be renamed, moved or removed.</summary>
    public static readonly IReadOnlyList<string> Usual = ["Плодове и зеленчуци", "Хлебни", "Месо и колбаси", "Млечни", "Напитки", "Домакински"];

    /// <summary>In the shop's order.</summary>
    public async Task<IReadOnlyList<ShoppingGroupView>> ListAsync(CancellationToken cancellationToken) =>
        [.. (await groups.ListAsync(cancellationToken).ConfigureAwait(false)).Select(g => new ShoppingGroupView(g.Id, g.Name))];

    public async Task<Guid> AddAsync(string name, CancellationToken cancellationToken)
    {
        var all = await groups.ListAsync(cancellationToken).ConfigureAwait(false);
        EnsureFree(all, name, except: null);
        var group = new ShoppingGroup(Guid.NewGuid(), name, all.Count == 0 ? 0 : all.Max(g => g.Order) + 1);
        groups.Add(group);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return group.Id;
    }

    /// <summary>Adds those of <see cref="Usual"/> that are not there yet, after the existing ones.</summary>
    public async Task<int> AddUsualAsync(CancellationToken cancellationToken)
    {
        var all = (await groups.ListAsync(cancellationToken).ConfigureAwait(false)).ToList();
        var next = all.Count == 0 ? 0 : all.Max(g => g.Order) + 1;
        var added = 0;
        foreach (var name in Usual.Where(n => !all.Any(g => Same(g.Name, n))))
        {
            groups.Add(new ShoppingGroup(Guid.NewGuid(), name, next++));
            added++;
        }

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return added;
    }

    public async Task RenameAsync(Guid id, string name, CancellationToken cancellationToken)
    {
        var all = await groups.ListAsync(cancellationToken).ConfigureAwait(false);
        var group = Find(all, id);
        EnsureFree(all, name, except: id);
        group.Rename(name);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>One place earlier (<paramref name="step"/> -1) or later (+1) in the shop.</summary>
    public async Task MoveAsync(Guid id, int step, CancellationToken cancellationToken)
    {
        var all = (await groups.ListAsync(cancellationToken).ConfigureAwait(false)).ToList();
        var from = all.IndexOf(Find(all, id));
        var to = from + Math.Sign(step);
        if (step == 0 || to < 0 || to >= all.Count)
        {
            return;
        }

        (all[from], all[to]) = (all[to], all[from]);
        for (var i = 0; i < all.Count; i++)
        {
            if (all[i].Order != i)
            {
                all[i].PlaceAt(i); // also tidies orders that two devices made the same
            }
        }

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The group goes; its items stay on their lists among "Други" and nothing is remembered for it.</summary>
    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var group = Find(await groups.ListAsync(cancellationToken).ConfigureAwait(false), id);
        foreach (var list in await lists.ListAsync(cancellationToken).ConfigureAwait(false))
        {
            list.LeaveGroup(id);
        }

        foreach (var choice in await groups.ChoicesInAsync(id, cancellationToken).ConfigureAwait(false))
        {
            groups.Remove(choice);
        }

        groups.Remove(group);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static ShoppingGroup Find(IEnumerable<ShoppingGroup> all, Guid id) =>
        all.FirstOrDefault(g => g.Id == id) ?? throw new NotFoundException("Shopping group", id);

    private static void EnsureFree(IEnumerable<ShoppingGroup> all, string name, Guid? except)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (all.Any(g => g.Id != except && Same(g.Name, name)))
        {
            throw new DomainException($"Вече има група „{name.Trim()}“.");
        }
    }

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
