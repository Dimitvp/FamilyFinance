namespace FamilyFinance.Ui.Services;

/// <summary>
/// A file picked on Android has no path, only content to read (a content:// address), so it is copied to a temporary
/// file under its own name — the attachment store then keeps its own copy. Without this a picked PDF or photo was
/// dropped without a word. Copies older than a day are cleared on the next pick.
/// </summary>
public static class PickedCopies
{
    private static readonly TimeSpan KeepFor = TimeSpan.FromDays(1);

    /// <param name="name">The file's name as the picker gives it; its extension tells a PDF from a photo.</param>
    /// <param name="open">Opens the picked content.</param>
    /// <param name="folder">Where the copies go; the app's temporary folder unless a test says otherwise.</param>
    public static async Task<string> SaveAsync(string name, Func<Task<Stream>> open, string? folder = null)
    {
        ArgumentNullException.ThrowIfNull(open);
        var dir = folder ?? Path.Combine(Path.GetTempPath(), "picked");
        Directory.CreateDirectory(dir);
        ClearOld(dir);

        // Its own folder per pick: two files with the same name never overwrite each other.
        var target = Path.Combine(Directory.CreateDirectory(Path.Combine(dir, Guid.NewGuid().ToString("N"))).FullName, SafeName(name));
        await using var source = await open();
        await using var copy = File.Create(target);
        await source.CopyToAsync(copy);
        return target;
    }

    /// <summary>The name without characters a file system refuses; a nameless file gets a plain one.</summary>
    public static string SafeName(string? name)
    {
        var clean = string.Concat((name ?? string.Empty).Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
        return clean.Length == 0 ? "файл" : clean;
    }

    private static void ClearOld(string dir)
    {
        foreach (var old in new DirectoryInfo(dir).EnumerateDirectories().Where(d => DateTime.UtcNow - d.CreationTimeUtc > KeepFor))
        {
            try
            {
                old.Delete(recursive: true);
            }
            catch (IOException)
            {
                // Still open somewhere: next time.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
