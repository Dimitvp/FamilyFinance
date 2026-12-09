using System.Text;
using FamilyFinance.Application.ShopPrices;

namespace FamilyFinance.Infrastructure.ShopPrices;

/// <summary>
/// A day's offers for one settlement, kept next to the KZP archive they were read from. Reading the archive means going
/// through ~60 chain files for the whole country (4–6 s on a phone); this file holds only the settlement's offers and
/// reads back in a fraction of that, so the first „Пазаруване“ after a start does not read the archive again.
/// </summary>
internal static class ShopOfferCache
{
    private const string Magic = "FFKZP";
    private const int Version = 1;

    /// <summary>"…/2026-11-26.zip" and "68134" → "…/2026-11-26.68134.offers".</summary>
    public static string PathFor(string archive, string settlement) =>
        Path.ChangeExtension(archive, null) + "." + settlement + ".offers";

    /// <summary>The offers, or null when there is no cache, it is older than the archive, or it cannot be read.</summary>
    public static IReadOnlyList<ShopOffer>? TryRead(string path, string archive)
    {
        if (!File.Exists(path) || File.GetLastWriteTimeUtc(path) < File.GetLastWriteTimeUtc(archive))
        {
            return null;
        }

        try
        {
            using var reader = new BinaryReader(File.OpenRead(path), Encoding.UTF8);
            if (reader.ReadString() != Magic || reader.ReadInt32() != Version)
            {
                return null;
            }

            var places = new string[reader.ReadInt32()];
            for (var i = 0; i < places.Length; i++)
            {
                places[i] = reader.ReadString();
            }

            var offers = new ShopOffer[reader.ReadInt32()];
            for (var i = 0; i < offers.Length; i++)
            {
                var chain = places[reader.ReadInt32()];
                var store = places[reader.ReadInt32()];
                var name = reader.ReadString();
                var category = reader.ReadInt32();
                var retail = reader.ReadDecimal();
                decimal? promo = reader.ReadBoolean() ? reader.ReadDecimal() : null;
                offers[i] = new ShopOffer(chain, store, name, category, retail, promo);
            }

            return offers;
        }
        catch (Exception ex) when (ex is EndOfStreamException or IOException or IndexOutOfRangeException or FormatException)
        {
            return null; // a half-written or damaged cache: the archive is read again
        }
    }

    /// <summary>Writes the offers; chains and stores, repeated on every line, are written once and referred to by number.</summary>
    public static void Write(string path, IReadOnlyList<ShopOffer> offers)
    {
        ArgumentNullException.ThrowIfNull(offers);
        var places = new Dictionary<string, int>(StringComparer.Ordinal);
        int Place(string text) => places.TryGetValue(text, out var index) ? index : places[text] = places.Count;
        var lines = offers.Select(o => (Chain: Place(o.Chain), Store: Place(o.Store), Offer: o)).ToList();

        var partial = path + ".part";
        using (var writer = new BinaryWriter(File.Create(partial), Encoding.UTF8))
        {
            writer.Write(Magic);
            writer.Write(Version);
            writer.Write(places.Count);
            foreach (var text in places.OrderBy(p => p.Value).Select(p => p.Key))
            {
                writer.Write(text);
            }

            writer.Write(lines.Count);
            foreach (var (chain, store, offer) in lines)
            {
                writer.Write(chain);
                writer.Write(store);
                writer.Write(offer.Name);
                writer.Write(offer.Category);
                writer.Write(offer.RetailPrice);
                writer.Write(offer.PromoPrice is not null);
                if (offer.PromoPrice is { } promo)
                {
                    writer.Write(promo);
                }
            }
        }

        File.Move(partial, path, overwrite: true);
    }
}
