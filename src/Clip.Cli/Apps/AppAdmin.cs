using System.Security.Cryptography;
using System.Text;

using Dapper;

using Npgsql;

namespace Clip.Cli.Apps;

/// <summary>
/// A key as it is handed to the person who asked for it. <see cref="Value"/> exists only
/// here: the database keeps the prefix and a hash of the secret.
/// </summary>
internal sealed record IssuedKey(string Value, string Prefix);

/// <summary>
/// Creates apps, issues and revokes their keys, and grants sending domains.
/// </summary>
/// <remarks>
/// This lives in the CLI because there is no operator sign-in yet, and a person with a
/// connection string to the database is already trusted with everything in it. The key format
/// (<c>clip_{environment}_{prefix}_{secret}</c>, SHA-256 of the secret stored) is the one
/// Clip.Api's AppKey parses; the two share the format and no code, and
/// AppKeyDatabaseTests fails if they drift.
/// </remarks>
internal sealed class AppAdmin
{
    private readonly string _connectionString;

    public AppAdmin(string connectionString) => _connectionString = connectionString;

    public Guid AddApp(string handle, string name)
    {
        using var connection = Open();
        return connection.ExecuteScalar<Guid>(
            """
            insert into public.app (app_handle, app_name)
            values (@handle, @name)
            returning app_id;
            """,
            new { handle, name });
    }

    public IssuedKey AddKey(string handle, string environment, string? label)
    {
        using var connection = Open();
        var appId = RequireApp(connection, handle);

        var prefix = RandomHex(6);
        var secret = RandomHex(32);

        connection.Execute(
            """
            insert into public.app_key (app_id, app_key_prefix, app_key_hash, app_key_label)
            values (@appId, @prefix, @hash, @label);
            """,
            new { appId, prefix, hash = SHA256.HashData(Encoding.UTF8.GetBytes(secret)), label });

        return new IssuedKey($"clip_{environment}_{prefix}_{secret}", prefix);
    }

    /// <summary>
    /// Revokes the key with this prefix. False when no live key has it.
    /// </summary>
    public bool RevokeKey(string prefix)
    {
        using var connection = Open();
        var revoked = connection.Execute(
            """
            update public.app_key
            set app_key_revoked_at = now()
            where app_key_prefix = @prefix and app_key_revoked_at is null;
            """,
            new { prefix });
        return revoked == 1;
    }

    /// <summary>
    /// Grants a sending domain. False when the app already had it.
    /// </summary>
    public bool AddDomain(string handle, string domain)
    {
        using var connection = Open();
        var appId = RequireApp(connection, handle);

        var added = connection.Execute(
            """
            insert into public.app_domain (app_id, app_domain_name)
            values (@appId, @domain)
            on conflict do nothing;
            """,
            new { appId, domain = domain.Trim().ToLowerInvariant() });
        return added == 1;
    }

    private NpgsqlConnection Open()
    {
        var connection = new NpgsqlConnection(_connectionString);
        connection.Open();
        return connection;
    }

    private static Guid RequireApp(NpgsqlConnection connection, string handle)
    {
        var appId = connection.ExecuteScalar<Guid?>(
            "select app_id from public.app where app_handle = @handle;", new { handle });

        return appId ?? throw new InvalidOperationException($"No app has the handle '{handle}'.");
    }

    private static string RandomHex(int bytes) =>
        Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(bytes));
}
