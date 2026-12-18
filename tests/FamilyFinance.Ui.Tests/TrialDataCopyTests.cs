using FamilyFinance.Ui.Services;

namespace FamilyFinance.Ui.Tests;

/// <summary>The test edition's copy of the real data: refreshed on every start, the real folder only read.</summary>
public sealed class TrialDataCopyTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "trial-copy-" + Guid.NewGuid().ToString("N"));

    private string Real => Path.Combine(_root, "real");

    private string Trial => Path.Combine(_root, "trial");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void FirstRefresh_CopiesDatabaseKeyAndPhotos()
    {
        Write(Real, "finance.db", "база");
        Write(Real, "finance.key", "ключ");
        Write(Path.Combine(Real, "attachments"), "бележка.jpg", "снимка");

        TrialDataCopy.Refresh(Real, Trial);

        Assert.Equal("база", Read(Trial, "finance.db"));
        Assert.Equal("ключ", Read(Trial, "finance.key"));
        Assert.Equal("снимка", Read(Path.Combine(Trial, "attachments"), "бележка.jpg"));
    }

    [Fact]
    public void LeavesOut_BackupsPricesAndTheLog()
    {
        Write(Real, "finance.db", "база");
        Write(Real, "app.log", "истински дневник");
        Write(Path.Combine(Real, "backups"), "old.db", "архив");
        Write(Path.Combine(Real, "shop-prices"), "2026-12-18.zip", "цени");

        TrialDataCopy.Refresh(Real, Trial);

        Assert.False(File.Exists(Path.Combine(Trial, "app.log")));
        Assert.False(Directory.Exists(Path.Combine(Trial, "backups")));
        Assert.False(Directory.Exists(Path.Combine(Trial, "shop-prices")));
    }

    [Fact]
    public void NextRefresh_UndoesWhatTheTrialChanged_AndKeepsItsLog()
    {
        Write(Real, "finance.db", "база");
        TrialDataCopy.Refresh(Real, Trial);
        Write(Trial, "finance.db", "променена в теста");
        Write(Trial, "app.log", "дневник на теста");
        Write(Path.Combine(Trial, "attachments"), "нова.jpg", "снимка от теста");

        TrialDataCopy.Refresh(Real, Trial);

        Assert.Equal("база", Read(Trial, "finance.db"));
        Assert.Equal("дневник на теста", Read(Trial, "app.log"));
        Assert.False(File.Exists(Path.Combine(Trial, "attachments", "нова.jpg")));
    }

    [Fact]
    public void NextRefresh_TakesWhatChangedInTheRealData()
    {
        Write(Real, "finance.db", "стара");
        TrialDataCopy.Refresh(Real, Trial);
        Write(Real, "finance.db", "нова база");
        File.SetLastWriteTimeUtc(Path.Combine(Real, "finance.db"), DateTime.UtcNow.AddMinutes(1));

        TrialDataCopy.Refresh(Real, Trial);

        Assert.Equal("нова база", Read(Trial, "finance.db"));
    }

    [Fact]
    public void NoRealData_StartsEmpty()
    {
        TrialDataCopy.Refresh(Real, Trial);

        Assert.Empty(Directory.GetFileSystemEntries(Trial));
        Assert.False(Directory.Exists(Real));
    }

    private static void Write(string folder, string name, string text)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, name), text);
    }

    private static string Read(string folder, string name) => File.ReadAllText(Path.Combine(folder, name));
}
