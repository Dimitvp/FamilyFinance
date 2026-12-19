using FamilyFinance.Infrastructure.Storage;

namespace FamilyFinance.Infrastructure.Tests;

/// <summary>The test edition shows photos it lacks from the real app's folder, and never changes that folder.</summary>
public sealed class ReadOnlyFallbackAttachmentStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "fallback-store-" + Guid.NewGuid().ToString("N"));

    private string Own => Path.Combine(_root, "trial");

    private string Real => Path.Combine(_root, "real");

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void PhotoOnlyInTheRealFolder_IsFoundThere()
    {
        Directory.CreateDirectory(Real);
        File.WriteAllText(Path.Combine(Real, "receipt.jpg"), "снимка");

        var store = Store();

        Assert.True(store.Exists("receipt.jpg"));
        Assert.Equal(Path.Combine(Real, "receipt.jpg"), store.PathOf("receipt.jpg"));
    }

    [Fact]
    public void OwnCopy_ComesFirst()
    {
        Directory.CreateDirectory(Real);
        Directory.CreateDirectory(Own);
        File.WriteAllText(Path.Combine(Real, "receipt.jpg"), "истинска");
        File.WriteAllText(Path.Combine(Own, "receipt.jpg"), "от теста");

        Assert.Equal(Path.Combine(Own, "receipt.jpg"), Store().PathOf("receipt.jpg"));
    }

    [Fact]
    public async Task WritesAndDeletes_NeverTouchTheRealFolder()
    {
        Directory.CreateDirectory(Real);
        File.WriteAllText(Path.Combine(Real, "receipt.jpg"), "истинска");
        var store = Store();

        await store.SaveAsync("rotated.jpg", new MemoryStream([1, 2, 3]), CancellationToken.None);
        store.Delete("receipt.jpg");

        Assert.True(File.Exists(Path.Combine(Own, "rotated.jpg")));
        Assert.False(File.Exists(Path.Combine(Real, "rotated.jpg")));
        Assert.True(File.Exists(Path.Combine(Real, "receipt.jpg")));
    }

    [Fact]
    public void MissingEverywhere_IsMissing()
    {
        var store = Store();

        Assert.False(store.Exists("none.jpg"));
        Assert.Null(store.PathOf("none.jpg"));
    }

    private ReadOnlyFallbackAttachmentStore Store() => new(new FileAttachmentStore(Own), new FileAttachmentStore(Real));
}
