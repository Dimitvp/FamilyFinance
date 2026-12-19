using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Controls;
using FamilyFinance.Ui.Services;

namespace FamilyFinance.Desktop.Services;

/// <summary>
/// A trial copy of the app (docker/lab.ps1): its own data folder and, if given, a local sync server. It must never
/// be mistaken for the real app, and two of them ("компютър" and "телефон") run side by side.
/// </summary>
internal static class TrialRun
{
    /// <summary>The single-instance name: one per data folder.</summary>
    public static string InstanceName => AppPaths.TrialFolder is { } folder
        ? "FamilyFinance-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder.ToUpperInvariant())))[..12]
        : "FamilyFinance";

    /// <summary>The title says it is a trial and which one; FAMILYFINANCE_WINDOW_SIZE ("412x860") sizes it like a phone.</summary>
    public static void Mark(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (TestEdition.Label is { } label)
        {
            window.Title = $"{window.Title} - ТЕСТ ({label}), {TestEdition.DataNote}, без синхронизация";
            return;
        }

        if (AppPaths.TrialFolder is not { } folder)
        {
            return;
        }

        window.Title = $"{window.Title} - проба „{Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar))}“ ({AppPaths.RelayAddress.Authority})";
        if (Environment.GetEnvironmentVariable("FAMILYFINANCE_WINDOW_SIZE")?.Split('x') is [var width, var height]
            && double.TryParse(width, CultureInfo.InvariantCulture, out var w) && double.TryParse(height, CultureInfo.InvariantCulture, out var h))
        {
            window.Width = w;
            window.Height = h;
        }
    }
}
