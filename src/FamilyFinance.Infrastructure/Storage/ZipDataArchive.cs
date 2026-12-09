using System.IO.Compression;
using System.Text.Json;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Storage;

/// <summary>Where the data lives on this device; the archive copies both and restores into both.</summary>
public sealed record ArchiveLocations(string DatabaseFile, string AttachmentsFolder)
{
    public string Folder => Path.GetDirectoryName(Path.GetFullPath(DatabaseFile))!;

    /// <summary>An archive chosen for restore, applied on the next start.</summary>
    public string PendingRestore => Path.Combine(Folder, "restore-pending.zip");

    /// <summary>Where the data replaced by a restore is kept, one folder per restore.</summary>
    public string ReplacedFolder => Path.Combine(Folder, "before-restore");
}

/// <summary>
/// The archive is a zip: <c>manifest.json</c>, <c>finance.db</c> (a consistent copy made with <c>VACUUM INTO</c>, so the
/// app can keep running; encrypted with the same key as the database) and <c>attachments/…</c>. Per-machine settings (keys, tokens) are not included.
/// </summary>
internal sealed class ZipDataArchive(FinanceDbContext db, ArchiveLocations locations, TimeProvider clock) : IDataArchive
{
    public async Task<ArchiveSummary> CreateAsync(Stream destination, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(destination);
        var snapshot = Path.Combine(Path.GetTempPath(), $"familyfinance-{Guid.NewGuid():N}.db");
        try
        {
            await db.Database.ExecuteSqlRawAsync("VACUUM INTO {0}", [snapshot], cancellationToken).ConfigureAwait(false);
            var attachments = Directory.Exists(locations.AttachmentsFolder)
                ? Directory.EnumerateFiles(locations.AttachmentsFolder, "*", SearchOption.AllDirectories).ToList()
                : [];
            var summary = new ArchiveSummary(clock.GetUtcNow(), new FileInfo(snapshot).Length, attachments.Count);

            using var zip = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true);
            await using (var manifest = zip.CreateEntry(ArchiveFormat.Manifest).Open())
            {
                await JsonSerializer.SerializeAsync(manifest, new ArchiveManifest(ArchiveFormat.Marker, ArchiveFormat.Version, summary.CreatedAt, summary.DatabaseBytes, summary.Attachments), cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            zip.CreateEntryFromFile(snapshot, ArchiveFormat.Database, CompressionLevel.Optimal);
            foreach (var file in attachments)
            {
                var relative = Path.GetRelativePath(locations.AttachmentsFolder, file).Replace('\\', '/');
                zip.CreateEntryFromFile(file, ArchiveFormat.AttachmentsPrefix + relative, CompressionLevel.NoCompression); // photos are compressed already
            }

            return summary;
        }
        finally
        {
            File.Delete(snapshot);
        }
    }

    public void CancelRestore() => File.Delete(locations.PendingRestore);

    public async Task<ArchiveSummary> StageRestoreAsync(Stream archive, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(archive);
        var temp = locations.PendingRestore + ".tmp";
        await using (var file = File.Create(temp))
        {
            await archive.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            ArchiveSummary summary;
            using (var zip = ZipFile.OpenRead(temp))
            {
                summary = ArchiveFormat.Validate(zip);
            }

            File.Move(temp, locations.PendingRestore, overwrite: true);
            return summary;
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }
}

/// <summary>Applies an archive chosen for restore. Runs at start, before anything opens the database.</summary>
public static class PendingRestore
{
    /// <summary>
    /// Replaces the database and the attachments with the archive's. The replaced data is moved to
    /// <see cref="ArchiveLocations.ReplacedFolder"/>, and put back if extracting fails. Returns null when there is nothing to restore.
    /// </summary>
    public static RestoreOutcome? Apply(ArchiveLocations locations, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(locations);
        if (!File.Exists(locations.PendingRestore))
        {
            return null;
        }

        var replaced = Path.Combine(locations.ReplacedFolder, now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture));
        var moved = new List<(string From, string To)>();
        try
        {
            using var zip = ZipFile.OpenRead(locations.PendingRestore);
            var summary = ArchiveFormat.Validate(zip);
            Directory.CreateDirectory(replaced);
            foreach (var file in new[] { locations.DatabaseFile, locations.DatabaseFile + "-wal", locations.DatabaseFile + "-shm" }.Where(File.Exists))
            {
                var to = Path.Combine(replaced, Path.GetFileName(file));
                File.Move(file, to);
                moved.Add((file, to));
            }

            if (Directory.Exists(locations.AttachmentsFolder))
            {
                var to = Path.Combine(replaced, "attachments");
                Directory.Move(locations.AttachmentsFolder, to);
                moved.Add((locations.AttachmentsFolder, to));
            }

            Extract(zip, locations);
            zip.Dispose();
            File.Delete(locations.PendingRestore);
            return new RestoreOutcome(summary, replaced);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            RollBack(locations, moved);
            File.Move(locations.PendingRestore, Path.Combine(locations.Folder, "restore-failed.zip"), overwrite: true);
            return new RestoreOutcome(null, replaced, ex.Message);
        }
    }

    private static void Extract(ZipArchive zip, ArchiveLocations locations)
    {
        var attachmentsRoot = Path.GetFullPath(locations.AttachmentsFolder) + Path.DirectorySeparatorChar;
        foreach (var entry in zip.Entries)
        {
            if (entry.FullName == ArchiveFormat.Database)
            {
                entry.ExtractToFile(locations.DatabaseFile);
            }
            else if (entry.FullName.StartsWith(ArchiveFormat.AttachmentsPrefix, StringComparison.Ordinal) && entry.Name.Length > 0)
            {
                var target = Path.GetFullPath(Path.Combine(locations.AttachmentsFolder, entry.FullName[ArchiveFormat.AttachmentsPrefix.Length..]));
                if (!target.StartsWith(attachmentsRoot, StringComparison.Ordinal))
                {
                    throw new InvalidDataException($"Файл извън папката с прикачени файлове: {entry.FullName}");
                }

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target);
            }
        }
    }

