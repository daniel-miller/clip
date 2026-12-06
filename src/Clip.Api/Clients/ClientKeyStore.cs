using Dapper;

using Npgsql;

namespace Clip.Api.Clients;

/// <summary>
/// One key and the client it belongs to, as the authentication handler needs them.
/// </summary>
public sealed class ClientKeyRecord
{
    public Guid KeyId { get; set; }

    public string Prefix { get; set; } = string.Empty;

    public byte[] Hash { get; set; } = [];

    public DateTimeOffset? RevokedAt { get; set; }

    public Guid ClientId { get; set; }

    public string ClientHandle { get; set; } = string.Empty;

    public string ClientName { get; set; } = string.Empty;

    public bool ClientIsEnabled { get; set; }

    public string[] Domains { get; set; } = [];
}

public interface IClientKeyStore
{
    /// <summary>
    /// The key with this prefix, or null. Revoked keys and disabled clients are returned too:
    /// refusing them is the caller's decision, so it is made in one place.
    /// </summary>
    Task<ClientKeyRecord?> FindAsync(string prefix, CancellationToken ct = default);

    /// <summary>
    /// Records that the key was just used, at most once a minute.
    /// </summary>
    Task TouchAsync(Guid keyId, CancellationToken ct = default);
}

public sealed class ClientKeyStore : IClientKeyStore
{
    // One row per key: the client's domains are folded into an array so the handler makes a
    // single read per request.
    private const string FindSql = """
        select
            k.client_key_id          as KeyId,
            k.client_key_prefix      as Prefix,
            k.client_key_hash        as Hash,
            k.client_key_revoked_at  as RevokedAt,
            c.client_id              as ClientId,
            c.client_handle          as ClientHandle,
            c.client_name            as ClientName,
            c.client_is_enabled      as ClientIsEnabled,
            array(
                select d.client_domain_name
                from public.client_domain d
                where d.client_id = c.client_id
                order by d.client_domain_name
            )                        as Domains
        from public.client_key k
        join public.client c on c.client_id = k.client_id
        where k.client_key_prefix = @prefix;
        """;

    private const string TouchSql = """
        update public.client_key
        set client_key_last_used_at = now()
        where client_key_id = @keyId
          and (client_key_last_used_at is null
               or client_key_last_used_at < now() - interval '1 minute');
        """;

    private readonly NpgsqlDataSource _dataSource;

    public ClientKeyStore(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    public async Task<ClientKeyRecord?> FindAsync(string prefix, CancellationToken ct = default)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        return await connection.QuerySingleOrDefaultAsync<ClientKeyRecord>(
            new CommandDefinition(FindSql, new { prefix }, cancellationToken: ct));
    }

    public async Task TouchAsync(Guid keyId, CancellationToken ct = default)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        await connection.ExecuteAsync(
            new CommandDefinition(TouchSql, new { keyId }, cancellationToken: ct));
    }
}
