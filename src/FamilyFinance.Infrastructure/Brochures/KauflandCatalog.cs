using System.Text.RegularExpressions;
using FamilyFinance.Application.Brochures;

namespace FamilyFinance.Infrastructure.Brochures;

/// <summary>
/// Kaufland's brochures: the brochure page links each one as "leaflets.kaufland.com/bg-BG/&lt;id&gt;/"; the leaflet service
/// (for the whole country, region 1000) tells its days and its first page, which tells „Кошница с грижа“ apart.
/// </summary>
internal sealed partial class KauflandCatalog(HttpClient http, SchwarzLeaflets leaflets) : IBrochureCatalog
{
    public const string ListPage = "https://www.kaufland.bg/broshuri.html";

    private const string WholeCountry = "1000";

    public BrochureChain Chain => BrochureChain.Kaufland;

    public async Task<IReadOnlyList<Brochure>> ListAsync(CancellationToken cancellationToken)
    {
        var page = await HttpFiles.TextAsync(http, new Uri(ListPage), cancellationToken).ConfigureAwait(false);
        var brochures = new List<Brochure>();
        foreach (var id in Link().Matches(page).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal))
        {
            var flyer = await leaflets.GetAsync(id, WholeCountry, cancellationToken).ConfigureAwait(false);
            brochures.Add(new Brochure(Chain, id, flyer.Title, BrochureKinds.Kaufland(id, flyer.FirstPage), flyer.ValidFrom, flyer.ValidTo, flyer.Pdf, flyer.Link));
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

    [GeneratedRegex(@"leaflets\.kaufland\.com/bg-BG/([^/""'?#]+)/")]
    private static partial Regex Link();
}
