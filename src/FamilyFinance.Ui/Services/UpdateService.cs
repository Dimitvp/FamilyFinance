namespace FamilyFinance.Ui.Services;

public sealed record AvailableUpdate(string Version, string? Notes);

/// <summary>Checks GitHub Releases for a newer installed version and applies it with a restart.</summary>
public interface IUpdateService
{
    /// <summary>False when running from source (dotnet run): there is nothing to update.</summary>
    bool IsInstalled { get; }

    string CurrentVersion { get; }

    /// <summary>Where the app cannot update itself (an APK installed by hand): how to get a new version. Null where it can.</summary>
    string? HowToUpdate { get; }

    /// <summary>True where updates come from GitHub Releases (Windows), which may need a token; false for Google Play.</summary>
    bool FromGitHub => true;

    Task<AvailableUpdate?> CheckAsync(CancellationToken cancellationToken);

    Task DownloadAndRestartAsync(Action<int> progress, CancellationToken cancellationToken);
}

/// <summary>Where updates come another way (on Android, a new APK), or nowhere (running from source).</summary>
/// <param name="howToUpdate">Shown instead of the update check; null when running from source.</param>
public sealed class NoUpdateService(string? currentVersion = null, string? howToUpdate = null) : IUpdateService
{
    public bool IsInstalled => howToUpdate is not null;

    public string CurrentVersion => currentVersion ?? typeof(NoUpdateService).Assembly.GetName().Version?.ToString(3) ?? "dev";

    public string? HowToUpdate => howToUpdate;

    public bool FromGitHub => false;

    public Task<AvailableUpdate?> CheckAsync(CancellationToken cancellationToken) => Task.FromResult<AvailableUpdate?>(null);

    public Task DownloadAndRestartAsync(Action<int> progress, CancellationToken cancellationToken) => Task.CompletedTask;
}
