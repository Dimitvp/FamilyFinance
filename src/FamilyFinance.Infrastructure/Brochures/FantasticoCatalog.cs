using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using FamilyFinance.Application.Brochures;

namespace FamilyFinance.Infrastructure.Brochures;

/// <summary>
/// Fantastico's brochures: the special offers page lists each one with its title, its days and its FlippingBook viewer.
/// The viewer's page carries short-lived CloudFront signatures (about 20 minutes); the one for the private files signs the
/// brochure's PDF ("common/downloads/publication.pdf"), so the PDF is fetched right after the viewer page.
/// The site is behind Cloudflare and may refuse the app; then the person pastes the brochure's link
/// (<see cref="FromLinkAsync"/>) and its title and days are taken from the viewer ("KW51 Брошура 17.12-06.01.2027 web").
/// </summary>
internal sealed partial class FantasticoCatalog(HttpClient http, TimeProvider time) : IBrochureCatalog
{
    public const string ListPage = "https://www.fantastico.bg/special-offers";

    private const string PdfPath = "common/downloads/publication.pdf";

    public BrochureChain Chain => BrochureChain.Fantastico;

    private const string ViewerAddress = "https://online.flippingbook.com/view/";

    public async Task<IReadOnlyList<Brochure>> ListAsync(CancellationToken cancellationToken)
    {
        try
        {
            var page = await HttpFiles.TextAsync(http, new Uri(ListPage), cancellationToken).ConfigureAwait(false);
            return Parse(page);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.Forbidden)
        {
            throw new HttpRequestException("fantastico.bg не пуска приложението, постави линка на брошурата ръчно", ex, ex.StatusCode);
        }
    }

    /// <summary>
    /// A link to the viewer ("online.flippingbook.com/view/678397984/") or to the brochure on the site
    /// ("fantastico.bg/special-offers/…?id=678397984").
    /// </summary>
    public async Task<Brochure?> FromLinkAsync(Uri link, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(link);
        if (LinkId(link) is not { } id)
        {
            return null;
        }

        var viewer = new Uri($"{ViewerAddress}{id}/");
        var page = await HttpFiles.TextAsync(http, viewer, cancellationToken).ConfigureAwait(false);
        var title = PageTitle().Match(page) is { Success: true } t ? Plain(t.Groups[1].Value) : $"Брошура {id}";
        var (from, to) = TitleDays(title, DateOnly.FromDateTime(time.GetLocalNow().DateTime));
        return new Brochure(BrochureChain.Fantastico, id, title, BrochureKinds.Fantastico(title) ?? BrochureKind.Weekly, from, to, viewer, viewer);
    }

    internal static string? LinkId(Uri link)
    {
        var host = link.Host;
        if (host.EndsWith("flippingbook.com", StringComparison.OrdinalIgnoreCase) && ViewerId().Match(link.AbsolutePath) is { Success: true } viewer)
        {
            return viewer.Groups[1].Value;
        }

        return host.EndsWith("fantastico.bg", StringComparison.OrdinalIgnoreCase) && QueryId().Match(link.Query) is { Success: true } query
            ? query.Groups[1].Value
            : null;
    }

    /// <summary>
    /// "KW51 Брошура 17.12-06.01.2027 web": from 17.12.2026 (the year before, as December comes after January) to 06.01.2027.
    /// A title without days is taken as valid for a week from today.
    /// </summary>
    internal static (DateOnly? From, DateOnly To) TitleDays(string title, DateOnly today)
    {
        if (TitleRange().Match(title) is not { Success: true } m)
        {
            return (null, today.AddDays(7));
        }

        int Number(int group) => int.Parse(m.Groups[group].Value, CultureInfo.InvariantCulture);
        var to = new DateOnly(Number(5), Number(4), Number(3));
        var fromMonth = Number(2);
        return (new DateOnly(fromMonth > to.Month ? to.Year - 1 : to.Year, fromMonth, Number(1)), to);
    }

