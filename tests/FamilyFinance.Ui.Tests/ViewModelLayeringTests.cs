using System.Text.RegularExpressions;

namespace FamilyFinance.Ui.Tests;

/// <summary>
/// The view models know the app only through the Application layer, so they can be tested with simple fakes and do not
/// change when the relay, the crypto or the database do. Only the composition root (App) wires Infrastructure in.
/// They reach the screen's thread only through <see cref="Services.IUiThread"/>, so a plain test runs them without one.
/// </summary>
public sealed partial class ViewModelLayeringTests
{
    [Fact]
    public void NoViewModel_UsesInfrastructure()
    {
        var offenders = ViewModelFiles()
            .Where(file => InfrastructureReference().IsMatch(File.ReadAllText(file)))
            .Select(file => Path.GetRelativePath(ViewModelsFolder(), file))
            .ToList();

        Assert.True(offenders.Count == 0, $"Тези view model-и ползват Infrastructure: {string.Join(", ", offenders)}");
    }

    [Fact]
    public void NoViewModel_LooksUpTheScreensThreadByItself()
    {
        var offenders = ViewModelFiles()
            .Where(file => StaticDispatcher().IsMatch(File.ReadAllText(file)))
            .Select(file => Path.GetRelativePath(ViewModelsFolder(), file))
            .ToList();

        Assert.True(offenders.Count == 0, $"Тези view model-и ползват Dispatcher.UIThread вместо IUiThread: {string.Join(", ", offenders)}");
    }

    private static string ViewModelsFolder() => Path.Combine(RepositoryRoot(), "src", "FamilyFinance.Ui", "ViewModels");

    private static IEnumerable<string> ViewModelFiles() => Directory.EnumerateFiles(ViewModelsFolder(), "*.cs", SearchOption.AllDirectories);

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

    [GeneratedRegex(@"\bDispatcher\.(UIThread|CurrentDispatcher)\b")]
    private static partial Regex StaticDispatcher();
}
