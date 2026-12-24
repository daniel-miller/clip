using System.Text.Json;

using Dapper;

using Npgsql;

namespace Clip.Api.Mailouts;

/// <summary>A mailout as it is stored, with its deliveries counted by status.</summary>
public sealed class MailoutRecord
{
    public Guid MailoutId { get; set; }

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

    /// <summary>Whether the mailout carries a subject a recipient can fall back on.</summary>
    public bool HasSubject { get; set; }

    /// <summary>Whether the mailout carries html or text a recipient can fall back on.</summary>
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
    /// <summary>The mailout is new and has been stored.</summary>
    Created,

    /// <summary>The same mailout was submitted before; nothing was written.</summary>
    Replayed,

    /// <summary>
    /// The id belongs to a mailout with different content, or to another app's mailout.
    /// </summary>
    Conflict,

    /// <summary>
    /// A delivery id belongs to a recipient of another mailout. Nothing was written.
    /// </summary>
    DeliveryTaken
}

/// <param name="Mailout">
/// The mailout as it is stored. Null when nothing was written and the mailout that holds the
/// id is not this app's to see.
/// </param>
/// <param name="TakenDeliveryId">For <see cref="CreateOutcome.DeliveryTaken"/>, one id in use.</param>
public sealed record CreateResult(
    CreateOutcome Outcome, MailoutRecord? Mailout, Guid? TakenDeliveryId = null);

public partial interface IMailoutStore
{
    /// <summary>
    /// Stores a mailout. With <paramref name="claimBy"/>, its deliveries are stored already
    /// claimed by that name, so the caller can send them itself and no worker will.
    /// </summary>
    Task<CreateResult> CreateAsync(
        Guid appId, NewMailout mailout, string? claimBy = null, DateTime? now = null,
        CancellationToken ct = default);

    /// <summary>The app's mailout, or null when it has none by that id.</summary>
    Task<MailoutRecord?> FindAsync(Guid appId, Guid mailoutId, CancellationToken ct = default);

    /// <summary>
    /// One page of a mailout's deliveries in the order they were created, or null when the
    /// app has no such mailout.
    /// </summary>
    Task<IReadOnlyList<DeliveryRecord>?> ListDeliveriesAsync(
        Guid appId, Guid mailoutId, string? status, long? after, int take,
        CancellationToken ct = default);
}

public sealed partial class MailoutStore : IMailoutStore
{
    // The conflict clause is what makes a submission safe to repeat. A second insert of the
    // same id waits for the first transaction to finish and then writes nothing, so two
    // identical requests arriving together still produce one mailout.
    private const string InsertMailoutSql = """
        insert into public.mailout (
            mailout_id, app_id, mailout_request_hash, mailout_label,
            mailout_domain, mailout_from_name, mailout_from_address, mailout_reply_to,
            mailout_sender_address, mailout_tag, mailout_priority, mailout_variables,
            mailout_subject, mailout_html, mailout_text, mailout_send_at,
            mailout_state, mailout_delivery_count, mailout_sealed_at)
        values (
            @mailoutId, @appId, @hash, @Label,
            @Domain, @FromName, @FromAddress, @ReplyTo,
            @SenderAddress, @Tag, @Priority, @variables::jsonb,
            @Subject, @Html, @Text, @SendAt,
            @state, @count, case when @state = 'ready' then now() end)
        on conflict (mailout_id) do nothing;
        """;

    // Every delivery in one statement: the rows travel as a single JSON parameter and Postgres
    // unpacks them, so 500 recipients cost one round trip and not 500. They are inserted in
    // the order they were submitted, which is the order delivery_number then records. An id
    // already stored is skipped, which is what lets a batch be sent twice.
    private const string InsertDeliveriesSql = """
        insert into public.delivery (
            delivery_id, mailout_id, delivery_address, delivery_name,
            delivery_cc, delivery_bcc, delivery_subject, delivery_html, delivery_text,
            delivery_status, delivery_claimed_at, delivery_claimed_by, delivery_attempt_count)
        select
            (r.item ->> 'id')::uuid,
            @mailoutId,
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

    // Run after InsertDeliveriesSql skipped some rows of a new mailout. A new mailout holds
    // nothing yet, so each id that was skipped belongs to a recipient of another mailout.
    private const string FindTakenDeliverySql = """
        select delivery_id
        from public.delivery
        where delivery_id = any(@ids)
          and mailout_id <> @mailoutId
        limit 1;
        """;

    private const string SelectMailoutSql = """
        select
            m.mailout_id              as MailoutId,
            m.mailout_request_hash    as RequestHash,
            m.mailout_label           as Label,
            m.mailout_domain          as Domain,
            m.mailout_from_name       as FromName,
            m.mailout_from_address    as FromAddress,
            m.mailout_reply_to        as ReplyTo,
            m.mailout_sender_address  as SenderAddress,
            m.mailout_tag             as Tag,
            m.mailout_send_at         as SendAt,
            m.mailout_state           as State,
            m.mailout_delivery_count  as DeliveryCount,
            m.mailout_created_at      as CreatedAt,
            m.mailout_completed_at    as CompletedAt,
            m.mailout_held_at         as HeldAt,
            m.mailout_cancelled_at    as CancelledAt,
            m.mailout_sealed_at       as SealedAt,
            m.mailout_subject is not null                              as HasSubject,
            (m.mailout_html is not null or m.mailout_text is not null) as HasBody,
            (
                select coalesce(jsonb_object_agg(s.delivery_status, s.total), '{}')::text
                from (
                    select delivery_status, count(*) as total
                    from public.delivery
                    where mailout_id = m.mailout_id
                    group by delivery_status
                ) s
            )                          as StatusCounts
        from public.mailout m
        where m.app_id = @appId
        """;

    // Keyset paging on the delivery number: each page starts after the last row of the one
    // before, so a page costs the same however deep into the mailout it is.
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
        where mailout_id = @mailoutId
          and (@after::bigint is null or delivery_number > @after)
          and (@status::text is null or delivery_status = @status)
        order by delivery_number
        limit @take;
        """;

