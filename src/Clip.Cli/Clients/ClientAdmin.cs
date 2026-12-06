using System.Security.Cryptography;
using System.Text;

using Dapper;

using Npgsql;

namespace Clip.Cli.Clients;

/// <summary>
/// A key as it is handed to the person who asked for it. <see cref="Value"/> exists only
/// here: the database keeps the prefix and a hash of the secret.
/// </summary>
internal sealed record IssuedKey(string Value, string Prefix);

/// <summary>
/// Creates clients, issues and revokes their keys, and grants sending domains.
/// </summary>
/// <remarks>
/// This lives in the CLI because there is no operator sign-in yet, and a person with a
/// connection string to the database is already trusted with everything in it. The key format
/// (<c>clip_{environment}_{prefix}_{secret}</c>, SHA-256 of the secret stored) is the one
/// Clip.Api's ClientKey parses; the two share the format and no code, and
/// ClientKeyDatabaseTests fails if they drift.
/// </remarks>
internal sealed class ClientAdmin
{
    private readonly string _connectionString;

    public ClientAdmin(string connectionString) => _connectionString = connectionString;

    public Guid AddClient(string handle, string name)
    {
        using var connection = Open();
        return connection.ExecuteScalar<Guid>(
            """
            insert into public.client (client_handle, client_name)
            values (@handle, @name)
            returning client_id;
            """,
            new { handle, name });
    }

    public IssuedKey AddKey(string handle, string environment, string? label)
    {
        using var connection = Open();
        var clientId = RequireClient(connection, handle);

        var prefix = RandomHex(6);
        var secret = RandomHex(32);

        connection.Execute(
            """
            insert into public.client_key (client_id, client_key_prefix, client_key_hash, client_key_label)
            values (@clientId, @prefix, @hash, @label);
            """,
            new { clientId, prefix, hash = SHA256.HashData(Encoding.UTF8.GetBytes(secret)), label });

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
            update public.client_key
            set client_key_revoked_at = now()
            where client_key_prefix = @prefix and client_key_revoked_at is null;
            """,
            new { prefix });
        return revoked == 1;
    }

    /// <summary>
    /// Grants a sending domain. False when the client already had it.
    /// </summary>
    public bool AddDomain(string handle, string domain)
    {
        using var connection = Open();
        var clientId = RequireClient(connection, handle);

        var added = connection.Execute(
            """
            insert into public.client_domain (client_id, client_domain_name)
            values (@clientId, @domain)
            on conflict do nothing;
            """,
            new { clientId, domain = domain.Trim().ToLowerInvariant() });
        return added == 1;
    }

    private NpgsqlConnection Open()
    {
        var connection = new NpgsqlConnection(_connectionString);
        connection.Open();
        return connection;
    }

    private static Guid RequireClient(NpgsqlConnection connection, string handle)
    {
        var clientId = connection.ExecuteScalar<Guid?>(
            "select client_id from public.client where client_handle = @handle;", new { handle });

        return clientId ?? throw new InvalidOperationException($"No client has the handle '{handle}'.");
    }

    private static string RandomHex(int bytes) =>
        Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(bytes));
}
