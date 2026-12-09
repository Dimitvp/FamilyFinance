using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Headless;
using FamilyFinance.Ui.Tests;

[assembly: AvaloniaTestApplication(typeof(TestApp))]

namespace FamilyFinance.Ui.Tests;

/// <summary>
/// The whole app, drawn without a screen (Avalonia's headless platform with real rendering, so text is measured as
/// it is shown). The app's own data folder is a temporary one, never the real one.
/// </summary>
public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .WithInterFont();

    [ModuleInitializer]
    internal static void BeforeAnything()
    {
        Environment.SetEnvironmentVariable("FAMILYFINANCE_DATA_FOLDER", Directory.CreateTempSubdirectory("ff-ui-app-").FullName);
        var bulgarian = CultureInfo.GetCultureInfo("bg-BG");
        CultureInfo.DefaultThreadCurrentCulture = bulgarian;
        CultureInfo.DefaultThreadCurrentUICulture = bulgarian;
    }
}