    private static void RollBack(ArchiveLocations locations, List<(string From, string To)> moved)
    {
        if (moved.Any(m => m.From == locations.DatabaseFile))
        {
            File.Delete(locations.DatabaseFile); // a partly extracted copy
        }

        if (moved.Any(m => m.From == locations.AttachmentsFolder) && Directory.Exists(locations.AttachmentsFolder))
        {
            Directory.Delete(locations.AttachmentsFolder, recursive: true);
        }

        foreach (var (from, to) in moved)
        {
            if (Directory.Exists(to))
            {
                Directory.Move(to, from);
            }
            else
            {
                File.Move(to, from);
            }
        }
    }
}

/// <summary>What happened to a pending restore: <see cref="Restored"/> is null when it failed and nothing changed.</summary>
public sealed record RestoreOutcome(ArchiveSummary? Restored, string ReplacedFolder, string? Error = null);

internal sealed record ArchiveManifest(string Format, int Version, DateTimeOffset CreatedAt, long DatabaseBytes, int Attachments);

internal static class ArchiveFormat
{
    public const string Marker = "FamilyFinance archive";
    public const int Version = 1;
    public const string Manifest = "manifest.json";
    public const string Database = "finance.db";
    public const string AttachmentsPrefix = "attachments/";

    /// <summary>Checks the manifest, that there is a database and that every entry stays inside the data folder.</summary>
    public static ArchiveSummary Validate(ZipArchive zip)
    {
        var manifestEntry = zip.GetEntry(Manifest) ?? throw new InvalidDataException("Това не е архив на приложението (няма manifest.json).");
        ArchiveManifest? manifest;
        using (var stream = manifestEntry.Open())
        {
            try
            {
                manifest = JsonSerializer.Deserialize<ArchiveManifest>(stream);
            }
            catch (JsonException)
            {
                manifest = null;
            }
        }

        if (manifest is null || manifest.Format != Marker)
        {
            throw new InvalidDataException("Това не е архив на приложението.");
        }

        if (manifest.Version > Version)
        {
            throw new InvalidDataException("Архивът е от по-нова версия на приложението — обнови приложението и опитай пак.");
        }

        // The database is encrypted with the key of the computer it came from, so only its size can be checked here;
        // the key is checked when it is opened (and asked for, when it is another computer's).
        var database = zip.GetEntry(Database) ?? throw new InvalidDataException("В архива няма база данни.");
        if (database.Length == 0)
        {
            throw new InvalidDataException("Базата данни в архива е повредена.");
        }

        foreach (var name in zip.Entries.Select(e => e.FullName))
        {
            var allowed = name is Manifest or Database
                || (name.StartsWith(AttachmentsPrefix, StringComparison.Ordinal) && !name.Split('/').Contains("..") && !name.Contains('\\', StringComparison.Ordinal) && !name.Contains(':', StringComparison.Ordinal));
            if (!allowed)
            {
                throw new InvalidDataException($"Непознат файл в архива: {name}");
            }
        }

        return new ArchiveSummary(manifest.CreatedAt, manifest.DatabaseBytes, manifest.Attachments);
    }
}
