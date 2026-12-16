using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Currencies;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;

namespace FamilyFinance.Application.ShopPrices;

/// <summary>
/// The settlement whose shop prices are compared, for the running app: read from <see cref="HouseholdSettings"/> at
/// start and after a change. Sofia until loaded.
/// </summary>
public sealed class ShopSettlement
{
    public string Code { get; private set; } = HouseholdSettings.DefaultSettlementCode;

    public string Name { get; private set; } = HouseholdSettings.DefaultSettlementName;

    internal void Use(string code, string name) => (Code, Name) = (code, name);
}

/// <summary>A settlement in the KZP data whose shop addresses mention the name searched for.</summary>
/// <param name="Stores">Shops there that mention it; the true settlement has by far the most.</param>
public sealed record SettlementMatch(string Code, int Stores, string ExampleStore);

/// <summary>Finds settlement codes by name in the shops' addresses, since the open data carries only the codes.</summary>
public interface ISettlementFinder
{
    Task<IReadOnlyList<SettlementMatch>> FindAsync(string name, CancellationToken cancellationToken);
}

/// <summary>Settings → Цени в магазините: which town's shops the prices come from.</summary>
public interface IShopSettlementService
{
    Task LoadAsync(CancellationToken cancellationToken);

    /// <summary>Settlements whose shops mention the name, the likeliest first.</summary>
    Task<IReadOnlyList<SettlementMatch>> FindAsync(string name, CancellationToken cancellationToken);

    Task ChooseAsync(string code, string name, CancellationToken cancellationToken);
}

/// <inheritdoc cref="IShopSettlementService"/>
public sealed class ShopSettlementService(IHouseholdSettingsRepository settings, ISettlementFinder finder, IUnitOfWork unitOfWork, ShopSettlement current)
    : IShopSettlementService
{
    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        if (await settings.GetAsync(cancellationToken).ConfigureAwait(false) is { } stored)
        {
            current.Use(stored.ShopSettlementCode, stored.ShopSettlementName);
        }
    }

    /// <summary>Settlements whose shops mention the name, the likeliest first.</summary>
    public async Task<IReadOnlyList<SettlementMatch>> FindAsync(string name, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length < 3)
        {
            throw new DomainException("Въведи името на населеното място (поне 3 букви), напр. Пловдив.");
        }

        return await finder.FindAsync(name.Trim(), cancellationToken).ConfigureAwait(false);
    }

    public async Task ChooseAsync(string code, string name, CancellationToken cancellationToken)
    {
        var stored = await settings.GetAsync(cancellationToken).ConfigureAwait(false);
        if (stored is null)
        {
            stored = new HouseholdSettings(Currency.Eur);
            settings.Add(stored);
        }

        stored.ChooseShopSettlement(code, name);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        current.Use(stored.ShopSettlementCode, stored.ShopSettlementName);
    }
}
