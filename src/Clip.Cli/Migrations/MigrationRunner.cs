using Dapper;

using Npgsql;

namespace Clip.Cli.Migrations;

/// <summary>
/// Applies pending raw-SQL migrations from the migrations directory. Tracks applied files in
/// the migration table. Files run in filename order, each inside its own transaction, so a
/// file that fails leaves no half-applied change and no tracking row.
/// </summary>
internal sealed class MigrationRunner
{
    // The primary key is named rather than left to Postgres, so the tracking table carries
    // the same pk_<table> form as the tables the migrations create.
    private const string EnsureTableSql = @"
        create table if not exists public.migration (
            filename    text         not null,
            applied_at  timestamptz  not null default now(),
            constraint pk_migration primary key (filename)
        );";

    private const string SelectAppliedSql = "select filename from public.migration;";

    private const string InsertAppliedSql = "insert into public.migration (filename) values (@filename);";

    private readonly string _connectionString;
    private readonly string _migrationsDirectory;

    public MigrationRunner(string connectionString, string migrationsDirectory)
    {
        _connectionString = connectionString;
        _migrationsDirectory = migrationsDirectory;
    }

    public IReadOnlyList<string> Apply()
    {
        if (!Directory.Exists(_migrationsDirectory))
            throw new DirectoryNotFoundException("Migrations directory not found: " + _migrationsDirectory);

        var files = Directory.GetFiles(_migrationsDirectory, "*.sql")
            .OrderBy(Path.GetFileName, StringComparer.Ordinal)
            .ToList();

        var applied = new List<string>();

        using var connection = new NpgsqlConnection(_connectionString);
        connection.Open();

        connection.Execute(EnsureTableSql);

        var alreadyApplied = new HashSet<string>(
            connection.Query<string>(SelectAppliedSql),
            StringComparer.OrdinalIgnoreCase);

        foreach (var file in files)
        {
            var filename = Path.GetFileName(file);
            if (alreadyApplied.Contains(filename)) continue;

            var sql = File.ReadAllText(file);

            using var transaction = connection.BeginTransaction();
            connection.Execute(sql, transaction: transaction);
            connection.Execute(InsertAppliedSql, new { filename }, transaction);
            transaction.Commit();

            applied.Add(filename);
        }

        return applied;
    }
}
