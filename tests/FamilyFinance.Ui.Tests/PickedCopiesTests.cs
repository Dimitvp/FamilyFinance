using System.Text;
using FamilyFinance.Ui.Services;

namespace FamilyFinance.Ui.Tests;

/// <summary>A file picked on Android comes as content without a path; it is copied, so it can be attached.</summary>
public sealed class PickedCopiesTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "picked-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public async Task APickedFile_IsCopiedUnderItsOwnName()
    {
        var path = await PickedCopies.SaveAsync("бележка.pdf", () => Task.FromResult<Stream>(new MemoryStream(Encoding.UTF8.GetBytes("%PDF-1.7"))), _folder);

        Assert.Equal("бележка.pdf", Path.GetFileName(path));
        Assert.Equal("%PDF-1.7", await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task TwoFilesWithTheSameName_DoNotOverwriteEachOther()
    {
        var first = await PickedCopies.SaveAsync("IMG_1.png", () => Task.FromResult<Stream>(new MemoryStream([1])), _folder);
        var second = await PickedCopies.SaveAsync("IMG_1.png", () => Task.FromResult<Stream>(new MemoryStream([2])), _folder);

        Assert.NotEqual(first, second);
        Assert.Equal([1], await File.ReadAllBytesAsync(first, TestContext.Current.CancellationToken));
        Assert.Equal([2], await File.ReadAllBytesAsync(second, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("a/b.png", "a_b.png")]
    [InlineData("  ", "файл")]
    [InlineData(null, "файл")]
    public void ANameTheFileSystemRefuses_IsMadeSafe(string? name, string safe) => Assert.Equal(safe, PickedCopies.SafeName(name));
}
