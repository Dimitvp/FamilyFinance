using FamilyFinance.Application.Abstractions;

namespace FamilyFinance.Infrastructure.Storage;

/// <summary>
/// A trial copy of the app (the test edition) has no sync, so a photo it lacks cannot come from the server. It is shown
/// from the real app's folder instead, which is only ever read: everything written or deleted stays in the trial's own store.
/// </summary>
internal sealed class ReadOnlyFallbackAttachmentStore(IAttachmentStore own, IAttachmentStore readOnly) : IAttachmentStore
{
    public Task<string> AddAsync(string sourcePath, CancellationToken cancellationToken) => own.AddAsync(sourcePath, cancellationToken);

    public Task<bool> AddKeepingNameAsync(string sourcePath, CancellationToken cancellationToken) => own.AddKeepingNameAsync(sourcePath, cancellationToken);

    public Task SaveAsync(string key, Stream content, CancellationToken cancellationToken) => own.SaveAsync(key, content, cancellationToken);

    public bool Exists(string key) => own.Exists(key) || readOnly.Exists(key);

    public string? PathOf(string key) => own.PathOf(key) ?? readOnly.PathOf(key);

    public void Delete(string key) => own.Delete(key);
}
