using Microsoft.AspNetCore.Hosting;
using Npgsql;
using Testcontainers.PostgreSql;

namespace FamilyFinance.Relay.Tests;

/// <summary>
/// Where a test's relay keeps its data: a SQLite file, or a fresh database on a PostgreSQL server — the database the
/// relay has in production, so what only PostgreSQL does (types, migrations, sums over bytes) is tested as well.
/// </summary>
public abstract class RelayStore : IDisposable
{
    public abstract void Configure(IWebHostBuilder web);

    public abstract void Dispose();

    public static RelayStore Sqlite() => new SqliteRelayStore();

    public static RelayStore PostgreSql() => new PostgreSqlRelayStore();

    private sealed class SqliteRelayStore : RelayStore
    {
        private readonly string _file = Path.Combine(Path.GetTempPath(), $"relay-{Guid.NewGuid():N}.db");

        public override void Configure(IWebHostBuilder web)
        {
            web.UseSetting("ConnectionStrings:Relay", $"Data Source={_file}");
            web.UseSetting("Relay:Provider", "Sqlite");
        }

        public override void Dispose()
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(_file);
        }
    }

    private sealed class PostgreSqlRelayStore : RelayStore
    {
        private readonly string _database = $"relay_{Guid.NewGuid():N}";
        private readonly string _connection;

        public PostgreSqlRelayStore()
        {
            var server = PostgreSqlServer.ConnectionString;
            using (var admin = new NpgsqlConnection(server))
            {
                admin.Open();
                using var create = new NpgsqlCommand($"CREATE DATABASE \"{_database}\"", admin);
                create.ExecuteNonQuery();
            }

            _connection = new NpgsqlConnectionStringBuilder(server) { Database = _database }.ConnectionString;
        }

        public override void Configure(IWebHostBuilder web)
        {
            web.UseSetting("ConnectionStrings:Relay", _connection);
            web.UseSetting("Relay:Provider", "PostgreSql");
        }

        public override void Dispose()
        {
            NpgsqlConnection.ClearAllPools();
            using var admin = new NpgsqlConnection(PostgreSqlServer.ConnectionString);
            admin.Open();
            using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_database}\" WITH (FORCE)", admin);
            drop.ExecuteNonQuery();
        }
    }
}

/// <summary>
/// The PostgreSQL server of the test run: the one named by <c>RELAY_TEST_POSTGRES</c> (a connection string), otherwise
/// one started in Docker for the run and removed after it.
/// </summary>
internal static class PostgreSqlServer
{
    private static readonly Lazy<string> Server = new(Start, LazyThreadSafetyMode.ExecutionAndPublication);
    private static PostgreSqlContainer? _container;

    public static string ConnectionString => Server.Value;

    private static string Start()
    {
        if (Environment.GetEnvironmentVariable("RELAY_TEST_POSTGRES") is { Length: > 0 } given)
        {
            return given;
        }

        _container = new PostgreSqlBuilder("postgres:17").Build();
        _container.StartAsync().GetAwaiter().GetResult();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => _container.DisposeAsync().AsTask().GetAwaiter().GetResult();
        return _container.GetConnectionString();
    }
}
