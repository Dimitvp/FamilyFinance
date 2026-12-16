using System.Security.Cryptography;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Infrastructure.Persistence;
using FamilyFinance.Infrastructure.Persistence.Encryption;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

public sealed class DatabaseEncryptionTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ff-encryption-").FullName;
    private readonly FakeProtector _protector = new();

    private string DatabaseFile => Path.Combine(_folder, "finance.db");

    private DatabaseKeyFile KeyFile => new(Path.Combine(_folder, "finance.key"), _protector);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public async Task ANewDatabase_IsCreatedEncrypted_WithTheWholeSchema()
    {
        var unlocked = Assert.IsType<DatabaseUnlock.Unlocked>(new LocalDatabase(DatabaseFile, KeyFile).Unlock());
        Assert.False(unlocked.EncryptedNow);

        await using (var db = Context(unlocked.ConnectionString))
        {
            await DatabaseInitializer.MigrateAsync(db, default);
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        }

        SqliteConnection.ClearAllPools();
        Assert.False(IsPlainSqlite(DatabaseFile));
        Assert.Throws<SqliteException>(() => Count($"Data Source={DatabaseFile}", "sqlite_master"));
        Assert.Equal(unlocked.Key, KeyFile.TryLoad());
    }

    [Fact]
    public void AnExistingPlainDatabase_IsEncryptedOnce_WithEveryRow_IncludingThoseStillInTheWal()
    {
        using (var plain = new SqliteConnection($"Data Source={DatabaseFile};Pooling=False"))
        {
            plain.Open();
            Execute(plain, "PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0; CREATE TABLE Notes(Text TEXT); INSERT INTO Notes VALUES ('a'), ('b'), ('c');");
            Assert.True(new FileInfo(DatabaseFile + "-wal").Length > 0); // the rows are still only in the WAL
        }

        var first = Assert.IsType<DatabaseUnlock.Unlocked>(new LocalDatabase(DatabaseFile, KeyFile).Unlock());

        Assert.True(first.EncryptedNow);
        Assert.False(IsPlainSqlite(DatabaseFile));
        Assert.False(File.Exists(DatabaseFile + "-wal"));
        Assert.False(File.Exists(DatabaseFile + ".encrypting"));
        Assert.Equal(3, Count(first.ConnectionString, "Notes"));

        var second = Assert.IsType<DatabaseUnlock.Unlocked>(new LocalDatabase(DatabaseFile, KeyFile).Unlock());
        Assert.False(second.EncryptedNow);
        Assert.Equal(first.Key, second.Key);
    }

    [Fact]
    public void WithoutTheKeyOnThisComputer_ItAsksForIt_AndOnlyTheRightKeyOpens()
    {
        var created = Assert.IsType<DatabaseUnlock.Unlocked>(new LocalDatabase(DatabaseFile, KeyFile).Unlock());
        CreateTable(created.ConnectionString);
        var written = created.Key.ToKitText();
        File.Delete(KeyFile.Path); // as after reinstalling Windows

        var database = new LocalDatabase(DatabaseFile, KeyFile);
        Assert.IsType<DatabaseUnlock.NeedsKey>(database.Unlock());
        Assert.Null(database.UnlockWith(DatabaseKey.Generate()));
        Assert.False(File.Exists(KeyFile.Path));

        var typed = written.ToLowerInvariant().Replace("-", " ", StringComparison.Ordinal);
        var opened = database.UnlockWith(DatabaseKey.Parse(typed));

        Assert.NotNull(opened);
        Assert.Equal(1, Count(opened.ConnectionString, "Notes"));
        Assert.IsType<DatabaseUnlock.Unlocked>(new LocalDatabase(DatabaseFile, KeyFile).Unlock()); // kept for next time
    }

    [Fact]
    public void AKeyLockedToAnotherUser_CountsAsMissing()
    {
        var created = Assert.IsType<DatabaseUnlock.Unlocked>(new LocalDatabase(DatabaseFile, KeyFile).Unlock());
        CreateTable(created.ConnectionString);
        _protector.Broken = true;

        Assert.IsType<DatabaseUnlock.NeedsKey>(new LocalDatabase(DatabaseFile, KeyFile).Unlock());
    }

    [Fact]
    public async Task AnArchive_KeepsTheDatabaseEncrypted()
    {
        var unlocked = Assert.IsType<DatabaseUnlock.Unlocked>(new LocalDatabase(DatabaseFile, KeyFile).Unlock());
        using var zip = new MemoryStream();
        await using (var db = Context(unlocked.ConnectionString))
        {
            await DatabaseInitializer.MigrateAsync(db, default);
            var locations = new Storage.ArchiveLocations(DatabaseFile, Path.Combine(_folder, "attachments"));
            await new Storage.ZipDataArchive(db, locations, TimeProvider.System).CreateAsync(zip, default);
        }

        using var archive = new System.IO.Compression.ZipArchive(new MemoryStream(zip.ToArray()));
        await using var copy = new MemoryStream();
        await using (var entry = archive.GetEntry("finance.db")!.Open())
        {
            await entry.CopyToAsync(copy);
        }

        Assert.False(copy.ToArray().AsSpan(0, 16).SequenceEqual("SQLite format 3\0"u8));
    }

    [Fact]
    public void TheKey_ReadsBackFromPaper_AndIsNotPrintedByAccident()
    {
        var key = DatabaseKey.Generate();
        var text = key.ToKitText();

        Assert.StartsWith("FFDB1-", text, StringComparison.Ordinal);
        Assert.Equal(5 + 52 + 13, text.Length); // prefix, 52 characters, a dash before every four
        Assert.Equal(key, DatabaseKey.Parse(text.Replace('0', 'O')));
        Assert.DoesNotContain(text[6..], key.ToString(), StringComparison.Ordinal);
        Assert.Throws<FormatException>(() => DatabaseKey.Parse("FF1-1234"));
        Assert.Throws<FormatException>(() => DatabaseKey.Parse(text[..^1]));
    }

    [Fact]
    public void TheUnlocker_OpensWithTheKeyFromPaper_KeepsIt_AndGoesOn()
    {
        var created = Assert.IsType<DatabaseUnlock.Unlocked>(new LocalDatabase(DatabaseFile, KeyFile).Unlock());
        CreateTable(created.ConnectionString);
        SqliteConnection.ClearAllPools();
        File.Delete(Path.Combine(_folder, "finance.key")); // Windows reinstalled
        DatabaseUnlock.Unlocked? opened = null;

        var result = new LocalDatabaseUnlocker(new LocalDatabase(DatabaseFile, KeyFile), o => opened = o).UnlockWith(created.Key.ToKitText());

        Assert.Equal(DatabaseUnlockResult.Opened, result);
        Assert.Equal(created.Key, opened?.Key);
        Assert.Equal(created.Key, KeyFile.TryLoad());
    }

    [Theory]
    [InlineData("not a key", DatabaseUnlockResult.NotAKey)]
    [InlineData("FF1-1234", DatabaseUnlockResult.NotAKey)]
    [InlineData(null, DatabaseUnlockResult.WrongKey)] // another, well-formed key
    public void TheUnlocker_TellsWhatIsWrong_AndDoesNotGoOn(string? typed, DatabaseUnlockResult expected)
    {
        var created = Assert.IsType<DatabaseUnlock.Unlocked>(new LocalDatabase(DatabaseFile, KeyFile).Unlock());
        CreateTable(created.ConnectionString);
        SqliteConnection.ClearAllPools();
        var wentOn = false;

        var result = new LocalDatabaseUnlocker(new LocalDatabase(DatabaseFile, KeyFile), _ => wentOn = true).UnlockWith(typed ?? DatabaseKey.Generate().ToKitText());

        Assert.Equal(expected, result);
        Assert.False(wentOn);
    }

    private static FinanceDbContext Context(string connectionString) =>
        new(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(connectionString).Options);

    private static bool IsPlainSqlite(string file) => File.ReadAllBytes(file).AsSpan(0, 16).SequenceEqual("SQLite format 3\0"u8);

    private static void CreateTable(string connectionString)
    {
        using var connection = new SqliteConnection(connectionString);
        connection.Open();
        Execute(connection, "CREATE TABLE Notes(Text TEXT); INSERT INTO Notes VALUES ('a');");
        connection.Close();
        SqliteConnection.ClearAllPools(); // as when the app closes: on Windows an open file cannot be replaced or deleted
    }

    private static long Count(string connectionString, string table)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder(connectionString) { Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT count(*) FROM {table}";
        return (long)command.ExecuteScalar()!;
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    /// <summary>Stands in for DPAPI, which only exists on Windows.</summary>
    private sealed class FakeProtector : IKeyProtector
    {
        public bool Broken { get; set; }

        public byte[] Protect(byte[] secret) => secret.Select(b => (byte)(b ^ 0x5A)).ToArray();

        public byte[] Unprotect(byte[] protectedSecret) =>
            Broken ? throw new CryptographicException("Key not valid for use in specified state.") : protectedSecret.Select(b => (byte)(b ^ 0x5A)).ToArray();
    }
}
