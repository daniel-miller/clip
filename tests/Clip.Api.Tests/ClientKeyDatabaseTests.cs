using Clip.Api.Clients;
using Clip.Cli.Clients;

using Npgsql;

namespace Clip.Api.Tests;

/// <summary>
/// The seam between the two programs: Clip.Cli issues a key, and Clip.Api's own store and
/// parser have to accept it. They share a key format and a table and no code, which is where
/// a change to one silently breaks the other.
/// </summary>
public sealed class ClientKeyDatabaseTests
{
    [Fact]
    public async Task A_key_issued_by_the_cli_is_accepted_by_the_api()
    {
        using var database = ThrowawayDatabase.TryCreate();
        if (database is null) return;
        database.Migrate();

        var admin = new ClientAdmin(database.ConnectionString);
        admin.AddClient("mailer", "Globex Mail");
        Assert.True(admin.AddDomain("mailer", "MG.Globex.example"));
        Assert.False(admin.AddDomain("mailer", "mg.globex.example"));
        admin.AddDomain("mailer", "globexmail.example");

        var issued = admin.AddKey("mailer", "local", "test run");

        Assert.True(ClientKey.TryParse(issued.Value, out var prefix, out var secret));
        Assert.Equal(issued.Prefix, prefix);

        await using var dataSource = NpgsqlDataSource.Create(database.ConnectionString);
        var store = new ClientKeyStore(dataSource);

        var record = await store.FindAsync(prefix);

        Assert.NotNull(record);
        Assert.True(ClientKey.Matches(secret, record.Hash));
        Assert.Equal("mailer", record.ClientHandle);
        Assert.Equal("Globex Mail", record.ClientName);
        Assert.True(record.ClientIsEnabled);
        Assert.Null(record.RevokedAt);
        Assert.Equal(["globexmail.example", "mg.globex.example"], record.Domains);

        // Touching twice in a row writes once: the second falls inside the one-minute window.
        await store.TouchAsync(record.KeyId);
        var firstUse = await LastUsedAsync(dataSource, record.KeyId);
        await store.TouchAsync(record.KeyId);
        Assert.NotNull(firstUse);
        Assert.Equal(firstUse, await LastUsedAsync(dataSource, record.KeyId));

        // Revoking is seen by the next lookup, and cannot be done twice.
        Assert.True(admin.RevokeKey(prefix));
        Assert.False(admin.RevokeKey(prefix));
        Assert.NotNull((await store.FindAsync(prefix))!.RevokedAt);

        Assert.Null(await store.FindAsync("ffffffffffff"));
    }

    [Fact]
    public void A_key_cannot_be_issued_for_a_client_that_does_not_exist()
    {
        using var database = ThrowawayDatabase.TryCreate();
        if (database is null) return;
        database.Migrate();

        var admin = new ClientAdmin(database.ConnectionString);

        var error = Assert.Throws<InvalidOperationException>(() => admin.AddKey("nobody", "local", null));
        Assert.Contains("nobody", error.Message);
    }

    private static async Task<DateTime?> LastUsedAsync(NpgsqlDataSource dataSource, Guid keyId)
    {
        await using var command = dataSource.CreateCommand(
            "select client_key_last_used_at from public.client_key where client_key_id = $1;");
        command.Parameters.AddWithValue(keyId);
        return await command.ExecuteScalarAsync() as DateTime?;
    }
}
