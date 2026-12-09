using FamilyFinance.Domain.Common;

namespace FamilyFinance.Domain.Investments;

/// <summary>
/// The layers of Стойне's „инвестиционна торта“: three bases — investment property, investment gold and broad index
/// ETFs — then a glaze of thematic ETFs, and cherries on top (single shares, crypto, commodities).
/// </summary>
public enum CakeLayer
{
    RealEstate,
    Gold,
    BroadIndex,
    Glaze,
    Cherry,
}

/// <summary>
/// The shares of the cake the household aims for, in percent of the invested wealth (they add up to 100), and the
/// most one cherry may weigh — Стойне keeps a single position to 5 %.
/// </summary>
public sealed record CakeTargets(decimal RealEstate, decimal Gold, decimal BroadIndex, decimal Glaze, decimal Cherry, decimal MaxCherryPosition = CakeTargets.DefaultMaxCherry)
{
    public const decimal DefaultMaxCherry = 5m;

    public decimal For(CakeLayer layer) => layer switch
    {
        CakeLayer.RealEstate => RealEstate,
        CakeLayer.Gold => Gold,
        CakeLayer.BroadIndex => BroadIndex,
        CakeLayer.Glaze => Glaze,
        _ => Cherry,
    };

    public static CakeTargets Checked(CakeTargets targets)
    {
        ArgumentNullException.ThrowIfNull(targets);
        decimal[] shares = [targets.RealEstate, targets.Gold, targets.BroadIndex, targets.Glaze, targets.Cherry];
        if (shares.Any(s => s < 0m) || targets.MaxCherryPosition is <= 0m or > 100m)
        {
            throw new DomainException("Дяловете са проценти между 0 и 100.");
        }

        return shares.Sum() == 100m ? targets : throw new DomainException($"Дяловете трябва да са общо 100 % (сега са {shares.Sum():0.#} %).");
    }
}
