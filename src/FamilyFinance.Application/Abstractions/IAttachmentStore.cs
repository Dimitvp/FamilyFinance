namespace FamilyFinance.Application.Abstractions;

/// <summary>
/// Keeps attached files (receipt photos, documents) outside the database. A key is the stored file's name;
/// the database only holds keys, so the files can later move to a server without touching the records.
/// </summary>
public interface IAttachmentStore
{
    /// <summary>Copies a file into the store and returns its new key.</summary>
    Task<string> AddAsync(string sourcePath, CancellationToken cancellationToken);

    /// <summary>
    /// Copies a file into the store under its own file name, so records that already name it (receipt photos
    /// exported from Money Manager) find it. Returns false when the store already has that file.
    /// </summary>
    Task<bool> AddKeepingNameAsync(string sourcePath, CancellationToken cancellationToken);

    /// <summary>Writes a file under a key it already has (a photo brought from another device of the family).</summary>
    Task SaveAsync(string key, Stream content, CancellationToken cancellationToken);

    bool Exists(string key);

    /// <summary>Local path for opening or previewing the file; null when the file is missing.</summary>
    string? PathOf(string key);

    void Delete(string key);
}
