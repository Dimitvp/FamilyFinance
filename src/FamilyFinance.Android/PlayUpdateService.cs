using Android.App;
using Android.Gms.Extensions;
using FamilyFinance.Ui.Services;
using Xamarin.Google.Android.Play.Core.AppUpdate;
using PlayUpdateType = Xamarin.Google.Android.Play.Core.AppUpdate.Install.Model.AppUpdateType;
using PlayAvailability = Xamarin.Google.Android.Play.Core.AppUpdate.Install.Model.UpdateAvailability;

namespace FamilyFinance.Android;

/// <summary>
/// Updates through Google Play, for the app installed from Play (also from internal testing): Play is asked whether
/// there is a newer version, and "Обнови" opens Play's own update screen, which downloads, installs and restarts the
/// app. An APK installed by hand cannot do this (Play does not know it); see <see cref="For"/>.
/// </summary>
internal sealed class PlayUpdateService(IAppUpdateManager manager, string currentVersion) : IUpdateService
{
    private const string PlayStore = "com.android.vending";

    private AppUpdateInfo? _found;

    public bool IsInstalled => true;

    public string CurrentVersion => currentVersion;

    public string? HowToUpdate => null;

    public bool FromGitHub => false;

    /// <summary>Play's updates for an app installed from Play; otherwise how to install a new APK by hand.</summary>
    public static IUpdateService For(global::Android.App.Application app, string version)
    {
        ArgumentNullException.ThrowIfNull(app);
        return InstalledFromPlay(app)
            ? new PlayUpdateService(AppUpdateManagerFactory.Create(app), version)
            : new NoUpdateService(version, "Нова версия: от телефона отвори GitHub → FamilyFinance → Releases → „Android (APK)“, свали най-новия APK и го инсталирай върху този. Данните остават. (Инсталирано от Google Play, приложението се обновява оттам и проверява само.)");
    }

    public async Task<AvailableUpdate?> CheckAsync(CancellationToken cancellationToken)
    {
        try
        {
            var info = await manager.GetAppUpdateInfo().AsAsync<AppUpdateInfo>().ConfigureAwait(false);
            _found = info.UpdateAvailability() == PlayAvailability.UpdateAvailable && info.IsUpdateTypeAllowed(PlayUpdateType.Immediate) ? info : null;
            return _found is null ? null : new AvailableUpdate("в Google Play", null);
        }
        catch (Java.Lang.Exception ex)
        {
            // No Play services, no account, no connection: told as a failed check, not a crash.
            throw new InvalidOperationException(ex.Message, ex);
        }
    }

    public async Task DownloadAndRestartAsync(Action<int> progress, CancellationToken cancellationToken)
    {
        var activity = MainActivity.Current ?? throw new InvalidOperationException("Приложението не е на екрана.");
        if (_found is null && await CheckAsync(cancellationToken).ConfigureAwait(false) is null)
        {
            throw new InvalidOperationException("Няма нова версия в Google Play.");
        }

        try
        {
            // Play's full-screen update: it downloads, installs and starts the new version; this task ends only if
            // the person cancels.
            var flow = manager.StartUpdateFlow(_found!, activity, AppUpdateOptions.DefaultOptions(PlayUpdateType.Immediate))
                ?? throw new InvalidOperationException("Google Play не отвори обновяването.");
            await flow.AsAsync().ConfigureAwait(false);
        }
        catch (Java.Lang.Exception ex)
        {
            throw new InvalidOperationException(ex.Message, ex);
        }
    }

    private static bool InstalledFromPlay(global::Android.App.Application app)
    {
        var name = app.PackageName!;
        var installer = OperatingSystem.IsAndroidVersionAtLeast(30)
            ? app.PackageManager?.GetInstallSourceInfo(name).InstallingPackageName
#pragma warning disable CA1422 // the only way before Android 11
            : app.PackageManager?.GetInstallerPackageName(name);
#pragma warning restore CA1422
        return installer == PlayStore;
    }
}
