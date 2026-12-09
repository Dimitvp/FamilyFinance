using System.Globalization;
using Android.App;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using FamilyFinance.Ui;
using FamilyFinance.Ui.Services;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Android;

/// <summary>The Android head: keys in the Android Keystore; updates come as a new APK.</summary>
[Application]
public sealed class AndroidApp : AvaloniaAndroidApplication<App>
{
    public AndroidApp(nint javaReference, JniHandleOwnership transfer)
        : base(javaReference, transfer)
    {
    }

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        // Dates, numbers and month names in Bulgarian whatever the phone's language.
        var bulgarian = CultureInfo.GetCultureInfo("bg-BG");
        CultureInfo.DefaultThreadCurrentCulture = bulgarian;
        CultureInfo.DefaultThreadCurrentUICulture = bulgarian;

        var version = PackageManager?.GetPackageInfo(PackageName!, 0)?.VersionName;
        var updates = new NoUpdateService(version, "Нова версия: от телефона отвори GitHub → FamilyFinance → Releases → „Android (APK)“, свали най-новия APK и го инсталирай върху този. Данните остават.");
        App.Platform = new AppPlatform(new AndroidKeystoreProtector(), services =>
        {
            services.AddSingleton<IUpdateService>(updates);
            services.AddSingleton<ICameraCapture, AndroidCamera>();
            services.AddSingleton<IFileLauncher, AndroidFileLauncher>();
        }, DeviceName: PhoneName());
        return base.CustomizeAppBuilder(builder).WithInterFont();
    }

    /// <summary>„OPPO CPH2xxx“: the maker once, even when the model already starts with it.</summary>
    private static string PhoneName()
    {
        var maker = global::Android.OS.Build.Manufacturer ?? string.Empty;
        var model = global::Android.OS.Build.Model ?? string.Empty;
        return model.StartsWith(maker, StringComparison.OrdinalIgnoreCase) ? model : $"{maker} {model}".Trim();
    }
}
