using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;

namespace FamilyFinance.Ui.Services;

/// <summary>
/// Whether the app is in front or put away (on the phone: another app opened, or the screen off). In the background
/// the system may cut the network and hold the screen's thread, so the timed sync waits and the diary does not count
/// freezes; coming back syncs at once.
/// </summary>
public sealed class AppActivity(AppLog log)
{
    public bool IsInBackground { get; private set; }

    /// <summary>Raised (on the screen's thread) when the app is in front again.</summary>
    public event EventHandler? CameBack;

    /// <summary>Follows the platform's signals where it gives them (Android, macOS); elsewhere the app is always in front.</summary>
    public void Watch(Avalonia.Application application)
    {
        ArgumentNullException.ThrowIfNull(application);
        if (application.TryGetFeature(typeof(IActivatableLifetime)) is not IActivatableLifetime lifetime)
        {
            return;
        }

        lifetime.Deactivated += (_, e) =>
        {
            if (e.Kind == ActivationKind.Background)
            {
                (IsInBackground, log.IsPaused) = (true, true);
                log.Mark("приложението във фона");
            }
        };
        lifetime.Activated += (_, e) =>
        {
            if (e.Kind == ActivationKind.Background && IsInBackground)
            {
                (IsInBackground, log.IsPaused) = (false, false);
                log.Mark("приложението отпред");
                CameBack?.Invoke(this, EventArgs.Empty);
            }
        };
    }
}
