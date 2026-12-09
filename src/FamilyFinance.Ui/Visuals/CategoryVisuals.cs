using Material.Icons;

namespace FamilyFinance.Ui.Visuals;

/// <summary>Icon and colour of a category badge.</summary>
public sealed record CategoryVisual(MaterialIconKind Icon, string Color);

/// <summary>
/// Picks a Material icon and a colour for a category by its name, so imported categories look right without setup.
/// Colours come from a palette that stays distinguishable with red–green colour blindness (Okabe–Ito based).
/// </summary>
public static class CategoryVisuals
{
    /// <summary>Okabe–Ito plus lighter/darker variants: safe for deuteranopia, ordered for maximum contrast between neighbours.</summary>
    public static readonly IReadOnlyList<string> Palette =
    [
        "#E69F00", "#56B4E9", "#F0E442", "#0072B2", "#D55E00", "#CC79A7", "#9AD0F3", "#B8860B",
        "#7F7FD5", "#F5C26B", "#3B5BA9", "#E8A0C8", "#A6761D", "#80B1D3", "#FFD92F", "#8C6BB1",
    ];

    private static readonly (string[] Keywords, MaterialIconKind Icon, string Color)[] Rules =
    [
        (["готово", "ресторант", "кафе", "coffee"], MaterialIconKind.Silverware, "#E69F00"),
        (["food", "храна", "хранителни"], MaterialIconKind.FoodForkDrink, "#F5A623"),
        (["bills", "сметки", "битови"], MaterialIconKind.ReceiptText, "#56B4E9"),
        (["ток", "electric"], MaterialIconKind.LightningBolt, "#F0E442"),
        (["вода", "water"], MaterialIconKind.Water, "#56B4E9"),
        (["парно", "heating"], MaterialIconKind.Radiator, "#D55E00"),
        (["телефон", "phone", "mobile"], MaterialIconKind.Cellphone, "#7F7FD5"),
        (["нетtv", "тв", "netflix", "нетфликс", "tv"], MaterialIconKind.Television, "#CC79A7"),
        (["миене", "wash"], MaterialIconKind.CarWash, "#80B1D3"),
        (["гуми", "tire"], MaterialIconKind.CarTireAlert, "#A6761D"),
        (["fuel", "гориво", "бензин"], MaterialIconKind.GasStation, "#D55E00"),
        (["car", "кола", "каско", "гтп", "винетка", "гражданска"], MaterialIconKind.Car, "#0072B2"),
        (["kid", "дете", "детск", "деца", "children"], MaterialIconKind.BabyFaceOutline, "#F5C26B"),
        (["pets", "куче", "котка", "dog", "cat", "каишка", "кайшка"], MaterialIconKind.Paw, "#B8860B"),
        (["health", "здраве", "аптека", "лекар"], MaterialIconKind.HeartPulse, "#E8A0C8"),
        (["плуване", "swim"], MaterialIconKind.Swim, "#56B4E9"),
        (["sport", "спорт", "футбол"], MaterialIconKind.Soccer, "#3B5BA9"),
        (["apparel", "дрехи", "обувки"], MaterialIconKind.Hanger, "#CC79A7"),
        (["gift", "подар"], MaterialIconKind.Gift, "#D55E00"),
        (["social", "приятели"], MaterialIconKind.AccountGroup, "#8C6BB1"),
        (["culture", "култура", "театър", "кино"], MaterialIconKind.Theater, "#7F7FD5"),
        (["books", "книги", "audible"], MaterialIconKind.BookOpenVariant, "#A6761D"),
        (["beer", "бира"], MaterialIconKind.GlassMugVariant, "#F0E442"),
        (["alcohol", "алкохол", "вино"], MaterialIconKind.GlassWine, "#CC79A7"),
        (["vacation", "почивка", "ваканция"], MaterialIconKind.Airplane, "#56B4E9"),
        (["household", "дом", "градина"], MaterialIconKind.HomeOutline, "#80B1D3"),
        (["insurance", "застрах"], MaterialIconKind.ShieldCheck, "#0072B2"),
        (["bank", "банк", "такса"], MaterialIconKind.Bank, "#9AD0F3"),
        (["transport", "градски"], MaterialIconKind.Bus, "#3B5BA9"),
        (["education", "училище", "курс", "claude", "curiosity"], MaterialIconKind.School, "#7F7FD5"),
        (["microsoft", "мицрософт", "хостинг", "софтуер", "software", "абонамент", "subscription"], MaterialIconKind.Cog, "#9AD0F3"),
        (["данъ", "tax"], MaterialIconKind.FileDocumentOutline, "#B8860B"),
        (["salary", "заплата"], MaterialIconKind.Cash, "#56B4E9"),
        (["bonus", "бонус"], MaterialIconKind.Star, "#F0E442"),
        (["interest", "лихв"], MaterialIconKind.PercentOutline, "#9AD0F3"),
        (["petty cash", "allowance", "джобни"], MaterialIconKind.CashMultiple, "#80B1D3"),
    ];

    public static CategoryVisual ForTransfer { get; } = new(MaterialIconKind.SwapHorizontal, "#8A94A3");

    public static CategoryVisual ForAdjustment { get; } = new(MaterialIconKind.Tune, "#8A94A3");

    /// <summary>The user's chosen icon and colour where set, otherwise picked from the name.</summary>
    public static CategoryVisual For(string? icon, string? color, string? name)
    {
        var auto = Resolve(name);
        return new CategoryVisual(
            Enum.TryParse<MaterialIconKind>(icon, ignoreCase: false, out var kind) && !int.TryParse(icon, out _) ? kind : auto.Icon,
            color ?? auto.Color);
    }

    public static CategoryVisual Resolve(string? name)
    {
        if (!string.IsNullOrWhiteSpace(name))
        {
            foreach (var (keywords, icon, color) in Rules)
            {
                if (keywords.Any(k => name.Contains(k, StringComparison.OrdinalIgnoreCase)))
                {
                    return new CategoryVisual(icon, color);
                }
            }
        }

        return new CategoryVisual(MaterialIconKind.DotsHorizontal, "#8A94A3");
    }

    /// <summary>Colour for the n-th slice of a chart, so neighbouring slices always differ.</summary>
    public static string SliceColor(int index) => Palette[index % Palette.Count];
}
