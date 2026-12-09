namespace FamilyFinance.Application.Abstractions;

/// <summary>
/// A full copy of the family's data in one file: the database and the attached files (receipt photos). Used to move
/// to another computer or to go back to an earlier state.
/// </summary>
public interface IDataArchive
{
    /// <summary>Writes the archive (a zip) to <paramref name="destination"/>; the app keeps running meanwhile.</summary>
    Task<ArchiveSummary> CreateAsync(Stream destination, CancellationToken cancellationToken);

    /// <summary>
    /// Checks the archive and keeps it to be restored on the next start, before the database is opened.
    /// Throws <see cref="InvalidDataException"/> when it isn't an archive of this app.
    /// </summary>
    Task<ArchiveSummary> StageRestoreAsync(Stream archive, CancellationToken cancellationToken);

    /// <summary>Drops an archive kept for restore, so the next start opens the current data.</summary>
    void CancelRestore();
}

/// <summary>When the archive was made and how much it holds.</summary>
public sealed record ArchiveSummary(DateTimeOffset CreatedAt, long DatabaseBytes, int Attachments);
