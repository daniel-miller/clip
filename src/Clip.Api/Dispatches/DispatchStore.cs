using System.Text.Json;

using Dapper;

using Npgsql;

namespace Clip.Api.Dispatches;

/// <summary>A dispatch as it is stored, with its deliveries counted by status.</summary>
public sealed class DispatchRecord
{
    public Guid DispatchId { get; set; }

    public byte[] RequestHash { get; set; } = [];

    public string? Label { get; set; }

    public string Domain { get; set; } = string.Empty;

    public string? FromName { get; set; }

    public string FromAddress { get; set; } = string.Empty;

    public string? ReplyTo { get; set; }

    public string? SenderAddress { get; set; }

    public string? Tag { get; set; }

    public DateTime? SendAt { get; set; }

    public string State { get; set; } = string.Empty;

    public int DeliveryCount { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? CompletedAt { get; set; }

    public DateTime? HeldAt { get; set; }

    public DateTime? CancelledAt { get; set; }

    public DateTime? SealedAt { get; set; }

    /// <summary>Whether the dispatch carries a subject a recipient can fall back on.</summary>
    public bool HasSubject { get; set; }

    /// <summary>Whether the dispatch carries html or text a recipient can fall back on.</summary>
    public bool HasBody { get; set; }

    /// <summary>A JSON object of status to count, as Postgres aggregated it.</summary>
    public string StatusCounts { get; set; } = "{}";

    public Dictionary<string, int> Deliveries() =>
        JsonSerializer.Deserialize<Dictionary<string, int>>(StatusCounts) ?? [];
}

public sealed class DeliveryRecord
{
    public Guid DeliveryId { get; set; }

    /// <summary>The delivery's place in submission order, and the paging cursor.</summary>
    public long Number { get; set; }

    public string Address { get; set; } = string.Empty;

    public string Status { get; set; } = string.Empty;

    public int Attempts { get; set; }

    public string? Courier { get; set; }

    public string? CourierMessageId { get; set; }

    public string? Error { get; set; }

    public DateTime? SentAt { get; set; }

    public DateTime? SettledAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}

public enum CreateOutcome
{
    /// <summary>The dispatch is new and has been stored.</summary>
    Created,

    /// <summary>The same dispatch was submitted before; nothing was written.</summary>
    Replayed,

    /// <summary>
    /// The id belongs to a dispatch with different content, or to another client's dispatch.
    /// </summary>
    Conflict,

    /// <summary>
    /// A delivery id belongs to a recipient of another dispatch. Nothing was written.
    /// </summary>
    DeliveryTaken
}

/// <param name="Dispatch">
/// The dispatch as it is stored. Null when nothing was written and the dispatch that holds the
/// id is not this client's to see.
/// </param>
/// <param name="TakenDeliveryId">For <see cref="CreateOutcome.DeliveryTaken"/>, one id in use.</param>
public sealed record CreateResult(
    CreateOutcome Outcome, DispatchRecord? Dispatch, Guid? TakenDeliveryId = null);

public partial interface IDispatchStore
{
    /// <summary>
    /// Stores a dispatch. With <paramref name="claimBy"/>, its deliveries are stored already
    /// claimed by that name, so the caller can send them itself and no worker will.
    /// </summary>
    Task<CreateResult> CreateAsync(
        Guid clientId, NewDispatch dispatch, string? claimBy = null, DateTime? now = null,
        CancellationToken ct = default);

    /// <summary>The client's dispatch, or null when it has none by that id.</summary>
    Task<DispatchRecord?> FindAsync(Guid clientId, Guid dispatchId, CancellationToken ct = default);

    /// <summary>
    /// One page of a dispatch's deliveries in the order they were created, or null when the
    /// client has no such dispatch.
    /// </summary>
    Task<IReadOnlyList<DeliveryRecord>?> ListDeliveriesAsync(
        Guid clientId, Guid dispatchId, string? status, long? after, int take,
        CancellationToken ct = default);
}

public sealed partial class DispatchStore : IDispatchStore
{
    // The conflict clause is what makes a submission safe to repeat. A second insert of the
    // same id waits for the first transaction to finish and then writes nothing, so two
    // identical requests arriving together still produce one dispatch.
    private const string InsertDispatchSql = """
        insert into public.dispatch (
            dispatch_id, client_id, dispatch_request_hash, dispatch_label,
            dispatch_domain, dispatch_from_name, dispatch_from_address, dispatch_reply_to,
            dispatch_sender_address, dispatch_tag, dispatch_priority, dispatch_variables,
            dispatch_subject, dispatch_html, dispatch_text, dispatch_send_at,
            dispatch_state, dispatch_delivery_count, dispatch_sealed_at)
        values (
            @dispatchId, @clientId, @hash, @Label,
            @Domain, @FromName, @FromAddress, @ReplyTo,
            @SenderAddress, @Tag, @Priority, @variables::jsonb,
            @Subject, @Html, @Text, @SendAt,
            @state, @count, case when @state = 'ready' then now() end)
        on conflict (dispatch_id) do nothing;
        """;

