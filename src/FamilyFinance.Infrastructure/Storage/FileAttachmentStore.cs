using FamilyFinance.Application.Abstractions;

namespace FamilyFinance.Infrastructure.Storage;

/// <summary>Attachments as plain files in one folder next to the database, so they are easy to back up and inspect.</summary>
internal sealed class FileAttachmentStore(string folder) : IAttachmentStore
{
    public async Task<string> AddAsync(string sourcePath, CancellationToken cancellationToken)
    {
        var key = $"{Guid.NewGuid():N}{Path.GetExtension(sourcePath).ToLowerInvariant()}";
        await CopyAsync(sourcePath, key, cancellationToken).ConfigureAwait(false);
        return key;
    }

    public async Task<bool> AddKeepingNameAsync(string sourcePath, CancellationToken cancellationToken)
    {
        var key = Path.GetFileName(sourcePath);
        if (Exists(key))
        {
            return false;
        }

        await CopyAsync(sourcePath, key, cancellationToken).ConfigureAwait(false);
        return true;
    }

    public Task SaveAsync(string key, Stream content, CancellationToken cancellationToken) => WriteAsync(content, key, cancellationToken);

    public bool Exists(string key) => File.Exists(FullPath(key));

    public string? PathOf(string key) => Exists(key) ? FullPath(key) : null;

    public void Delete(string key)
    {
        var path = FullPath(key);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private async Task CopyAsync(string sourcePath, string key, CancellationToken cancellationToken)
    {
        await using var source = File.OpenRead(sourcePath);
        await WriteAsync(source, key, cancellationToken).ConfigureAwait(false);
    }

    private async Task WriteAsync(Stream source, string key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        var target = FullPath(key);
        Directory.CreateDirectory(folder);
        var partial = target + ".part";
        await using (var destination = File.Create(partial))
        {
            await source.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
        }

        // Rename last so an interrupted copy never looks like a complete photo.
        File.Move(partial, target, overwrite: true);
    }

    /// <summary>Keys are file names only; anything with a path in it is rejected so a key cannot escape the folder.</summary>
    private string FullPath(string key)
    {
        // Both separators are checked explicitly: keys written on Windows may be read on Android or a Linux server.
        if (string.IsNullOrWhiteSpace(key) || key.IndexOfAny(['/', '\\', ':']) >= 0 || key is "." or ".." || key != Path.GetFileName(key))
        {
            throw new ArgumentException($"Invalid attachment key '{key}'.", nameof(key));
        }

        return Path.Combine(folder, key);
    }
}
