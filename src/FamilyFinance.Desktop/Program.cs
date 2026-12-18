using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using FamilyFinance.Desktop.Services;
using FamilyFinance.Infrastructure.Persistence.Encryption;
using FamilyFinance.Ui;
using FamilyFinance.Ui.Services;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Must run first: handles install/update/uninstall hooks of the installer and exits when it is one of them.
        Velopack.VelopackApp.Build().Run();

        // The test edition has a data folder of its own: before the single-instance name, which is one per folder.
        TestEdition.Configure();

        // A trial copy (its own data folder) runs beside the real app and beside other trial copies.
        using var instance = SingleInstance.Acquire(TrialRun.InstanceName);
        if (!instance.IsFirst)
        {
            instance.ActivateRunningInstance();
            return;
        }

        TestEdition.RefreshData();

        App.Platform = new AppPlatform(
            OperatingSystem.IsWindows() ? new DpapiKeyProtector() : null,
            services => services.AddSingleton<IUpdateService>(sp => new VelopackUpdateService(
                sp.GetRequiredService<IAppSettingsStore>(), includeTestBuilds: TestEdition.IsThisBuild)),
            window =>
            {
                window.Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://FamilyFinance/Assets/app.ico")));
                instance.ListenForActivation(() => Dispatcher.UIThread.Post(() => BringToFront(window)));
                TrialRun.Mark(window);
            });

        // Dates, numbers and month names in Bulgarian regardless of the Windows display language.
        var bulgarian = System.Globalization.CultureInfo.GetCultureInfo("bg-BG");
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = bulgarian;
        System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = bulgarian;
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Also used by the Avalonia designer.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    private static void BringToFront(Window window)
    {
        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }

        window.Show();
        window.Activate();

        // Windows refuses focus to a background process; a brief Topmost forces the window above the others.
        window.Topmost = true;
        window.Topmost = false;
    }
}
