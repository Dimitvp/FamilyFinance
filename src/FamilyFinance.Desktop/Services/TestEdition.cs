using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using FamilyFinance.Ui.Services;

namespace FamilyFinance.Desktop.Services;

/// <summary>
/// The test edition: „Семейни финанси (тест)“, installed beside the real app from the pull request builds
/// (.github/workflows/test-build.yml, built with -p:TestEdition="PR #N"). It works on a copy of the real data that is
/// refreshed on every start, never syncs, is red, and updates itself to the newest test build.
/// </summary>
internal static class TestEdition
{
    private const string EnvironmentName = "тест";
    private const string Nowhere = "http://127.0.0.1:9";

    /// <summary>What it was built from ("PR #50"); null in the real app.</summary>
    public static string? Label { get; } = typeof(TestEdition).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == "TestEdition")?.Value is { Length: > 0 } label ? label : null;

    public static bool IsThisBuild => Label is not null;

    /// <summary>The window's icon: red in the test edition, like the .exe and its shortcut (FamilyFinance.Desktop.csproj).</summary>
    public static Uri Icon => new($"avares://FamilyFinance/Assets/{(IsThisBuild ? "app-test.ico" : "app.ico")}");

    /// <summary>How fresh the copy of the data is, for the window title.</summary>
    public static string? DataNote { get; private set; }

    /// <summary>Before anything reads <see cref="AppPaths"/>: the test edition's own folder, look and (no) sync server.</summary>
    public static void Configure()
    {
        if (!IsThisBuild)
        {
            return;
        }

        SetUnlessGiven("FAMILYFINANCE_DATA_FOLDER", Path.Combine(LocalAppData, "FamilyFinance-test"));
        SetUnlessGiven("FAMILYFINANCE_ENVIRONMENT", EnvironmentName);
        SetUnlessGiven("FAMILYFINANCE_RELAY", Nowhere);
        SetUnlessGiven("FAMILYFINANCE_READONLY_ATTACHMENTS", Path.Combine(RealDataFolder, "attachments"));
    }

    /// <summary>
    /// Only by the single running instance: a fresh copy of the real data. While the real app is open it may be in the
    /// middle of writing, so the previous copy is kept then (unless there is none yet).
    /// </summary>
    public static void RefreshData()
    {
        if (!IsThisBuild || AppPaths.TrialFolder is not { } copy)
        {
            return;
        }

        var hasCopy = File.Exists(Path.Combine(copy, "finance.db"));
        if (hasCopy && IsRealAppOpen())
        {
            DataNote = "данните са от предното пускане (истинското приложение е отворено)";
            return;
        }

        TrialDataCopy.Refresh(RealDataFolder, copy);
        DataNote = "данни от " + DateTime.Now.ToString("dd.MM HH:mm", CultureInfo.InvariantCulture);
    }

    private static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    private static string RealDataFolder => Path.Combine(LocalAppData, "FamilyFinance");

    private static void SetUnlessGiven(string variable, string value)
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(variable)))
        {
            Environment.SetEnvironmentVariable(variable, value);
        }
    }

    /// <summary>Any other FamilyFinance.exe: the real app, or a preview (both count as "may be writing").</summary>
    private static bool IsRealAppOpen()
    {
        var self = Environment.ProcessId;
        var others = Process.GetProcessesByName("FamilyFinance");
        try
        {
            return others.Any(p => p.Id != self);
        }
        finally
        {
            foreach (var process in others)
            {
                process.Dispose();
            }
        }
    }
}
