using System.IO.Compression;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Infrastructure.Persistence;
using FamilyFinance.Infrastructure.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

/// <summary>Archive → change the data → restore on the "next start" → the archived data is back, the replaced data kept.</summary>
public sealed class DataArchiveTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ff-archive-" + Guid.NewGuid().ToString("N"));
    private readonly ArchiveLocations _locations;

    public DataArchiveTests()
    {
        Directory.CreateDirectory(_folder);
        _locations = new ArchiveLocations(Path.Combine(_folder, "finance.db"), Path.Combine(_folder, "attachments"));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, recursive: true);
    }

    private FinanceDbContext Open() =>
        new(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite($"Data Source={_locations.DatabaseFile}").Options);

    private static Account NewAccount(string name) =>
        new(Guid.NewGuid(), name, AccountType.Card, Currency.Eur, Ownership.Shared, Money.Eur(0m));

    [Fact]
    public async Task ArchiveAndRestore_BringsBackTheDatabaseAndTheAttachments()
    {
        await using (var db = Open())
        {
            await db.Database.EnsureCreatedAsync();
            db.Add(NewAccount("Архивирана"));
            await db.SaveChangesAsync();
        }

        Directory.CreateDirectory(Path.Combine(_locations.AttachmentsFolder, "2026"));
        await File.WriteAllTextAsync(Path.Combine(_locations.AttachmentsFolder, "2026", "receipt.jpg"), "photo");

        using var zip = new MemoryStream();
        ArchiveSummary created;
        await using (var db = Open())
        {
            created = await new ZipDataArchive(db, _locations, TimeProvider.System).CreateAsync(zip, default);
        }

        Assert.Equal(1, created.Attachments);

        // Later: more data, a different photo — then the user restores the archive.
        await using (var db = Open())
        {
            db.Add(NewAccount("Нова"));
            await db.SaveChangesAsync();
        }

        File.Delete(Path.Combine(_locations.AttachmentsFolder, "2026", "receipt.jpg"));
        await File.WriteAllTextAsync(Path.Combine(_locations.AttachmentsFolder, "other.jpg"), "x");
        zip.Position = 0;
        await using (var db = Open())
        {
            await new ZipDataArchive(db, _locations, TimeProvider.System).StageRestoreAsync(zip, default);
        }

        SqliteConnection.ClearAllPools(); // the app is closed
        var outcome = PendingRestore.Apply(_locations, new DateTimeOffset(2026, 11, 28, 20, 0, 0, TimeSpan.Zero));

        Assert.NotNull(outcome?.Restored);
        await using (var db = Open())
        {
            Assert.Equal(["Архивирана"], await db.Set<Account>().Select(a => a.Name).ToListAsync());
        }

        Assert.True(File.Exists(Path.Combine(_locations.AttachmentsFolder, "2026", "receipt.jpg")));
        Assert.False(File.Exists(Path.Combine(_locations.AttachmentsFolder, "other.jpg")));
        Assert.True(File.Exists(Path.Combine(outcome!.ReplacedFolder, "finance.db")));
        Assert.True(File.Exists(Path.Combine(outcome.ReplacedFolder, "attachments", "other.jpg")));
        Assert.False(File.Exists(_locations.PendingRestore));
        Assert.Null(PendingRestore.Apply(_locations, DateTimeOffset.UtcNow)); // nothing left to restore
    }

    [Fact]
    public async Task StageRestore_RejectsAZipThatIsNotAnArchive()
    {
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        {
            archive.CreateEntry("finance.db");
        }

        zip.Position = 0;
        await using var db = Open();

        await Assert.ThrowsAsync<InvalidDataException>(() => new ZipDataArchive(db, _locations, TimeProvider.System).StageRestoreAsync(zip, default));
        Assert.False(File.Exists(_locations.PendingRestore));
    }

    [Fact]
    public async Task Apply_WithABadArchive_LeavesTheCurrentDataAlone()
    {
        await using (var db = Open())
        {
            await db.Database.EnsureCreatedAsync();
        }

        SqliteConnection.ClearAllPools();
        await File.WriteAllTextAsync(_locations.PendingRestore, "not a zip");

        var outcome = PendingRestore.Apply(_locations, DateTimeOffset.UtcNow);

        Assert.Null(outcome?.Restored);
        Assert.NotNull(outcome?.Error);
        Assert.True(File.Exists(_locations.DatabaseFile));
        Assert.True(File.Exists(Path.Combine(_folder, "restore-failed.zip")));
    }
}
