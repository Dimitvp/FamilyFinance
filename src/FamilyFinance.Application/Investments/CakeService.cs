using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Currencies;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Assets;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Investments;

namespace FamilyFinance.Application.Investments;

/// <param name="InstrumentId">Null for an asset valued by hand (an investment property, a gold bar).</param>
/// <param name="Percent">Share of the whole cake.</param>
/// <param name="IsLayerChosen">The user put the instrument in its layer (not the default by type).</param>
public sealed record CakePiece(Guid? InstrumentId, string Name, string Detail, decimal Value, decimal Percent, bool IsLayerChosen);

/// <param name="Target">The share aimed for; null until targets are set.</param>
public sealed record CakeSlice(CakeLayer Layer, decimal Value, decimal Percent, decimal? Target, IReadOnlyList<CakePiece> Pieces)
{
    /// <summary>Percentage points above (positive) or below the target.</summary>
    public decimal? Off => Target is { } target ? Percent - target : null;
}

/// <param name="HeavyCherries">Cherries that weigh more than the most one cherry should.</param>
/// <param name="WithoutRate">Currencies with no rate in the app: those positions are left out.</param>
public sealed record CakeView(decimal Total, IReadOnlyList<CakeSlice> Slices, CakeTargets? Targets, IReadOnlyList<CakePiece> HeavyCherries, IReadOnlyList<string> WithoutRate);

/// <summary>
/// Стойне's investment cake: how the invested wealth splits into investment property, gold, broad index ETFs,
/// thematic ETFs (glaze) and single bets (cherries), against the shares the household aims for. The home one lives in
/// is not part of it; the price is the last known one.
/// </summary>
public sealed class CakeService(
    PortfolioService portfolio,
    IInstrumentRepository instruments,
    IPersonalAssetRepository assets,
    IHouseholdSettingsRepository settings,
    ICurrencyRateRepository rates,
    BaseCurrency baseCurrency,
    IUnitOfWork unitOfWork)
{
    public async Task<CakeView> GetAsync(OwnerFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var currencies = new CurrencyRates(baseCurrency.Value, await rates.ListAsync(cancellationToken).ConfigureAwait(false));
        var bySymbol = (await instruments.ListAsync(cancellationToken).ConfigureAwait(false)).GroupBy(i => i.QuoteSymbol, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.MinBy(i => i.Id)!, StringComparer.OrdinalIgnoreCase);
        var positions = (await portfolio.GetAsync(false, cancellationToken, filter).ConfigureAwait(false)).Positions.Where(p => p.Quantity > 0m).ToList();
        var missing = new HashSet<string>(StringComparer.Ordinal);

        var pieces = new List<(CakeLayer Layer, CakePiece Piece)>();
        foreach (var group in positions.GroupBy(p => p.Symbol, StringComparer.OrdinalIgnoreCase))
        {
            if (!bySymbol.TryGetValue(group.Key, out var instrument))
            {
                continue;
            }

            var value = 0m;
            foreach (var p in group)
            {
                if (currencies.ToBase(new Money(p.Value, new Currency(p.Currency))) is { } inBase)
                {
                    value += inBase.Amount;
                }
                else
                {
                    missing.Add(p.Currency);
                }
            }

            var accountsText = string.Join(", ", group.Select(p => p.AccountName).Distinct());
            pieces.Add((instrument.CakeLayerOrDefault, new CakePiece(instrument.Id, instrument.QuoteSymbol, $"{instrument.Name} · {accountsText}", value, 0m, instrument.CakeLayer is not null)));
        }

        foreach (var asset in (await assets.ListAsync(cancellationToken).ConfigureAwait(false)).Where(a => filter.Matches(a.Owner)))
        {
            CakeLayer? layer = asset.Kind switch
            {
                AssetKind.RealEstate => CakeLayer.RealEstate,
                AssetKind.Gold => CakeLayer.Gold,
                _ => null,
            };
            if (layer is { } l)
            {
                pieces.Add((l, new CakePiece(null, asset.Name, "оценка на ръка", currencies.ToBase(asset.Value)?.Amount ?? asset.Value.Amount, 0m, false)));
            }
        }

        var total = pieces.Sum(p => p.Piece.Value);
        decimal Share(decimal value) => total == 0m ? 0m : decimal.Round(value / total * 100m, 1);
        var targets = (await settings.GetAsync(cancellationToken).ConfigureAwait(false))?.CakeTargets;
        var slices = Enum.GetValues<CakeLayer>()
            .Select(layer =>
            {
                var inLayer = pieces.Where(p => p.Layer == layer).Select(p => p.Piece with { Percent = Share(p.Piece.Value) }).OrderByDescending(p => p.Value).ToList();
                var value = inLayer.Sum(p => p.Value);
                return new CakeSlice(layer, value, Share(value), targets?.For(layer), inLayer);
            })
            .ToList();
        var maxCherry = targets?.MaxCherryPosition ?? CakeTargets.DefaultMaxCherry;
        var heavy = slices.Single(s => s.Layer == CakeLayer.Cherry).Pieces.Where(p => p.Percent > maxCherry).ToList();
        return new CakeView(total, slices, targets, heavy, [.. missing]);
    }

    public async Task AimAsync(CakeTargets targets, CancellationToken cancellationToken)
    {
        var stored = await settings.GetAsync(cancellationToken).ConfigureAwait(false);
        if (stored is null)
        {
            stored = new HouseholdSettings(baseCurrency.Value);
            settings.Add(stored);
        }

        stored.AimCake(targets);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <param name="layer">Null puts it back in the layer its type suggests.</param>
    public async Task PlaceAsync(Guid instrumentId, CakeLayer? layer, CancellationToken cancellationToken)
    {
        var instrument = await instruments.GetAsync(instrumentId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Instrument", instrumentId);
        instrument.PlaceInCake(layer);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
