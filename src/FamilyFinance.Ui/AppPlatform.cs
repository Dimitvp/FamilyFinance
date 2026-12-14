using Avalonia.Controls;
using FamilyFinance.Infrastructure.Persistence.Encryption;
using FamilyFinance.Ui.Services;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui;

/// <summary>
/// What differs between the Windows and the Android app, handed to <see cref="App"/> by the head before it starts.
/// </summary>
/// <param name="KeyProtector">
/// Locks the database key and the sync identity to this user (Windows DPAPI, Android Keystore). Null where there is
/// none: then the database is not encrypted and sync is not offered.
/// </param>
/// <param name="AddServices">The head's own services, e.g. its <see cref="IUpdateService"/>.</param>
/// <param name="WindowShown">The desktop window, once shown (icon, bringing it forward from a second start).</param>
/// <param name="DeviceName">How this device is shown to the family (the phone's model); the computer's name when null.</param>
/// <param name="KeyboardShown">
/// Whether the on-screen keyboard is really on the screen now, asked of the phone itself (Avalonia's own account can
/// lag behind it after the app was left and came back); null where there is no such keyboard.
/// </param>
/// <param name="WhenBack">Calls the action each time the app is back on the screen (its window has the focus again).</param>
public sealed record AppPlatform(
    IKeyProtector? KeyProtector,
    Action<IServiceCollection> AddServices,
    Action<Window>? WindowShown = null,
    string? DeviceName = null,
    Func<bool>? KeyboardShown = null,
    Action<Action>? WhenBack = null)
{
    /// <summary>No key protection and no updater: for running from source on other systems, and for UI tests.</summary>
    public static AppPlatform Plain { get; } = new(null, services => services.AddSingleton<IUpdateService>(new NoUpdateService()));
}