    private readonly NpgsqlDataSource _dataSource;

    public MailoutStore(NpgsqlDataSource dataSource) => _dataSource = dataSource;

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
        Guid appId, NewMailout mailout, string? claimBy = null, DateTime? now = null,
        CancellationToken ct = default)
    {
        var hash = mailout.Hash();
        var mailoutId = mailout.MailoutId;

        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        var parameters = new
        {
            mailoutId,
            appId,
            hash,
            mailout.Label,
            mailout.Domain,
            mailout.FromName,
            mailout.FromAddress,
            mailout.ReplyTo,
            mailout.SenderAddress,
            mailout.Tag,
            mailout.Priority,
            variables = JsonSerializer.Serialize(mailout.Variables),
            mailout.Subject,
            mailout.Html,
            mailout.Text,
            mailout.SendAt,
            state = mailout.Sealed ? MailoutState.Ready : MailoutState.Open,
            count = mailout.Deliveries.Count
        };

        var inserted = await connection.ExecuteAsync(
            new CommandDefinition(InsertMailoutSql, parameters, transaction, cancellationToken: ct));

        if (inserted == 0)
        {
            await transaction.RollbackAsync(ct);

            // Only this app's mailout is read back. An id that another app already uses
            // is a conflict as well, and nothing of that app's mailout is returned.
            var existing = await FindAsync(connection, appId, mailoutId, ct);
            if (existing is null)
                return new CreateResult(CreateOutcome.Conflict, null);

            var same = existing.RequestHash.AsSpan().SequenceEqual(hash);
            return new CreateResult(same ? CreateOutcome.Replayed : CreateOutcome.Conflict, existing);
        }

        var added = await connection.ExecuteAsync(new CommandDefinition(
            InsertDeliveriesSql,
            new
            {
                mailoutId,
                rows = Rows(mailout.Deliveries),
                claimedBy = claimBy,
                claimedAt = claimBy is null ? (DateTime?)null : now ?? DateTime.UtcNow
            },
            transaction, cancellationToken: ct));

        // Storing the rest would leave the mailout short of a recipient, so nothing is stored.
        if (added < mailout.Deliveries.Count)
        {
            var taken = await connection.ExecuteScalarAsync<Guid?>(new CommandDefinition(
                FindTakenDeliverySql,
                new { mailoutId, ids = mailout.Deliveries.Select(x => x.DeliveryId).ToArray() },
                transaction, cancellationToken: ct));

            await transaction.RollbackAsync(ct);
            return new CreateResult(CreateOutcome.DeliveryTaken, null, taken);
        }

        await transaction.CommitAsync(ct);

        var created = await FindAsync(connection, appId, mailoutId, ct);
        return new CreateResult(CreateOutcome.Created, created!);
    }

    public async Task<MailoutRecord?> FindAsync(
        Guid appId, Guid mailoutId, CancellationToken ct = default)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        return await FindAsync(connection, appId, mailoutId, ct);
    }

    public async Task<IReadOnlyList<DeliveryRecord>?> ListDeliveriesAsync(
        Guid appId, Guid mailoutId, string? status, long? after, int take,
        CancellationToken ct = default)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(ct);

        // The mailout is looked up under the app first. Deliveries carry no app of
        // their own, so this is what keeps one app from reading another's recipients.
        var owned = await connection.ExecuteScalarAsync<bool>(new CommandDefinition(
            "select exists (select 1 from public.mailout where app_id = @appId and mailout_id = @mailoutId);",
            new { appId, mailoutId }, cancellationToken: ct));

        if (!owned)
            return null;

        var rows = await connection.QueryAsync<DeliveryRecord>(new CommandDefinition(
            SelectDeliveriesSql, new { mailoutId, status, after, take }, cancellationToken: ct));

        return rows.AsList();
    }

    private static Task<MailoutRecord?> FindAsync(
        NpgsqlConnection connection, Guid appId, Guid mailoutId, CancellationToken ct) =>
        connection.QuerySingleOrDefaultAsync<MailoutRecord>(new CommandDefinition(
            SelectMailoutSql + " and m.mailout_id = @mailoutId;",
            new { appId, mailoutId }, cancellationToken: ct));
}
