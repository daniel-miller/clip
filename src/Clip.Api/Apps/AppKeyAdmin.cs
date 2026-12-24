using Dapper;

using Npgsql;

namespace Clip.Api.Apps;

/// <summary>One of an app's keys, as an operator sees it. Never the secret.</summary>
public sealed class AppKeySummary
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

    /// <summary>The app has no key with that prefix.</summary>
    NotFound,

    AlreadyRevoked
}

public enum DeleteKeyOutcome
{
    Deleted,

    /// <summary>The app has no key with that prefix.</summary>
    NotFound,

    /// <summary>The key has not been revoked, so a program may still be using it.</summary>
    StillLive
}

public interface IAppKeyAdmin
{
    /// <summary>An app's keys, live ones first, newest first. Null when there is no such app.</summary>
    Task<IReadOnlyList<AppKeySummary>?> ListAsync(string handle, CancellationToken ct = default);

    /// <summary>
    /// Stores a new key for an app and returns it. Null when there is no such app.
    /// </summary>
    Task<(NewKey Key, AppKeySummary Summary)?> IssueAsync(
        string handle, string label, string environment, CancellationToken ct = default);

    /// <summary>Revokes one of an app's keys. A key of any other app is not found.</summary>
    Task<(RevokeOutcome Outcome, AppKeySummary? Summary)> RevokeAsync(
        string handle, string prefix, CancellationToken ct = default);

    /// <summary>
    /// Removes one of an app's revoked keys for good. A live key is left alone, and a key
    /// of any other app is not found.
    /// </summary>
    Task<DeleteKeyOutcome> DeleteAsync(string handle, string prefix, CancellationToken ct = default);
}

/// <summary>
/// Issuing and revoking app keys, for operators in the web app.
/// </summary>
/// <remarks>
/// A key is refused the moment it is revoked: the authentication handler reads the key's row
/// on every request and nothing holds it in memory.
/// </remarks>
public sealed class AppKeyAdmin(NpgsqlDataSource dataSource) : IAppKeyAdmin
{
    private const string Columns = """
        select
            k.app_key_prefix       as Prefix,
            k.app_key_label        as Label,
            k.app_key_created_at   as CreatedAt,
            k.app_key_last_used_at as LastUsedAt,
            k.app_key_revoked_at   as RevokedAt
        from public.app_key k
        join public.app a on a.app_id = k.app_id
        """;

    private const string ListSql = Columns + """

        where a.app_handle = @handle
        order by (k.app_key_revoked_at is null) desc, k.app_key_created_at desc;
        """;

    private const string FindSql = Columns + """

        where a.app_handle = @handle and k.app_key_prefix = @prefix;
        """;

    private const string IssueSql = """
        insert into public.app_key (app_id, app_key_prefix, app_key_hash, app_key_label)
        select a.app_id, @prefix, @hash, @label
        from public.app a
        where a.app_handle = @handle
        returning
            app_key_prefix       as Prefix,
            app_key_label        as Label,
            app_key_created_at   as CreatedAt,
            app_key_last_used_at as LastUsedAt,
            app_key_revoked_at   as RevokedAt;
        """;

    // Only this app's key, and only a live one.
    private const string RevokeSql = """
        update public.app_key k
        set app_key_revoked_at = now()
        from public.app a
        where a.app_id = k.app_id
          and a.app_handle = @handle
          and k.app_key_prefix = @prefix
          and k.app_key_revoked_at is null;
        """;

    // Only this app's key, and only a revoked one: nothing a program can still present.
    private const string DeleteSql = """
        delete from public.app_key k
        using public.app a
        where a.app_id = k.app_id
          and a.app_handle = @handle
          and k.app_key_prefix = @prefix
          and k.app_key_revoked_at is not null;
        """;

    public async Task<IReadOnlyList<AppKeySummary>?> ListAsync(string handle, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        if (!await AppExists(connection, handle, ct))
            return null;

        return (await connection.QueryAsync<AppKeySummary>(new CommandDefinition(
            ListSql, new { handle }, cancellationToken: ct))).AsList();
    }

    public async Task<(NewKey Key, AppKeySummary Summary)?> IssueAsync(
        string handle, string label, string environment, CancellationToken ct = default)
    {
        var key = AppKey.Issue(environment);

        await using var connection = await dataSource.OpenConnectionAsync(ct);

        var summary = await connection.QuerySingleOrDefaultAsync<AppKeySummary>(new CommandDefinition(
            IssueSql, new { handle, prefix = key.Prefix, hash = key.Hash, label }, cancellationToken: ct));

        return summary is null ? null : (key, summary);
    }

    public async Task<(RevokeOutcome Outcome, AppKeySummary? Summary)> RevokeAsync(
        string handle, string prefix, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        var revoked = await connection.ExecuteAsync(new CommandDefinition(
            RevokeSql, new { handle, prefix }, cancellationToken: ct));

        var summary = await connection.QuerySingleOrDefaultAsync<AppKeySummary>(new CommandDefinition(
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

        var remaining = await connection.QuerySingleOrDefaultAsync<AppKeySummary>(new CommandDefinition(
            FindSql, new { handle, prefix }, cancellationToken: ct));

        return remaining is null ? DeleteKeyOutcome.NotFound : DeleteKeyOutcome.StillLive;
    }

    private static Task<bool> AppExists(NpgsqlConnection connection, string handle, CancellationToken ct) =>
        connection.ExecuteScalarAsync<bool>(new CommandDefinition(
            "select exists (select 1 from public.app where app_handle = @handle);",
            new { handle }, cancellationToken: ct));
}
