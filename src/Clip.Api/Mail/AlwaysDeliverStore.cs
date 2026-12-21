using Dapper;

using Npgsql;

namespace Clip.Api.Mail;

/// <summary>One change made in the web app to a client's always-deliver rules.</summary>
/// <param name="Client">The client's handle as it is now.</param>
/// <param name="Tag">The tag, as it was written when the change was made.</param>
/// <param name="IsAdded">
/// True when the tag is added to the client's rules, false when it is one of configuration's
/// taken away.
/// </param>
/// <param name="ChangedBy">Who made the change, as <c>operator/address</c>.</param>
/// <param name="ChangedAt">When, in UTC.</param>
public sealed record AlwaysDeliverChange(
    string Client, string Tag, bool IsAdded, string ChangedBy, DateTime ChangedAt);

public interface IAlwaysDeliverStore
{
    /// <summary>Every client's changes, or one client's when a handle is given.</summary>
    Task<IReadOnlyList<AlwaysDeliverChange>> ListAsync(string? client = null, CancellationToken ct = default);

    /// <summary>
    /// Makes one client's changes these, and no others. A change already there keeps who made it
    /// and when. False when no client has the handle.
    /// </summary>
    Task<bool> ReplaceAsync(
        string client, IReadOnlyList<(string Tag, bool IsAdded)> changes, string by, DateTime at,
        CancellationToken ct = default);
}

/// <summary>
/// The <c>client_always_deliver</c> table. It holds what was changed and knows nothing of
/// configuration: <see cref="AlwaysDeliverRules"/> puts the two together.
/// </summary>
public sealed class AlwaysDeliverStore(NpgsqlDataSource dataSource) : IAlwaysDeliverStore
{
    private const string ListSql = """
        select c.client_handle as Client,
               a.client_always_deliver_tag as Tag,
               a.client_always_deliver_is_added as IsAdded,
               a.client_always_deliver_changed_by as ChangedBy,
               a.client_always_deliver_changed_at as ChangedAt
        from public.client_always_deliver a
        join public.client c on c.client_id = a.client_id
        where @client::text is null or c.client_handle = @client
        order by c.client_handle, lower(a.client_always_deliver_tag);
        """;

    private const string ClientSql = """
        select client_id from public.client where client_handle = @client;
        """;

    // A row whose tag is to be kept but now means the opposite is removed here and written
    // again below, so who made the change is the person making this one.
    private const string RemoveSql = """
        delete from public.client_always_deliver a
        where a.client_id = @clientId
          and not exists (
              select 1
              from unnest(@tags::text[], @added::boolean[]) as n(tag, is_added)
              where lower(n.tag) = lower(a.client_always_deliver_tag)
                and n.is_added = a.client_always_deliver_is_added);
        """;

    private const string AddSql = """
        insert into public.client_always_deliver (
            client_id, client_always_deliver_tag, client_always_deliver_is_added,
            client_always_deliver_changed_by, client_always_deliver_changed_at)
        select @clientId, n.tag, n.is_added, @by, @at
        from unnest(@tags::text[], @added::boolean[]) as n(tag, is_added)
        on conflict (client_id, lower(client_always_deliver_tag)) do nothing;
        """;

    public async Task<IReadOnlyList<AlwaysDeliverChange>> ListAsync(
        string? client = null, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        var rows = await connection.QueryAsync<Row>(
            new CommandDefinition(ListSql, new { client }, cancellationToken: ct));

        return
        [
            .. rows.Select(x => new AlwaysDeliverChange(
                x.Client, x.Tag, x.IsAdded, x.ChangedBy, DateTime.SpecifyKind(x.ChangedAt, DateTimeKind.Utc)))
        ];
    }

    public async Task<bool> ReplaceAsync(
        string client, IReadOnlyList<(string Tag, bool IsAdded)> changes, string by, DateTime at,
        CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        var clientId = await connection.ExecuteScalarAsync<Guid?>(
            new CommandDefinition(ClientSql, new { client }, transaction, cancellationToken: ct));

        if (clientId is null)
            return false;

        var values = new
        {
            clientId,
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
        public string Client { get; set; } = string.Empty;

        public string Tag { get; set; } = string.Empty;

        public bool IsAdded { get; set; }

        public string ChangedBy { get; set; } = string.Empty;

        public DateTime ChangedAt { get; set; }
    }
}
