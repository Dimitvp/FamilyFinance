using Microsoft.Data.Sqlite;

namespace FamilyFinance.Infrastructure.Persistence.Encryption;

/// <summary>The outcome of <see cref="LocalDatabase.Unlock"/>.</summary>
public abstract record DatabaseUnlock
{
    private DatabaseUnlock()
    {
    }

    /// <param name="EncryptedNow">The database was not encrypted until this start.</param>
    public sealed record Unlocked(string ConnectionString, DatabaseKey Key, bool EncryptedNow) : DatabaseUnlock;

    /// <summary>The database is encrypted and the key on this computer is missing or does not open it.</summary>
    public sealed record NeedsKey : DatabaseUnlock;
}

/// <summary>
/// The family's database file, encrypted with SQLite3 Multiple Ciphers (sync-design.md, етап 4). Run before anything
/// else opens the file: it encrypts a database that is not encrypted yet and finds the key for one that is.
/// </summary>
public sealed class LocalDatabase(string databaseFile, DatabaseKeyFile keyFile)
{
    private static readonly byte[] PlainHeader = "SQLite format 3\0"u8.ToArray();

    public DatabaseUnlock Unlock()
    {
        var key = keyFile.TryLoad();
        if (!File.Exists(databaseFile) || IsPlain(databaseFile))
        {
            var encrypt = File.Exists(databaseFile);
            if (key is null)
            {
                key = DatabaseKey.Generate();
                keyFile.Save(key); // before the data depends on it
            }

            if (encrypt)
            {
                Encrypt(key);
            }

            return new DatabaseUnlock.Unlocked(ConnectionString(key), key, encrypt);
        }

        return key is not null && Opens(key) ? new DatabaseUnlock.Unlocked(ConnectionString(key), key, false) : new DatabaseUnlock.NeedsKey();
    }

    /// <summary>A key typed from paper: kept on this computer when it opens the database.</summary>
    public DatabaseUnlock.Unlocked? UnlockWith(DatabaseKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (!Opens(key))
        {
            return null;
        }

        keyFile.Save(key);
        return new DatabaseUnlock.Unlocked(ConnectionString(key), key, false);
    }

    public string ConnectionString(DatabaseKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return new SqliteConnectionStringBuilder { DataSource = databaseFile, Password = key.ConnectionPassword }.ToString();
    }

    private static bool IsPlain(string file)
    {
        // Shared for writing too: on Windows another open connection to the file would otherwise block the check.
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length == 0)
        {
            return true; // an empty file is an empty database
        }

        var header = new byte[PlainHeader.Length];
        return stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length && header.AsSpan().SequenceEqual(PlainHeader);
    }

    private bool Opens(DatabaseKey key)
    {
        try
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder(ConnectionString(key)) { Pooling = false, Mode = SqliteOpenMode.ReadOnly }.ToString());
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT count(*) FROM sqlite_master";
            command.ExecuteScalar();
            return true;
        }
        catch (SqliteException)
        {
            return false;
        }
    }

    /// <summary>
    /// Makes an encrypted copy, checks that it has every row, and only then puts it in place of the original.
    /// A crash at any point leaves either the old file or the new one, never a mix.
    /// </summary>
    private void Encrypt(DatabaseKey key)
    {
        var copy = databaseFile + ".encrypting";
        File.Delete(copy);
        IReadOnlyDictionary<string, long> before;
        using (var plain = Open(new SqliteConnectionStringBuilder { DataSource = databaseFile, Pooling = false }))
        {
            Execute(plain, "PRAGMA wal_checkpoint(TRUNCATE)"); // everything into the main file, so the -wal can go afterwards
            before = RowCounts(plain);
            Execute(plain, $"VACUUM INTO '{copy.Replace("'", "''", StringComparison.Ordinal)}'");
        }

        using (var encrypted = Open(new SqliteConnectionStringBuilder { DataSource = copy, Pooling = false }))
        {
            Execute(encrypted, $"PRAGMA rekey = '{key.ConnectionPassword}'");
        }

        using (var check = Open(new SqliteConnectionStringBuilder(ConnectionString(key)) { DataSource = copy, Pooling = false }))
        {
            if (Convert.ToString(Scalar(check, "PRAGMA integrity_check"), System.Globalization.CultureInfo.InvariantCulture) != "ok"
                || !RowCounts(check).OrderBy(c => c.Key).SequenceEqual(before.OrderBy(c => c.Key)))
            {
                File.Delete(copy);
                throw new InvalidOperationException("The encrypted copy of the database does not match the original; nothing was changed.");
            }
        }

        File.Move(copy, databaseFile, overwrite: true);
        File.Delete(databaseFile + "-wal"); // empty after the checkpoint, and it belonged to the plain file
        File.Delete(databaseFile + "-shm");
    }

    private static SqliteConnection Open(SqliteConnectionStringBuilder builder)
    {
        var connection = new SqliteConnection(builder.ToString());
        connection.Open();
        return connection;
    }

    private static Dictionary<string, long> RowCounts(SqliteConnection connection)
    {
        var tables = new List<string>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                tables.Add(reader.GetString(0));
            }
        }

        return tables.ToDictionary(t => t, t => Convert.ToInt64(Scalar(connection, $"SELECT count(*) FROM \"{t.Replace("\"", "\"\"", StringComparison.Ordinal)}\""), System.Globalization.CultureInfo.InvariantCulture));
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static object? Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }
}
