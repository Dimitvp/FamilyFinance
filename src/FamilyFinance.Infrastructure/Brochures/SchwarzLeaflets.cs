using System.Globalization;
using System.Text.Json;

namespace FamilyFinance.Infrastructure.Brochures;

/// <summary>One brochure as the Schwarz leaflet service describes it (Lidl and Kaufland both publish through it).</summary>
internal sealed record SchwarzFlyer(string Title, DateOnly ValidFrom, DateOnly ValidTo, Uri Pdf, Uri Link, string FirstPage);

/// <summary>
/// Reads "endpoints.leaflets.schwarz/v4/flyer?flyer_identifier=…", the description of a Lidl or Kaufland brochure: its
/// title, the days its offers are valid, where its PDF is and what its first page shows.
/// </summary>
internal sealed class SchwarzLeaflets(HttpClient http)
{
    private const string Endpoint = "https://endpoints.leaflets.schwarz/v4/flyer";

    /// <param name="id">"21-12-27-12" for Lidl, "BG_bg_KDZ_1000_BG52-LFT" for Kaufland.</param>
    /// <param name="region">Kaufland's leaflets are per region ("1000" is the whole country); Lidl's are not.</param>
    public async Task<SchwarzFlyer> GetAsync(string id, string? region, CancellationToken cancellationToken)
    {
        var url = $"{Endpoint}?flyer_identifier={Uri.EscapeDataString(id)}"
            + (region is null ? string.Empty : $"&region_id={region}&region_code={region}");
        var json = await HttpFiles.TextAsync(http, new Uri(url), cancellationToken).ConfigureAwait(false);
        try
        {
            using var document = JsonDocument.Parse(json);
            var flyer = document.RootElement.GetProperty("flyer");
            var pages = flyer.TryGetProperty("pages", out var list) && list.GetArrayLength() > 0 ? list[0] : default;
            return new SchwarzFlyer(
                Text(flyer, "title"),
                Day(flyer, "offerStartDate", "startDate"),
                Day(flyer, "offerEndDate", "endDate"),
                new Uri(Text(flyer, "pdfUrl")),
                new Uri(Text(flyer, "flyerUrlAbsolute")),
                pages.ValueKind == JsonValueKind.Object ? Text(pages, "altText") + " " + Text(pages, "keyWords") : string.Empty);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or UriFormatException)
        {
            throw new InvalidDataException($"The leaflet {id} could not be read: {ex.Message}", ex);
        }
    }

    private static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

    /// <summary>"2026-12-21"; when the offers have no days of their own, the brochure's.</summary>
    private static DateOnly Day(JsonElement element, string name, string fallback)
    {
        var text = Text(element, name) is { Length: > 0 } own ? own : Text(element, fallback);
        return DateOnly.ParseExact(text[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}
