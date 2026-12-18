namespace FamilyFinance.Ui.Services;

/// <summary>
/// Keeps a trial's data folder a copy of the real one: what changed in the real folder is copied over, and what the
/// trial added or changed is put back as it is in the real folder. Backups, the shops' price archives and the
/// trial's own log are left out. The real folder is only read.
/// </summary>
public static class TrialDataCopy
{
    private static readonly string[] SkippedFolders = ["backups", "shop-prices"];
    private static readonly string[] SkippedFiles = ["app.log"];

    public static void Refresh(string realFolder, string trialFolder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(realFolder);
        ArgumentException.ThrowIfNullOrWhiteSpace(trialFolder);

        Directory.CreateDirectory(trialFolder);
        if (Directory.Exists(realFolder))
        {
            Mirror(new DirectoryInfo(realFolder), new DirectoryInfo(trialFolder), isTop: true);
        }
    }

    private static void Mirror(DirectoryInfo source, DirectoryInfo target, bool isTop)
    {
        bool IsCopied(FileSystemInfo entry) => !isTop || !IsSkipped(entry);

        target.Create();
        var sourceFiles = source.GetFiles().Where(IsCopied).ToDictionary(f => f.Name, StringComparer.OrdinalIgnoreCase);
        var sourceFolders = source.GetDirectories().Where(IsCopied).ToDictionary(d => d.Name, StringComparer.OrdinalIgnoreCase);

        foreach (var file in target.GetFiles().Where(f => IsCopied(f) && !sourceFiles.ContainsKey(f.Name)))
        {
            file.Delete();
        }

        foreach (var folder in target.GetDirectories().Where(d => IsCopied(d) && !sourceFolders.ContainsKey(d.Name)))
        {
            folder.Delete(recursive: true);
        }

        foreach (var file in sourceFiles.Values)
        {
            var copy = new FileInfo(Path.Combine(target.FullName, file.Name));
            if (!IsSame(file, copy))
            {
                file.CopyTo(copy.FullName, overwrite: true);
                copy.LastWriteTimeUtc = file.LastWriteTimeUtc;
            }
        }

        foreach (var folder in sourceFolders.Values)
        {
            Mirror(folder, new DirectoryInfo(Path.Combine(target.FullName, folder.Name)), isTop: false);
        }
    }

    /// <summary>The same size and time: photos, the largest part, are not copied again on every start.</summary>
    private static bool IsSame(FileInfo source, FileInfo copy) =>
        copy.Exists && copy.Length == source.Length && copy.LastWriteTimeUtc == source.LastWriteTimeUtc;

    private static bool IsSkipped(FileSystemInfo entry) =>
        (entry is DirectoryInfo ? SkippedFolders : SkippedFiles).Contains(entry.Name, StringComparer.OrdinalIgnoreCase);
}
