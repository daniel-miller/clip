using Dapper;

using Npgsql;

namespace Clip.Api.Mail;

/// <summary>One change made in the web app to an app's always-deliver rules.</summary>
/// <param name="App">The app's handle as it is now.</param>
/// <param name="Tag">The tag, as it was written when the change was made.</param>
/// <param name="IsAdded">
/// True when the tag is added to the app's rules, false when it is one of configuration's
/// taken away.
/// </param>
/// <param name="ChangedBy">Who made the change, as <c>operator/address</c>.</param>
/// <param name="ChangedAt">When, in UTC.</param>
public sealed record AlwaysDeliverChange(
    string App, string Tag, bool IsAdded, string ChangedBy, DateTime ChangedAt);

public interface IAlwaysDeliverStore
{
    /// <summary>Every app's changes, or one app's when a handle is given.</summary>
    Task<IReadOnlyList<AlwaysDeliverChange>> ListAsync(string? app = null, CancellationToken ct = default);

    /// <summary>
    /// Makes one app's changes these, and no others. A change already there keeps who made it
    /// and when. False when no app has the handle.
    /// </summary>
    Task<bool> ReplaceAsync(
        string app, IReadOnlyList<(string Tag, bool IsAdded)> changes, string by, DateTime at,
        CancellationToken ct = default);
}

/// <summary>
/// The <c>app_always_deliver</c> table. It holds what was changed and knows nothing of
/// configuration: <see cref="AlwaysDeliverRules"/> puts the two together.
/// </summary>
public sealed class AlwaysDeliverStore(NpgsqlDataSource dataSource) : IAlwaysDeliverStore
{
    private const string ListSql = """
        select c.app_handle as App,
               a.app_always_deliver_tag as Tag,
               a.app_always_deliver_is_added as IsAdded,
               a.app_always_deliver_changed_by as ChangedBy,
               a.app_always_deliver_changed_at as ChangedAt
        from public.app_always_deliver a
        join public.app c on c.app_id = a.app_id
        where @app::text is null or c.app_handle = @app
        order by c.app_handle, lower(a.app_always_deliver_tag);
        """;

    private const string AppSql = """
        select app_id from public.app where app_handle = @app;
        """;

    // A row whose tag is to be kept but now means the opposite is removed here and written
    // again below, so who made the change is the person making this one.
    private const string RemoveSql = """
        delete from public.app_always_deliver a
        where a.app_id = @appId
          and not exists (
              select 1
              from unnest(@tags::text[], @added::boolean[]) as n(tag, is_added)
              where lower(n.tag) = lower(a.app_always_deliver_tag)
                and n.is_added = a.app_always_deliver_is_added);
        """;

    private const string AddSql = """
        insert into public.app_always_deliver (
            app_id, app_always_deliver_tag, app_always_deliver_is_added,
            app_always_deliver_changed_by, app_always_deliver_changed_at)
        select @appId, n.tag, n.is_added, @by, @at
        from unnest(@tags::text[], @added::boolean[]) as n(tag, is_added)
        on conflict (app_id, lower(app_always_deliver_tag)) do nothing;
        """;

    public async Task<IReadOnlyList<AlwaysDeliverChange>> ListAsync(
        string? app = null, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        var rows = await connection.QueryAsync<Row>(
            new CommandDefinition(ListSql, new { app }, cancellationToken: ct));

        return
        [
            .. rows.Select(x => new AlwaysDeliverChange(
                x.App, x.Tag, x.IsAdded, x.ChangedBy, DateTime.SpecifyKind(x.ChangedAt, DateTimeKind.Utc)))
        ];
    }

    public async Task<bool> ReplaceAsync(
        string app, IReadOnlyList<(string Tag, bool IsAdded)> changes, string by, DateTime at,
        CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        var appId = await connection.ExecuteScalarAsync<Guid?>(
            new CommandDefinition(AppSql, new { app }, transaction, cancellationToken: ct));

        if (appId is null)
            return false;

        var values = new
        {
            appId,
            tags = changes.Select(x => x.Tag).ToArray(),
            added = changes.Select(x => x.IsAdded).ToArray(),
            by,
            at
        };

        await connection.ExecuteAsync(new CommandDefinition(RemoveSql, values, transaction, cancellationToken: ct));
        await connection.ExecuteAsync(new CommandDefinition(AddSql, values, transaction, cancellationToken: ct));

        await transaction.CommitAsync(ct);

        return true;
    }

    private sealed class Row
    {
        public string App { get; set; } = string.Empty;

        public string Tag { get; set; } = string.Empty;

        public bool IsAdded { get; set; }

        public string ChangedBy { get; set; } = string.Empty;

        public DateTime ChangedAt { get; set; }
    }
}
