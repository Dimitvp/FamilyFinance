using FamilyFinance.Application.Assets;
using PriceTicker.Core.Bullion;

namespace FamilyFinance.Infrastructure.Prices;

/// <summary>Dealers' product pages read with PriceTicker's page readers (the same ones the desktop widget uses).</summary>
internal sealed class PriceTickerBullionPrices(IProductPageQuotes pages) : IBullionPrices
{
    public string? DealerOf(string page) =>
        Uri.TryCreate(page, UriKind.Absolute, out var uri) ? pages.DealerOf(uri) : null;

    public async Task<IReadOnlyList<DealerPrice>> PricesAsync(IEnumerable<string> pagesToRead, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pagesToRead);
        var distinct = pagesToRead.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return await Task.WhenAll(distinct.Select(p => ReadAsync(p, cancellationToken))).ConfigureAwait(false);
    }

    private async Task<DealerPrice> ReadAsync(string page, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(page, UriKind.Absolute, out var uri))
        {
            return new DealerPrice(page, page, null, null, null, "невалиден адрес");
        }

        return await pages.GetQuoteAsync(uri, cancellationToken).ConfigureAwait(false) switch
        {
            BullionQuoteAvailable { Quote: var q } => new DealerPrice(page, q.Dealer, q.BuyPrice, q.BuybackPrice, q.AsOf, null),
            BullionQuoteUnavailable u => new DealerPrice(page, u.Dealer, null, null, null, Explain(u.Reason)),
            var r => new DealerPrice(page, r.Dealer, null, null, null, "неизвестен отговор"),
        };
    }

    private static string Explain(string reason) => reason switch
    {
        "Unsupported dealer." => "този сайт не се чете (само igold и Tavex)",
        "Prices not found on page." => "няма цени на страницата — сайтът може да се е променил",
        "Prices look wrong." => "прочетените цени изглеждат грешни",
        "Network error." => "няма връзка",
        "Timed out." => "сайтът не отговори навреме",
        _ => reason,
    };
}
