namespace Clip.Api.Tests;

/// <summary>
/// Applies every file in db/migrations, in order, to a throwaway database through the real
/// MigrationRunner - the same path <c>Clip.Cli migrate</c> and
/// <c>tools/restore-database.ps1</c> take. A migration that only fails when it runs fails here,
/// in a test, and not during a restore or a deploy.
/// </summary>
public sealed class MigrationsEndToEndTests
{
    [Fact]
    public void Every_migration_applies_cleanly_to_a_fresh_database()
    {
        using var database = ThrowawayDatabase.TryCreate();
        if (database is null) return;

        // A fresh database has every migration to apply; the whole set runs or the test fails
        // with the offending file's error.
        var applied = database.Migrate();
        var files = Directory.GetFiles(ThrowawayDatabase.MigrationsDirectory(), "*.sql");
        Assert.Equal(files.Length, applied.Count);

        // The second run is a no-op: the tracking table records what the first applied.
        Assert.Empty(database.Migrate());
    }
}
