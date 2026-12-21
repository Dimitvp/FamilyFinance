namespace FamilyFinance.Application.Brochures;

/// <summary>Where one chain publishes its brochures.</summary>
public interface IBrochureCatalog
{
    BrochureChain Chain { get; }

    /// <summary>The brochures on the chain's site now, including next week's when it is already out.</summary>
    Task<IReadOnlyList<Brochure>> ListAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The brochure behind a link the person pasted, when the link is to one of this chain's brochures; otherwise null.
    /// For a chain whose site does not let the app read its list (Fantastico).
    /// </summary>
    Task<Brochure?> FromLinkAsync(Uri link, CancellationToken cancellationToken);

    /// <summary>Saves the brochure's PDF to <paramref name="file"/>.</summary>
    Task DownloadAsync(Brochure brochure, string file, CancellationToken cancellationToken);
}

/// <summary>Reads where each text stands on the pages of a PDF.</summary>
public interface IPdfPageReader
{
    IReadOnlyList<PageText> Read(string file);
}

/// <summary>The brochures already read, so that none is downloaded and read twice.</summary>
public interface IBrochureReadings
{
    Task<IReadOnlyList<BrochureReading>> ListAsync(CancellationToken cancellationToken);

    Task SaveAsync(BrochureReading reading, CancellationToken cancellationToken);

    /// <summary>Forgets the readings of brochures that ended before <paramref name="day"/>.</summary>
    Task RemoveEndedBeforeAsync(DateOnly day, CancellationToken cancellationToken);
}
