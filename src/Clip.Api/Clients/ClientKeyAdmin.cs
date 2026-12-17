using Dapper;

using Npgsql;

namespace Clip.Api.Clients;

/// <summary>One of a client's keys, as an operator sees it. Never the secret.</summary>
public sealed class ClientKeySummary
{
    public string Prefix { get; set; } = string.Empty;

    public string? Label { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? LastUsedAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }
}

public enum RevokeOutcome
{
    Revoked,

    /// <summary>The client has no key with that prefix.</summary>
    NotFound,

    AlreadyRevoked
}

public enum DeleteKeyOutcome
{
    Deleted,

    /// <summary>The client has no key with that prefix.</summary>
    NotFound,

    /// <summary>The key has not been revoked, so a program may still be using it.</summary>
    StillLive
}

public interface IClientKeyAdmin
{
    /// <summary>A client's keys, live ones first, newest first. Null when there is no such client.</summary>
    Task<IReadOnlyList<ClientKeySummary>?> ListAsync(string handle, CancellationToken ct = default);

    /// <summary>
    /// Stores a new key for a client and returns it. Null when there is no such client.
    /// </summary>
    Task<(NewKey Key, ClientKeySummary Summary)?> IssueAsync(
        string handle, string label, string environment, CancellationToken ct = default);

    /// <summary>Revokes one of a client's keys. A key of any other client is not found.</summary>
    Task<(RevokeOutcome Outcome, ClientKeySummary? Summary)> RevokeAsync(
        string handle, string prefix, CancellationToken ct = default);

    /// <summary>
    /// Removes one of a client's revoked keys for good. A live key is left alone, and a key
    /// of any other client is not found.
    /// </summary>
    Task<DeleteKeyOutcome> DeleteAsync(string handle, string prefix, CancellationToken ct = default);
}

/// <summary>
/// Issuing and revoking client keys, for operators in the web app.
/// </summary>
/// <remarks>
/// A key is refused the moment it is revoked: the authentication handler reads the key's row
/// on every request and nothing holds it in memory.
/// </remarks>
public sealed class ClientKeyAdmin(NpgsqlDataSource dataSource) : IClientKeyAdmin
{
    private const string Columns = """
        select
            k.client_key_prefix       as Prefix,
            k.client_key_label        as Label,
            k.client_key_created_at   as CreatedAt,
            k.client_key_last_used_at as LastUsedAt,
            k.client_key_revoked_at   as RevokedAt
        from public.client_key k
        join public.client c on c.client_id = k.client_id
        """;

    private const string ListSql = Columns + """

        where c.client_handle = @handle
        order by (k.client_key_revoked_at is null) desc, k.client_key_created_at desc;
        """;

    private const string FindSql = Columns + """

        where c.client_handle = @handle and k.client_key_prefix = @prefix;
        """;

    private const string IssueSql = """
        insert into public.client_key (client_id, client_key_prefix, client_key_hash, client_key_label)
        select c.client_id, @prefix, @hash, @label
        from public.client c
        where c.client_handle = @handle
        returning
            client_key_prefix       as Prefix,
            client_key_label        as Label,
            client_key_created_at   as CreatedAt,
            client_key_last_used_at as LastUsedAt,
            client_key_revoked_at   as RevokedAt;
        """;

    // Only this client's key, and only a live one.
    private const string RevokeSql = """
        update public.client_key k
        set client_key_revoked_at = now()
        from public.client c
        where c.client_id = k.client_id
          and c.client_handle = @handle
          and k.client_key_prefix = @prefix
          and k.client_key_revoked_at is null;
        """;

    // Only this client's key, and only a revoked one: nothing a program can still present.
    private const string DeleteSql = """
        delete from public.client_key k
        using public.client c
        where c.client_id = k.client_id
          and c.client_handle = @handle
          and k.client_key_prefix = @prefix
          and k.client_key_revoked_at is not null;
        """;

    public async Task<IReadOnlyList<ClientKeySummary>?> ListAsync(string handle, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        if (!await ClientExists(connection, handle, ct))
            return null;

        return (await connection.QueryAsync<ClientKeySummary>(new CommandDefinition(
            ListSql, new { handle }, cancellationToken: ct))).AsList();
    }

    public async Task<(NewKey Key, ClientKeySummary Summary)?> IssueAsync(
        string handle, string label, string environment, CancellationToken ct = default)
    {
        var key = ClientKey.Issue(environment);

        await using var connection = await dataSource.OpenConnectionAsync(ct);

        var summary = await connection.QuerySingleOrDefaultAsync<ClientKeySummary>(new CommandDefinition(
            IssueSql, new { handle, prefix = key.Prefix, hash = key.Hash, label }, cancellationToken: ct));

        return summary is null ? null : (key, summary);
    }

    public async Task<(RevokeOutcome Outcome, ClientKeySummary? Summary)> RevokeAsync(
        string handle, string prefix, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        var revoked = await connection.ExecuteAsync(new CommandDefinition(
            RevokeSql, new { handle, prefix }, cancellationToken: ct));

        var summary = await connection.QuerySingleOrDefaultAsync<ClientKeySummary>(new CommandDefinition(
            FindSql, new { handle, prefix }, cancellationToken: ct));

        if (summary is null)
            return (RevokeOutcome.NotFound, null);

        return (revoked == 1 ? RevokeOutcome.Revoked : RevokeOutcome.AlreadyRevoked, summary);
    }

    public async Task<DeleteKeyOutcome> DeleteAsync(string handle, string prefix, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        var deleted = await connection.ExecuteAsync(new CommandDefinition(
            DeleteSql, new { handle, prefix }, cancellationToken: ct));

        if (deleted == 1)
            return DeleteKeyOutcome.Deleted;

        var remaining = await connection.QuerySingleOrDefaultAsync<ClientKeySummary>(new CommandDefinition(
            FindSql, new { handle, prefix }, cancellationToken: ct));

        return remaining is null ? DeleteKeyOutcome.NotFound : DeleteKeyOutcome.StillLive;
    }

    private static Task<bool> ClientExists(NpgsqlConnection connection, string handle, CancellationToken ct) =>
        connection.ExecuteScalarAsync<bool>(new CommandDefinition(
            "select exists (select 1 from public.client where client_handle = @handle);",
            new { handle }, cancellationToken: ct));
}
