using Clip.Cli.Migrations;

using Npgsql;

namespace Clip.Api.Tests;

/// <summary>
/// A database created for one test and dropped when the test is done.
/// </summary>
/// <remarks>
/// Tests that need Postgres resolve a server they may create databases on:
/// <list type="bullet">
/// <item><c>MIGRATIONS_TEST_CONNECTION</c> - any database on the server.</item>
/// <item>otherwise <c>PGPASSWORD</c> - the local superuser password, the same variable
/// <c>tools/restore-database.ps1</c> reads.</item>
/// </list>
/// With neither, <see cref="TryCreate"/> returns null and the test does nothing, so a machine
/// without a local Postgres still passes <c>dotnet test</c>. CI sets
/// <c>MIGRATIONS_TEST_REQUIRED</c>, which turns that into a failure and not a silent skip.
/// </remarks>
internal sealed class ThrowawayDatabase : IDisposable
{
    private readonly string _adminConnectionString;
    private readonly string _name;

    private ThrowawayDatabase(string adminConnectionString, string name, string connectionString)
    {
        _adminConnectionString = adminConnectionString;
        _name = name;
        ConnectionString = connectionString;
    }

    public string ConnectionString { get; }

    public static ThrowawayDatabase? TryCreate()
    {
        var server = ResolveServer();
        if (server is null)
        {
            Assert.True(
                string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MIGRATIONS_TEST_REQUIRED")),
                "MIGRATIONS_TEST_REQUIRED is set but no Postgres connection could be resolved - set "
                + "MIGRATIONS_TEST_CONNECTION or PGPASSWORD.");
            return null;
        }

        var name = "clip_test_" + Guid.NewGuid().ToString("N")[..12];
        var admin = new NpgsqlConnectionStringBuilder(server) { Database = "postgres", Pooling = false }
            .ConnectionString;

        Execute(admin, $"create database \"{name}\";");

        // Pooling off, so a connection is really closed when it is disposed and the drop has
        // nothing to evict.
        var target = new NpgsqlConnectionStringBuilder(server) { Database = name, Pooling = false }
            .ConnectionString;

        return new ThrowawayDatabase(admin, name, target);
    }

    /// <summary>
    /// Applies every migration through the real runner, and returns the files applied.
    /// </summary>
    public IReadOnlyList<string> Migrate() =>
        new MigrationRunner(ConnectionString, MigrationsDirectory()).Apply();

    public static string MigrationsDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "clip.sln")))
            directory = directory.Parent;

        Assert.True(directory is not null, "Could not locate the repo root (clip.sln).");
        var path = Path.Combine(directory!.FullName, "db", "migrations");
        Assert.True(Directory.Exists(path), $"Migrations directory not found at {path}.");
        return path;
    }

    /// <summary>
    /// How long the drop may wait. On Postgres 15 and later, <c>drop database</c> waits for a
    /// checkpoint, and while the suite's other database tests are writing in parallel that
    /// checkpoint can take well past Npgsql's 30-second default. The test has passed by then; a
    /// timeout here only failed it and left the database behind.
    /// </summary>
    private const int DropTimeoutSeconds = 300;

    public void Dispose()
    {
        Execute(_adminConnectionString,
            "select pg_terminate_backend(pid) from pg_stat_activity "
            + $"where datname = '{_name}' and pid <> pg_backend_pid();");
        Execute(_adminConnectionString, $"drop database if exists \"{_name}\";",
            DropTimeoutSeconds);
    }

    private static string? ResolveServer()
    {
        var configured = Environment.GetEnvironmentVariable("MIGRATIONS_TEST_CONNECTION");
        if (!string.IsNullOrWhiteSpace(configured))
            return configured;

        var password = Environment.GetEnvironmentVariable("PGPASSWORD");
        if (!string.IsNullOrWhiteSpace(password))
            return new NpgsqlConnectionStringBuilder
            {
                Host = "localhost",
                Port = 5432,
                Username = "postgres",
                Password = password,
                Database = "postgres",
            }.ConnectionString;

        return null;
    }

    private static void Execute(string connectionString, string sql, int? timeoutSeconds = null)
    {
        using var connection = new NpgsqlConnection(connectionString);
        connection.Open();
        using var command = new NpgsqlCommand(sql, connection);
        if (timeoutSeconds is int seconds)
            command.CommandTimeout = seconds;
        command.ExecuteNonQuery();
    }
}