    // Every delivery in one statement: the rows travel as a single JSON parameter and Postgres
    // unpacks them, so 500 recipients cost one round trip and not 500. They are inserted in
    // the order they were submitted, which is the order delivery_number then records. An id
    // already stored is skipped, which is what lets a batch be sent twice.
    private const string InsertDeliveriesSql = """
        insert into public.delivery (
            delivery_id, dispatch_id, delivery_address, delivery_name,
            delivery_cc, delivery_bcc, delivery_subject, delivery_html, delivery_text,
            delivery_status, delivery_claimed_at, delivery_claimed_by, delivery_attempt_count)
        select
            (r.item ->> 'id')::uuid,
            @dispatchId,
            r.item ->> 'address',
            r.item ->> 'name',
            array(select jsonb_array_elements_text(r.item -> 'cc')),
            array(select jsonb_array_elements_text(r.item -> 'bcc')),
            r.item ->> 'subject',
            r.item ->> 'html',
            r.item ->> 'text',
            case when @claimedBy::varchar is null then 'pending' else 'sending' end,
            @claimedAt::timestamptz,
            @claimedBy::varchar,
            case when @claimedBy::varchar is null then 0 else 1 end
        from jsonb_array_elements(@rows::jsonb) with ordinality as r(item, position)
        order by r.position
        on conflict (delivery_id) do nothing;
        """;

    // Run after InsertDeliveriesSql skipped some rows of a new dispatch. A new dispatch holds
    // nothing yet, so each id that was skipped belongs to a recipient of another dispatch.
    private const string FindTakenDeliverySql = """
        select delivery_id
        from public.delivery
        where delivery_id = any(@ids)
          and dispatch_id <> @dispatchId
        limit 1;
        """;

    private const string SelectDispatchSql = """
        select
            d.dispatch_id              as DispatchId,
            d.dispatch_request_hash    as RequestHash,
            d.dispatch_label           as Label,
            d.dispatch_domain          as Domain,
            d.dispatch_from_name       as FromName,
            d.dispatch_from_address    as FromAddress,
            d.dispatch_reply_to        as ReplyTo,
            d.dispatch_sender_address  as SenderAddress,
            d.dispatch_tag             as Tag,
            d.dispatch_send_at         as SendAt,
            d.dispatch_state           as State,
            d.dispatch_delivery_count  as DeliveryCount,
            d.dispatch_created_at      as CreatedAt,
            d.dispatch_completed_at    as CompletedAt,
            d.dispatch_held_at         as HeldAt,
            d.dispatch_cancelled_at    as CancelledAt,
            d.dispatch_sealed_at       as SealedAt,
            d.dispatch_subject is not null                              as HasSubject,
            (d.dispatch_html is not null or d.dispatch_text is not null) as HasBody,
            (
                select coalesce(jsonb_object_agg(s.delivery_status, s.total), '{}')::text
                from (
                    select delivery_status, count(*) as total
                    from public.delivery
                    where dispatch_id = d.dispatch_id
                    group by delivery_status
                ) s
            )                          as StatusCounts
        from public.dispatch d
        where d.client_id = @clientId
        """;

    // Keyset paging on the delivery number: each page starts after the last row of the one
    // before, so a page costs the same however deep into the dispatch it is.
    private const string SelectDeliveriesSql = """
        select
            delivery_id          as DeliveryId,
            delivery_number      as Number,
            delivery_address     as Address,
            delivery_status              as Status,
            delivery_attempt_count       as Attempts,
            delivery_courier             as Courier,
            delivery_courier_message_id  as CourierMessageId,
            delivery_error               as Error,
            delivery_sent_at             as SentAt,
            delivery_settled_at          as SettledAt,
            delivery_updated_at          as UpdatedAt
        from public.delivery
        where dispatch_id = @dispatchId
          and (@after::bigint is null or delivery_number > @after)
          and (@status::text is null or delivery_status = @status)
        order by delivery_number
        limit @take;
        """;

    private readonly NpgsqlDataSource _dataSource;