    /// <summary>
    /// Each brochure starts at its viewer's address (data-url); its title and days follow before the next one. The days are
    /// "17.12.2026 - 06.01.2027 г.", or only the last one ("до 22.00 ч. на 10.03.2027 г."); one with none is left out.
    /// </summary>
    internal static IReadOnlyList<Brochure> Parse(string page)
    {
        var brochures = new List<Brochure>();
        var viewers = Viewer().Matches(page);
        for (var i = 0; i < viewers.Count; i++)
        {
            var viewer = viewers[i];
            var next = i + 1 < viewers.Count ? viewers[i + 1].Index : page.Length;
            var block = page[viewer.Index..next];
            var description = Description().Match(block);
            var days = Date().Matches(description.Success ? description.Groups[1].Value : string.Empty);
            if (days.Count == 0)
            {
                continue;
            }

            var title = Title().Match(block) is { Success: true } t ? Plain(t.Groups[1].Value) : string.Empty;
            var link = new Uri(viewer.Groups[1].Value);
            brochures.Add(new Brochure(
                BrochureChain.Fantastico,
                viewer.Groups[2].Value,
                title,
                BrochureKinds.Fantastico(title),
                days.Count > 1 ? Day(days[0].Value) : null,
                Day(days[^1].Value),
                link,
                link));
        }

        return brochures.DistinctBy(b => b.Id).ToList();
    }

    public async Task DownloadAsync(Brochure brochure, string file, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(brochure);
        var viewer = await HttpFiles.TextAsync(http, brochure.Document, cancellationToken).ConfigureAwait(false);
        await HttpFiles.SaveAsync(http, SignedPdf(viewer), file, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The private files' root with the signature whose path is that root.</summary>
    internal static Uri SignedPdf(string viewer)
    {
        var root = PrivateRoot().Match(viewer);
        var policies = Policies().Match(viewer);
        if (!root.Success || !policies.Success)
        {
            throw new InvalidDataException("The FlippingBook viewer no longer shows where its PDF is.");
        }

        try
        {
            var signed = JsonSerializer.Deserialize<List<SignedPath>>(policies.Groups[1].Value)?
                .FirstOrDefault(p => root.Groups[1].Value.EndsWith(p.PathPrefix, StringComparison.Ordinal))
                ?? throw new InvalidDataException("The FlippingBook viewer has no signature for its PDF.");
            return new Uri($"{root.Groups[1].Value}{PdfPath}?Policy={signed.Policy}&Signature={signed.Signature}&Key-Pair-Id={signed.KeyId}");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("The FlippingBook signatures could not be read.", ex);
        }
    }

    private static string Plain(string html) => WebUtility.HtmlDecode(Tags().Replace(html, string.Empty)).Trim();

    private static DateOnly Day(string text) => DateOnly.ParseExact(text, "dd.MM.yyyy", CultureInfo.InvariantCulture);

    /// <summary>A CloudFront signature as the viewer gives it; the path prefix has no scheme ("://host/…/").</summary>
    private sealed record SignedPath(string KeyId, string PathPrefix, string Policy, string Signature);

    [GeneratedRegex(@"data-url=""(https://online\.flippingbook\.com/view/(\d+)/?)""")]
    private static partial Regex Viewer();

    [GeneratedRegex(@"\d{2}\.\d{2}\.\d{4}")]
    private static partial Regex Date();

    [GeneratedRegex(@"class=""brochure-title""[^>]*>(.*?)</p>", RegexOptions.Singleline)]
    private static partial Regex Title();

    /// <summary>The days are only read here: the address of the brochure has a day in it too ("fantastiko-broshura17.12.2026").</summary>
    [GeneratedRegex(@"class=""brochure-description""[^>]*>(.*?)</div>", RegexOptions.Singleline)]
    private static partial Regex Description();

    [GeneratedRegex(@"/view/(\d+)")]
    private static partial Regex ViewerId();

    [GeneratedRegex(@"[?&]id=(\d+)")]
    private static partial Regex QueryId();

    [GeneratedRegex(@"<title>(.*?)</title>", RegexOptions.Singleline)]
    private static partial Regex PageTitle();

    [GeneratedRegex(@"(\d{2})\.(\d{2})\s*-\s*(\d{2})\.(\d{2})\.(\d{4})")]
    private static partial Regex TitleRange();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tags();

    [GeneratedRegex(@"PrivateContentRoot\s*:\s*'([^']+)'")]
    private static partial Regex PrivateRoot();

    [GeneratedRegex(@"initialPolicies\s*=\s*(\[.*?\]);", RegexOptions.Singleline)]
    private static partial Regex Policies();
}
