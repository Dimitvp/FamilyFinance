using FamilyFinance.Ui.Services;
using Velopack;
using Velopack.Sources;

namespace FamilyFinance.Desktop.Services;

/// <summary>
/// Checks GitHub Releases for a newer installed version and applies it with a restart (Velopack). The test edition
/// also looks at pre-releases, where its builds are; each edition only sees its own channel's builds.
/// </summary>
public sealed class VelopackUpdateService(IAppSettingsStore settings, bool includeTestBuilds = false) : IUpdateService
{
    public const string RepositoryUrl = "https://github.com/Dimitvp/FamilyFinance";

    private UpdateManager? _manager;
    private UpdateInfo? _pending;

    public bool IsInstalled => Manager?.IsInstalled == true;

    public string? HowToUpdate => null;

    public string CurrentVersion => (IsInstalled ? Manager!.CurrentVersion?.ToString() : null) ?? typeof(VelopackUpdateService).Assembly.GetName().Version?.ToString(3) ?? "dev";

    /// <summary>Null when Velopack cannot locate an installation (e.g. started with dotnet run).</summary>
    private UpdateManager? Manager
    {
        get
        {
            try
            {
                return _manager ??= new UpdateManager(new GithubSource(RepositoryUrl, settings.GitHubToken, prerelease: includeTestBuilds));
            }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or IOException or ArgumentException)
            {
                return null;
            }
        }
    }

    public async Task<AvailableUpdate?> CheckAsync(CancellationToken cancellationToken)
    {
        _manager = null; // the token may have changed since the last check
        if (Manager is not { IsInstalled: true } manager)
        {
            return null;
        }

        _pending = await manager.CheckForUpdatesAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        return _pending is null ? null : new AvailableUpdate(_pending.TargetFullRelease.Version.ToString(), _pending.TargetFullRelease.NotesMarkdown);
    }

    public async Task DownloadAndRestartAsync(Action<int> progress, CancellationToken cancellationToken)
    {
        if (_pending is null || Manager is not { } manager)
        {
            return;
        }

        await manager.DownloadUpdatesAsync(_pending, progress, cancellationToken).ConfigureAwait(false);
        manager.ApplyUpdatesAndRestart(_pending.TargetFullRelease);
    }
}
