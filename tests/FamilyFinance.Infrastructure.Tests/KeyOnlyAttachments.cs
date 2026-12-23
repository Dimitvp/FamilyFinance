using FamilyFinance.Application.Abstractions;

namespace FamilyFinance.Infrastructure.Tests;

/// <summary>Stores nothing; the key is made from the file name so the test can see which photo was kept.</summary>
internal sealed class KeyOnlyAttachments : IAttachmentStore
{
    public Task<string> AddAsync(string sourcePath, CancellationToken cancellationToken) =>
        Task.FromResult("key-" + Path.GetFileName(sourcePath));

    public Task<bool> AddKeepingNameAsync(string sourcePath, CancellationToken cancellationToken) => Task.FromResult(true);

    public Task SaveAsync(string key, Stream content, CancellationToken cancellationToken) => Task.CompletedTask;

    public bool Exists(string key) => true;

    public string? PathOf(string key) => null;

    public void Delete(string key)
    {
    }
}
