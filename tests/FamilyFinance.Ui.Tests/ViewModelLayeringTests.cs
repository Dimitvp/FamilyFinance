using System.Text.RegularExpressions;

namespace FamilyFinance.Ui.Tests;

/// <summary>
/// The view models know the app only through the Application layer, so they can be tested with simple fakes and do not
/// change when the relay, the crypto or the database do. Only the composition root (App) wires Infrastructure in.
/// </summary>
public sealed partial class ViewModelLayeringTests
{
    [Fact]
    public void NoViewModel_UsesInfrastructure()
    {
        var folder = Path.Combine(RepositoryRoot(), "src", "FamilyFinance.Ui", "ViewModels");

        var offenders = Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Where(file => InfrastructureReference().IsMatch(File.ReadAllText(file)))
            .Select(file => Path.GetRelativePath(folder, file))
            .ToList();

        Assert.True(offenders.Count == 0, $"Тези view model-и ползват Infrastructure: {string.Join(", ", offenders)}");
    }

    private static string RepositoryRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "FamilyFinance.slnx")))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException("The repository was not found above " + AppContext.BaseDirectory);
    }

    [GeneratedRegex(@"\bInfrastructure\.")]
    private static partial Regex InfrastructureReference();
}