    public DispatchStore(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    /// <summary>Deliveries as the one JSON parameter the insert unpacks.</summary>
    private static string Rows(IEnumerable<NewDelivery> deliveries) =>
        JsonSerializer.Serialize(deliveries.Select(x => new
        {
            id = x.DeliveryId,
            address = x.Address,
            name = x.Name,
            cc = x.Cc,
            bcc = x.Bcc,
            subject = x.Subject,
            html = x.Html,
            text = x.Text
        }));

    public async Task<CreateResult> CreateAsync(
        Guid clientId, NewDispatch dispatch, string? claimBy = null, DateTime? now = null,
        CancellationToken ct = default)
    {
        var hash = dispatch.Hash();
        var dispatchId = dispatch.DispatchId;

        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        var parameters = new
        {
            dispatchId,
            clientId,
            hash,
            dispatch.Label,
            dispatch.Domain,
            dispatch.FromName,
            dispatch.FromAddress,
            dispatch.ReplyTo,
            dispatch.SenderAddress,
            dispatch.Tag,
            dispatch.Priority,
            variables = JsonSerializer.Serialize(dispatch.Variables),
            dispatch.Subject,
            dispatch.Html,
            dispatch.Text,
            dispatch.SendAt,
            state = dispatch.Sealed ? DispatchState.Ready : DispatchState.Open,
            count = dispatch.Deliveries.Count
        };

        var inserted = await connection.ExecuteAsync(
            new CommandDefinition(InsertDispatchSql, parameters, transaction, cancellationToken: ct));

        if (inserted == 0)
        {
            await transaction.RollbackAsync(ct);

            // Only this client's dispatch is read back. An id that another client already uses
            // is a conflict as well, and nothing of that client's dispatch is returned.
            var existing = await FindAsync(connection, clientId, dispatchId, ct);
            if (existing is null)
                return new CreateResult(CreateOutcome.Conflict, null);

            var same = existing.RequestHash.AsSpan().SequenceEqual(hash);
            return new CreateResult(same ? CreateOutcome.Replayed : CreateOutcome.Conflict, existing);
        }

        var added = await connection.ExecuteAsync(new CommandDefinition(
            InsertDeliveriesSql,
            new
            {
                dispatchId,
                rows = Rows(dispatch.Deliveries),
                claimedBy = claimBy,
                claimedAt = claimBy is null ? (DateTime?)null : now ?? DateTime.UtcNow
            },
            transaction, cancellationToken: ct));

        // Storing the rest would leave the dispatch short of a recipient, so nothing is stored.
        if (added < dispatch.Deliveries.Count)
        {
            var taken = await connection.ExecuteScalarAsync<Guid?>(new CommandDefinition(
                FindTakenDeliverySql,
                new { dispatchId, ids = dispatch.Deliveries.Select(x => x.DeliveryId).ToArray() },
                transaction, cancellationToken: ct));

            await transaction.RollbackAsync(ct);
            return new CreateResult(CreateOutcome.DeliveryTaken, null, taken);
        }

        await transaction.CommitAsync(ct);

        var created = await FindAsync(connection, clientId, dispatchId, ct);
        return new CreateResult(CreateOutcome.Created, created!);
    }

    public async Task<DispatchRecord?> FindAsync(
        Guid clientId, Guid dispatchId, CancellationToken ct = default)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        return await FindAsync(connection, clientId, dispatchId, ct);
    }

    public async Task<IReadOnlyList<DeliveryRecord>?> ListDeliveriesAsync(
        Guid clientId, Guid dispatchId, string? status, long? after, int take,
        CancellationToken ct = default)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(ct);

        // The dispatch is looked up under the client first. Deliveries carry no client of
        // their own, so this is what keeps one client from reading another's recipients.
        var owned = await connection.ExecuteScalarAsync<bool>(new CommandDefinition(
            "select exists (select 1 from public.dispatch where client_id = @clientId and dispatch_id = @dispatchId);",
            new { clientId, dispatchId }, cancellationToken: ct));

        if (!owned)
            return null;

        var rows = await connection.QueryAsync<DeliveryRecord>(new CommandDefinition(
            SelectDeliveriesSql, new { dispatchId, status, after, take }, cancellationToken: ct));

        return rows.AsList();
    }

    private static Task<DispatchRecord?> FindAsync(
        NpgsqlConnection connection, Guid clientId, Guid dispatchId, CancellationToken ct) =>
        connection.QuerySingleOrDefaultAsync<DispatchRecord>(new CommandDefinition(
            SelectDispatchSql + " and d.dispatch_id = @dispatchId;",
            new { clientId, dispatchId }, cancellationToken: ct));
}
