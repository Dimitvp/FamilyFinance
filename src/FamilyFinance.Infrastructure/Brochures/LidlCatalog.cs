using System.Text.RegularExpressions;
using FamilyFinance.Application.Brochures;

namespace FamilyFinance.Infrastructure.Brochures;

/// <summary>
/// Lidl's brochures: the brochure page links each one as "/l/bg/broshura/&lt;id&gt;/ar/0" (the weekly one has the days in its
/// id, "21-12-27-12"); the leaflet service tells what each is.
/// </summary>
internal sealed partial class LidlCatalog(HttpClient http, SchwarzLeaflets leaflets) : IBrochureCatalog
{
    public const string ListPage = "https://www.lidl.bg/c/broshura/s10020060";

    public BrochureChain Chain => BrochureChain.Lidl;

    public async Task<IReadOnlyList<Brochure>> ListAsync(CancellationToken cancellationToken)
    {
        var page = await HttpFiles.TextAsync(http, new Uri(ListPage), cancellationToken).ConfigureAwait(false);
        var brochures = new List<Brochure>();
        foreach (var id in Link().Matches(page).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal))
        {
            var flyer = await leaflets.GetAsync(id, region: null, cancellationToken).ConfigureAwait(false);
            brochures.Add(new Brochure(Chain, id, flyer.Title, BrochureKinds.Lidl(flyer.Title), flyer.ValidFrom, flyer.ValidTo, flyer.Pdf, flyer.Link));
        }

        return brochures;
    }

    /// <summary>The app reads the chain's list itself, so no links are pasted for it.</summary>
    public Task<Brochure?> FromLinkAsync(Uri link, CancellationToken cancellationToken) => Task.FromResult<Brochure?>(null);

    public Task DownloadAsync(Brochure brochure, string file, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(brochure);
        return HttpFiles.SaveAsync(http, brochure.Document, file, cancellationToken);
    }

    [GeneratedRegex(@"/l/bg/broshura/([^/""'?#]+)/(?:ar|view)/")]
    private static partial Regex Link();
}
