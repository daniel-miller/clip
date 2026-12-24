using Dapper;

using Npgsql;

namespace Clip.Api.Apps;

/// <summary>
/// One key and the app it belongs to, as the authentication handler needs them.
/// </summary>
public sealed class AppKeyRecord
{
    public Guid KeyId { get; set; }

    public string Prefix { get; set; } = string.Empty;

    public byte[] Hash { get; set; } = [];

    public DateTimeOffset? RevokedAt { get; set; }

    public Guid AppId { get; set; }

    public string AppHandle { get; set; } = string.Empty;

    public string AppName { get; set; } = string.Empty;

    public bool AppIsEnabled { get; set; }

    public string[] Domains { get; set; } = [];
}

public interface IAppKeyStore
{
    /// <summary>
    /// The key with this prefix, or null. Revoked keys and disabled apps are returned too:
    /// refusing them is the caller's decision, so it is made in one place.
    /// </summary>
    Task<AppKeyRecord?> FindAsync(string prefix, CancellationToken ct = default);

    /// <summary>
    /// Records that the key was just used, at most once a minute.
    /// </summary>
    Task TouchAsync(Guid keyId, CancellationToken ct = default);
}

public sealed class AppKeyStore : IAppKeyStore
{
    // One row per key: the app's domains are folded into an array so the handler makes a
    // single read per request.
    private const string FindSql = """
        select
            k.app_key_id          as KeyId,
            k.app_key_prefix      as Prefix,
            k.app_key_hash        as Hash,
            k.app_key_revoked_at  as RevokedAt,
            a.app_id              as AppId,
            a.app_handle          as AppHandle,
            a.app_name            as AppName,
            a.app_is_enabled      as AppIsEnabled,
            array(
                select d.app_domain_name
                from public.app_domain d
                where d.app_id = a.app_id
                order by d.app_domain_name
            )                        as Domains
        from public.app_key k
        join public.app a on a.app_id = k.app_id
        where k.app_key_prefix = @prefix;
        """;

    private const string TouchSql = """
        update public.app_key
        set app_key_last_used_at = now()
        where app_key_id = @keyId
          and (app_key_last_used_at is null
               or app_key_last_used_at < now() - interval '1 minute');
        """;

    private readonly NpgsqlDataSource _dataSource;

    public AppKeyStore(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    public async Task<AppKeyRecord?> FindAsync(string prefix, CancellationToken ct = default)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        return await connection.QuerySingleOrDefaultAsync<AppKeyRecord>(
            new CommandDefinition(FindSql, new { prefix }, cancellationToken: ct));
    }

    public async Task TouchAsync(Guid keyId, CancellationToken ct = default)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        await connection.ExecuteAsync(
            new CommandDefinition(TouchSql, new { keyId }, cancellationToken: ct));
    }
}
