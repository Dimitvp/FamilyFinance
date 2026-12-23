using FamilyFinance.Application.Abstractions;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Merchants;

namespace FamilyFinance.Application.Receipts;

/// <summary>A store as the user knows it, with how many receipts it has.</summary>
/// <param name="LastVisit">The day of its newest receipt; null when it has none.</param>
/// <param name="OtherNames">Its other names: earlier ones, merged ones and those printed on receipts.</param>
public sealed record StoreSummary(Guid Id, string Name, int Receipts, DateOnly? LastVisit, IReadOnlyList<string> OtherNames);

/// <summary>Read side of the store names.</summary>
public interface IStoreQueries
{
    /// <summary>Every store by name, including those with no receipts left.</summary>
    Task<IReadOnlyList<StoreSummary>> ListAsync(CancellationToken cancellationToken);
}

/// <summary>Keeps one name per store, so prices are compared between stores and not between spellings.</summary>
public interface IStoreNameService
{
    /// <summary>
    /// Gives the stores one name from now on: a single store is renamed, several become one. A store that already has
    /// the name is one of them too. The receipts stay as they are, only the store they belong to changes.
    /// </summary>
    Task UseNameAsync(IReadOnlyCollection<Guid> storeIds, string name, CancellationToken cancellationToken);
}

public sealed class StoreNameService(IMerchantRepository merchants, IReceiptRepository receipts, IUnitOfWork unitOfWork) : IStoreNameService
{
    public async Task UseNameAsync(IReadOnlyCollection<Guid> storeIds, string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(storeIds);
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainException("Напиши името на магазина.");
        }

        var newName = name.Trim();
        var all = await merchants.ListAsync(cancellationToken).ConfigureAwait(false);
        var chosen = storeIds.Distinct()
            .Select(id => all.FirstOrDefault(m => m.Id == id) ?? throw new NotFoundException("Merchant", id))
            .ToList();
        if (chosen.Count == 0)
        {
            throw new DomainException("Избери магазин.");
        }

        // The store that already has the name stays, so its company data goes on belonging to that name.
        var keep = chosen.Find(m => HasName(m, newName)) ?? all.FirstOrDefault(m => HasName(m, newName)) ?? chosen[0];
        await FoldAsync(chosen.Where(m => m.Id != keep.Id).ToList(), keep, cancellationToken).ConfigureAwait(false);
        keep.Rename(newName);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task FoldAsync(List<Merchant> others, Merchant keep, CancellationToken cancellationToken)
    {
        if (others.Count == 0)
        {
            return;
        }

        foreach (var receipt in await receipts.WithMerchantsAsync([.. others.Select(m => m.Id)], cancellationToken).ConfigureAwait(false))
        {
            receipt.AssignMerchant(keep.Id);
        }

        foreach (var other in others)
        {
            keep.Absorb(other);
            merchants.Remove(other);
        }
    }

    private static bool HasName(Merchant merchant, string name) => string.Equals(merchant.DisplayName, name, StringComparison.OrdinalIgnoreCase);
}
