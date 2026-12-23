using FamilyFinance.Ui.Services;

namespace FamilyFinance.Ui.Tests.Unit.Fakes;

/// <summary>Saves to memory under the suggested name, or cancels. Opening files is not supported.</summary>
internal sealed class FakeFilePicker : IFilePicker
{
    public bool Cancels { get; set; }

    public List<string> SavedNames { get; } = [];

    public Task<Stream?> SaveAsync(string title, string suggestedName, string extension)
    {
        if (Cancels)
        {
            return Task.FromResult<Stream?>(null);
        }

        SavedNames.Add(suggestedName);
        return Task.FromResult<Stream?>(new MemoryStream());
    }

    public Task<Stream?> OpenAsync(string title, string extension) => throw new NotSupportedException();

    public Task<IReadOnlyList<string>> PickFilesAsync(string title, string typeName, IReadOnlyList<string> extensions) => throw new NotSupportedException();

    public Task<string?> PickFolderAsync(string title) => throw new NotSupportedException();

    public Task<PickedFile?> PickFileAsync(string title, string typeName, IReadOnlyList<string> extensions) => throw new NotSupportedException();
}
