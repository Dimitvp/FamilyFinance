namespace FamilyFinance.Application.Brochures;

/// <summary>The offers of the grocery brochures that are valid now or start soon.</summary>
public interface IBrochureService
{
    /// <summary>What was read before, without going online.</summary>
    Task<IReadOnlyList<BrochureReading>> CurrentAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Reads the brochures of <paramref name="chains"/> that came out since the last time and forgets the ones that ended.
    /// </summary>
    Task<BrochureRefresh> RefreshAsync(IReadOnlySet<BrochureChain> chains, CancellationToken cancellationToken);

    /// <summary>
    /// Reads the brochure behind a link the person pasted (Fantastico's site does not let the app read its list).
    /// </summary>
    /// <exception cref="InvalidDataException">The link is not to a brochure the app can read.</exception>
    Task<BrochureRefresh> ReadLinkAsync(string link, CancellationToken cancellationToken);
}

/// <summary>
/// The brochures read, and for each chain that could not be reached, why. One chain failing does not stop the others.
/// </summary>
public sealed record BrochureRefresh(IReadOnlyList<BrochureReading> Readings, IReadOnlyList<string> Problems);

/// <summary>
/// Goes through each chain's brochures, takes the grocery ones (<see cref="BrochureKinds"/>) that have not ended, and reads
/// each only once: the PDF is downloaded to a temporary file, its offers are found by where the texts stand
/// (<see cref="OfferLayout"/>) and kept, and the PDF is deleted.
/// </summary>
public sealed class BrochureService(
    IEnumerable<IBrochureCatalog> catalogs, IPdfPageReader pages, IBrochureReadings readings, TimeProvider time) : IBrochureService
{
    public async Task<IReadOnlyList<BrochureReading>> CurrentAsync(CancellationToken cancellationToken)
    {
        var today = Today();
        return (await readings.ListAsync(cancellationToken).ConfigureAwait(false))
            .Where(r => r.Brochure.ValidTo >= today)
            .ToList();
    }

    public async Task<BrochureRefresh> RefreshAsync(IReadOnlySet<BrochureChain> chains, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(chains);
        var today = Today();
        await readings.RemoveEndedBeforeAsync(today, cancellationToken).ConfigureAwait(false);
        var read = (await readings.ListAsync(cancellationToken).ConfigureAwait(false)).Select(r => Key(r.Brochure)).ToHashSet();
        var problems = new List<string>();
        foreach (var catalog in catalogs.Where(c => chains.Contains(c.Chain)))
        {
            try
            {
                var brochures = await catalog.ListAsync(cancellationToken).ConfigureAwait(false);
                foreach (var brochure in brochures.Where(b => b.Kind is not null && b.ValidTo >= today && !read.Contains(Key(b))))
                {
                    await readings.SaveAsync(await ReadAsync(catalog, brochure, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (IsChainProblem(ex) && !cancellationToken.IsCancellationRequested)
            {
                problems.Add($"{catalog.Chain}: {ex.Message}");
            }
        }

        return new BrochureRefresh(await CurrentAsync(cancellationToken).ConfigureAwait(false), problems);
    }

    public async Task<BrochureRefresh> ReadLinkAsync(string link, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(link?.Trim(), UriKind.Absolute, out var address))
        {
            throw new InvalidDataException("Това не е линк.");
        }

        foreach (var catalog in catalogs)
        {
            if (await catalog.FromLinkAsync(address, cancellationToken).ConfigureAwait(false) is { } brochure)
            {
                await readings.SaveAsync(await ReadAsync(catalog, brochure, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
                return new BrochureRefresh(await CurrentAsync(cancellationToken).ConfigureAwait(false), []);
            }
        }

        throw new InvalidDataException("Линкът не е към брошура на Фантастико.");
    }

    private async Task<BrochureReading> ReadAsync(IBrochureCatalog catalog, Brochure brochure, CancellationToken cancellationToken)
    {
        var file = Path.Combine(Path.GetTempPath(), $"brochure-{Guid.NewGuid():N}.pdf");
        try
        {
            await catalog.DownloadAsync(brochure, file, cancellationToken).ConfigureAwait(false);
            var offers = pages.Read(file).SelectMany(OfferLayout.Read).ToList();
            return new BrochureReading(brochure, offers, time.GetUtcNow());
        }
        finally
        {
            File.Delete(file);
        }
    }

    /// <summary>The site is down or slow, or changed so that its list or PDF can no longer be read.</summary>
    private static bool IsChainProblem(Exception ex) =>
        ex is HttpRequestException or IOException or InvalidDataException or TaskCanceledException;

    /// <summary>A brochure is the same one when the chain, its id and its first day are.</summary>
    private static (BrochureChain, string, DateOnly?) Key(Brochure brochure) => (brochure.Chain, brochure.Id, brochure.ValidFrom);

    private DateOnly Today() => DateOnly.FromDateTime(time.GetLocalNow().DateTime);
}
