using System.Text.Json;

using Clip.Api.Attachments;
using Clip.Api.Mail;

using Dapper;

using Npgsql;

namespace Clip.Api.Delivering;

/// <summary>
/// One delivery a worker has claimed, with everything needed to send it.
/// </summary>
public sealed class ClaimedDelivery
{
    public Guid DeliveryId { get; set; }

    public Guid DispatchId { get; set; }

    /// <summary>Which claim of the delivery this is. Quoted back when the outcome is recorded.</summary>
    public int Attempt { get; set; }

    public string Address { get; set; } = string.Empty;

    public string? Name { get; set; }

    public string[] Cc { get; set; } = [];

    public string[] Bcc { get; set; } = [];

    /// <summary>The recipient's own subject, or the dispatch's when it has none.</summary>
    public string Subject { get; set; } = string.Empty;

    public string? Html { get; set; }

    public string? Text { get; set; }

    public string Domain { get; set; } = string.Empty;

    public string? FromName { get; set; }

    public string FromAddress { get; set; } = string.Empty;

    public string? ReplyTo { get; set; }

    public string? SenderAddress { get; set; }

    public string? Tag { get; set; }

    public string? Priority { get; set; }

    public string Variables { get; set; } = "{}";

    /// <summary>The handle of the client whose dispatch this is.</summary>
    public string Client { get; set; } = string.Empty;

    /// <summary>How many deliveries the dispatch holds, this one included.</summary>
    public int DispatchSize { get; set; }

    /// <summary>The dispatch's files, which go with every one of its deliveries.</summary>
    public IReadOnlyList<ClaimedAttachment> Attachments { get; set; } = [];

    public CourierMessage ToMessage(AttachmentFiles files) => new()
    {
        DeliveryId = DeliveryId,
        Domain = Domain,
        From = CourierMessage.FormatFrom(FromName, FromAddress),
        Sender = SenderAddress,
        ReplyTo = ReplyTo,
        To = CourierMessage.FormatFrom(Name, Address),
        Cc = Cc,
        Bcc = Bcc,
        Subject = Subject,
        Html = Html,
        Text = Text,
        Tag = Tag,
        Priority = Priority,
        Client = Client,
        DispatchSize = DispatchSize,
        Variables = JsonSerializer.Deserialize<Dictionary<string, string>>(Variables) ?? [],
        Attachments =
        [
            .. Attachments.Select(x => new CourierAttachment
            {
                Name = x.Name,
                ContentType = x.ContentType,
                ContentId = x.ContentId,
                Path = files.PathFor(DispatchId, x.Sha256)
            })
        ]
    };
}

/// <summary>One of a dispatch's files, as the worker needs it to build a message.</summary>
public sealed class ClaimedAttachment
{
    public Guid DispatchId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string ContentType { get; set; } = string.Empty;

    public string? ContentId { get; set; }

    public byte[] Sha256 { get; set; } = [];
}

public interface IDeliveryQueue
{
    /// <summary>
    /// Takes up to <paramref name="batch"/> deliveries that are due and marks them as this
    /// worker's. No two callers are ever given the same delivery.
    /// </summary>
    /// <remarks>
    /// Deliveries from the sending domains in <paramref name="paused"/> are passed over: the
    /// courier has asked for those to be left alone for now.
    /// </remarks>
    Task<IReadOnlyList<ClaimedDelivery>> ClaimAsync(
        string worker, int batch, DateTime now, string[]? paused = null, CancellationToken ct = default);

    /// <summary>
    /// Claims every waiting delivery of one dispatch for <paramref name="worker"/>, provided
    /// the dispatch is ready and due. This is how the request that seals a small dispatch
    /// takes it for itself. Returns how many it claimed.
    /// </summary>
    Task<int> ClaimDispatchAsync(
        Guid dispatchId, string worker, DateTime now, CancellationToken ct = default);

    /// <summary>
    /// The deliveries of one dispatch that <paramref name="worker"/> already holds, with the
    /// dispatch's files. This is how a request sends its own small dispatch itself.
    /// </summary>
    Task<IReadOnlyList<ClaimedDelivery>> TakeClaimedAsync(
        Guid dispatchId, string worker, CancellationToken ct = default);

    /// <summary>
    /// The courier took the message. False when the claim was no longer this worker's.
    /// <paramref name="reason"/> records why it was sent or shredded, and
    /// <paramref name="removedCopies"/> the cc and bcc addresses it went without.
    /// </summary>
    Task<bool> AcceptAsync(
        ClaimedDelivery delivery, string status, string courier, string? messageId, DateTime now,
        DeliveryReason? reason = null, IReadOnlyList<string>? removedCopies = null,
        CancellationToken ct = default);

    /// <summary>The delivery will not be tried again, with this status and reason.</summary>
    Task<bool> StopAsync(
        ClaimedDelivery delivery, string status, string? courier, string error, DateTime now,
        CancellationToken ct = default);

    /// <summary>The delivery goes back to wait until <paramref name="nextAttemptAt"/>.</summary>
    Task<bool> RetryAsync(
        ClaimedDelivery delivery, string? error, DateTime nextAttemptAt, DateTime now,
        CancellationToken ct = default);

    /// <summary>
    /// Takes back deliveries whose claim is older than <paramref name="claimedBefore"/>: the
    /// worker holding them is presumed dead. Those already tried <paramref name="maxAttempts"/>
    /// times are failed instead. Returns how many were returned and how many were failed.
    /// </summary>
    Task<(int Returned, int Failed)> ReleaseStaleAsync(
        DateTime claimedBefore, int maxAttempts, DateTime now, CancellationToken ct = default);

    /// <summary>
    /// Cancels dispatches opened before <paramref name="openedBefore"/> and never sealed: the
    /// client that was filling them has given up or died. Returns how many were cancelled.
    /// </summary>
    Task<int> AbandonOpenAsync(DateTime openedBefore, DateTime now, CancellationToken ct = default);

    /// <summary>
    /// Removes the message bodies and file records of up to <paramref name="limit"/>
    /// dispatches that finished before <paramref name="finishedBefore"/>, and returns their
    /// ids so the files themselves can be deleted. Statuses and subjects are kept.
    /// </summary>
    Task<IReadOnlyList<Guid>> SweepAsync(
        DateTime finishedBefore, DateTime now, int limit, CancellationToken ct = default);

    /// <summary>
    /// Marks each of these dispatches completed if none of its deliveries is still waiting.
    /// </summary>
    Task<int> CompleteDispatchesAsync(
        IReadOnlyCollection<Guid> dispatchIds, DateTime now, CancellationToken ct = default);
}

public sealed class DeliveryQueue : IDeliveryQueue
{
    // The claim is one statement. The inner query picks due rows and locks them, skipping any
    // that another worker's claim has locked at this instant; the update then marks the same
    // rows as taken before the lock is released. Two workers running this together get
    // disjoint sets, and neither waits for the other.
    //
    // A delivery is due when it is pending, its own time has come, and its dispatch is ready
    // and not scheduled for later. The dispatch row is share-locked for the length of the
    // statement, so a hold or a cancel that commits at the same instant is seen: Postgres
    // rechecks the conditions against the row as it now is before handing it over.
    // Everything needed to send one delivery, read from the delivery (v), its dispatch (d) and
    // the client (c) the dispatch belongs to.
    private const string Projection = """
            v.delivery_id                                   as DeliveryId,
            v.dispatch_id                                   as DispatchId,
            v.delivery_attempt_count                        as Attempt,
            v.delivery_address                              as Address,
            v.delivery_name                                 as Name,
            v.delivery_cc                                   as Cc,
            v.delivery_bcc                                  as Bcc,
            coalesce(v.delivery_subject, d.dispatch_subject) as Subject,
            coalesce(v.delivery_html, d.dispatch_html)       as Html,
            coalesce(v.delivery_text, d.dispatch_text)       as Text,
            d.dispatch_domain                               as Domain,
            d.dispatch_from_name                            as FromName,
            d.dispatch_from_address                         as FromAddress,
            d.dispatch_reply_to                             as ReplyTo,
            d.dispatch_sender_address                       as SenderAddress,
            d.dispatch_tag                                  as Tag,
            d.dispatch_priority                             as Priority,
            d.dispatch_variables::text                      as Variables,
            c.client_handle                                 as Client,
            d.dispatch_delivery_count                       as DispatchSize
        """;

    private const string ClaimSql = $"""
        with due as (
            select v.delivery_id
            from public.delivery v
            join public.dispatch d on d.dispatch_id = v.dispatch_id
            where v.delivery_status = 'pending'
              and v.delivery_next_attempt_at <= @now
              and d.dispatch_state = 'ready'
              and (d.dispatch_send_at is null or d.dispatch_send_at <= @now)
              and not (d.dispatch_domain = any(@paused))
            order by v.delivery_next_attempt_at, v.delivery_number
            limit @batch
            for update of v skip locked
            for share of d
        )
        update public.delivery v
        set delivery_status = 'sending',
            delivery_claimed_at = @now,
            delivery_claimed_by = @worker,
            delivery_attempt_count = v.delivery_attempt_count + 1,
            delivery_updated_at = @now
        from due, public.dispatch d, public.client c
        where v.delivery_id = due.delivery_id
          and d.dispatch_id = v.dispatch_id
          and c.client_id = d.client_id
        returning
        {Projection};
        """;

    // A request taking the whole of a small dispatch it has just sealed. Deliveries a worker
    // got to first are passed over, not waited for.
    private const string ClaimDispatchSql = """
        with due as (
            select v.delivery_id
            from public.delivery v
            join public.dispatch d on d.dispatch_id = v.dispatch_id
            where v.dispatch_id = @dispatchId
              and v.delivery_status = 'pending'
              and v.delivery_next_attempt_at <= @now
              and d.dispatch_state = 'ready'
              and (d.dispatch_send_at is null or d.dispatch_send_at <= @now)
            for update of v skip locked
            for share of d
        )
        update public.delivery v
        set delivery_status = 'sending',
            delivery_claimed_at = @now,
            delivery_claimed_by = @worker,
            delivery_attempt_count = v.delivery_attempt_count + 1,
            delivery_updated_at = @now
        from due
        where v.delivery_id = due.delivery_id;
        """;

    // Deliveries a request claimed for itself: the immediate lane.
    private const string SelectClaimedSql = $"""
        select
        {Projection}
        from public.delivery v
        join public.dispatch d on d.dispatch_id = v.dispatch_id
        join public.client c on c.client_id = d.client_id
        where v.dispatch_id = @dispatchId
          and v.delivery_status = 'sending'
          and v.delivery_claimed_by = @worker
        order by v.delivery_number;
        """;

    // Every outcome is written only while the claim is still the one the worker made: the
    // status is still sending and nobody has claimed the delivery again since.
    private const string StillMine = """
        where delivery_id = @DeliveryId
          and delivery_status = 'sending'
          and delivery_attempt_count = @Attempt
        """;

    private const string AcceptSql = $"""
        update public.delivery
        set delivery_status = @status,
            delivery_courier = @courier,
            delivery_courier_message_id = @messageId,
            delivery_reason = @reason,
            delivery_reason_detail = @reasonDetail,
            delivery_removed_copies = @removedCopies,
            delivery_is_past_allow_list = @pastAllowList,
            delivery_error = null,
            delivery_sent_at = @now,
            delivery_claimed_at = null,
            delivery_claimed_by = null,
            delivery_updated_at = @now
        {StillMine};
        """;

    private const string StopSql = $"""
        update public.delivery
        set delivery_status = @status,
            delivery_courier = coalesce(@courier, delivery_courier),
            delivery_error = @error,
            delivery_claimed_at = null,
            delivery_claimed_by = null,
            delivery_updated_at = @now
        {StillMine};
        """;

    private const string RetrySql = $"""
        update public.delivery
        set delivery_status = 'pending',
            delivery_error = @error,
            delivery_next_attempt_at = @nextAttemptAt,
            delivery_claimed_at = null,
            delivery_claimed_by = null,
            delivery_updated_at = @now
        {StillMine};
        """;

    private const string ReleaseStaleSql = """
        update public.delivery
        set delivery_status = case
                when delivery_attempt_count >= @maxAttempts then 'failed' else 'pending' end,
            delivery_error = case
                when delivery_attempt_count >= @maxAttempts
                    then 'Abandoned: the worker sending it stopped, on the last attempt allowed.'
                else delivery_error end,
            delivery_next_attempt_at = @now,
            delivery_claimed_at = null,
            delivery_claimed_by = null,
            delivery_updated_at = @now
        where delivery_status = 'sending'
          and delivery_claimed_at < @claimedBefore
        returning delivery_status;
        """;

    private const string CompleteSql = """
        update public.dispatch d
        set dispatch_state = 'completed',
            dispatch_completed_at = @now
        where d.dispatch_id = any(@dispatchIds)
          and d.dispatch_state = 'ready'
          and not exists (
              select 1 from public.delivery v
              where v.dispatch_id = d.dispatch_id
                and v.delivery_status in ('pending', 'sending'));
        """;

    // A few dispatches at a time, oldest first, each one whole: its deliveries' bodies, its
    // own shared body, and its file records go together with the stamp that says so.
    private const string SweepSql = """
        with old as (
            select dispatch_id
            from public.dispatch
            where dispatch_swept_at is null
              and dispatch_state in ('completed', 'cancelled')
              and coalesce(dispatch_completed_at, dispatch_cancelled_at) < @finishedBefore
            order by coalesce(dispatch_completed_at, dispatch_cancelled_at)
            limit @limit
            for update skip locked
        ),
        bodies as (
            update public.delivery
            set delivery_html = null, delivery_text = null
            where dispatch_id in (select dispatch_id from old)
              and (delivery_html is not null or delivery_text is not null)
        ),
        files as (
            delete from public.dispatch_attachment
            where dispatch_id in (select dispatch_id from old)
        ),
        events as (
            update public.delivery_event e
            set delivery_event_payload = null
            from public.delivery v
            where v.delivery_id = e.delivery_id
              and v.dispatch_id in (select dispatch_id from old)
              and e.delivery_event_payload is not null
        )
        update public.dispatch d
        set dispatch_html = null,
            dispatch_text = null,
            dispatch_swept_at = @now
        from old
        where d.dispatch_id = old.dispatch_id
        returning d.dispatch_id;
        """;

    // An event that matched no delivery belongs to no dispatch, so it is removed by its own
    // age: mail from another environment, and tests from the courier's console.
    private const string PruneEventsSql = """
        delete from public.delivery_event
        where delivery_id is null
          and delivery_event_received_at < @finishedBefore;
        """;

    private const string AttachmentsSql = """
        select
            dispatch_id                       as DispatchId,
            dispatch_attachment_name          as Name,
            dispatch_attachment_content_type  as ContentType,
            dispatch_attachment_content_id    as ContentId,
            dispatch_attachment_sha256        as Sha256
        from public.dispatch_attachment
        where dispatch_id = any(@dispatchIds)
        order by dispatch_attachment_created_at, dispatch_attachment_name;
        """;

    private const string AbandonOpenSql = """
        with abandoned as (
            update public.dispatch
            set dispatch_state = 'cancelled',
                dispatch_cancelled_at = @now,
                dispatch_cancelled_by = 'clip/never-sealed'
            where dispatch_state = 'open'
              and dispatch_created_at < @openedBefore
            returning dispatch_id
        ),
        swept as (
            update public.delivery
            set delivery_status = 'cancelled',
                delivery_updated_at = @now
            where dispatch_id in (select dispatch_id from abandoned)
              and delivery_status = 'pending'
        )
        select count(*)::int from abandoned;
        """;

    private readonly NpgsqlDataSource _dataSource;

    public DeliveryQueue(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    public async Task<IReadOnlyList<ClaimedDelivery>> ClaimAsync(
        string worker, int batch, DateTime now, string[]? paused = null, CancellationToken ct = default)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        var claimed = (await connection.QueryAsync<ClaimedDelivery>(
            new CommandDefinition(ClaimSql, new { worker, batch, now, paused = paused ?? [] }, cancellationToken: ct))).AsList();

        if (claimed.Count == 0)
            return claimed;

        // A batch usually belongs to one or two dispatches, so their files are read once
        // here and shared by every delivery, not joined onto each row.
        var dispatchIds = claimed.Select(x => x.DispatchId).Distinct().ToArray();
        var attachments = (await connection.QueryAsync<ClaimedAttachment>(
            new CommandDefinition(AttachmentsSql, new { dispatchIds }, cancellationToken: ct)))
            .ToLookup(x => x.DispatchId);

        foreach (var delivery in claimed)
            delivery.Attachments = [.. attachments[delivery.DispatchId]];

        return claimed;
    }

    public async Task<int> ClaimDispatchAsync(
        Guid dispatchId, string worker, DateTime now, CancellationToken ct = default)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        return await connection.ExecuteAsync(new CommandDefinition(
            ClaimDispatchSql, new { dispatchId, worker, now }, cancellationToken: ct));
    }

    public async Task<IReadOnlyList<ClaimedDelivery>> TakeClaimedAsync(
        Guid dispatchId, string worker, CancellationToken ct = default)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        var claimed = (await connection.QueryAsync<ClaimedDelivery>(new CommandDefinition(
            SelectClaimedSql, new { dispatchId, worker }, cancellationToken: ct))).AsList();

        if (claimed.Count == 0)
            return claimed;

        // A dispatch sealed in the request that created it has no files. One that was opened,
        // given files and then sealed does.
        var attachments = (await connection.QueryAsync<ClaimedAttachment>(new CommandDefinition(
            AttachmentsSql, new { dispatchIds = new[] { dispatchId } }, cancellationToken: ct)))
            .AsList();

        foreach (var delivery in claimed)
            delivery.Attachments = [.. attachments];

        return claimed;
    }

    public Task<bool> AcceptAsync(
        ClaimedDelivery delivery, string status, string courier, string? messageId, DateTime now,
        DeliveryReason? reason = null, IReadOnlyList<string>? removedCopies = null,
        CancellationToken ct = default) =>
        UpdateAsync(AcceptSql, new
        {
            delivery.DeliveryId, delivery.Attempt, status, courier, messageId, now,
            reason = reason?.Code,
            reasonDetail = reason?.Detail,
            removedCopies = removedCopies?.ToArray() ?? [],

            // Read only by the version before this one, which can be put back on this schema.
            pastAllowList = reason?.Code == DeliveryReason.AlwaysDelivered
        }, ct);

    public Task<bool> StopAsync(
        ClaimedDelivery delivery, string status, string? courier, string error, DateTime now,
        CancellationToken ct = default) =>
        UpdateAsync(StopSql, new
        {
            delivery.DeliveryId, delivery.Attempt, status, courier, error, now
        }, ct);

    public Task<bool> RetryAsync(
        ClaimedDelivery delivery, string? error, DateTime nextAttemptAt, DateTime now,
        CancellationToken ct = default) =>
        UpdateAsync(RetrySql, new
        {
            delivery.DeliveryId, delivery.Attempt, error, nextAttemptAt, now
        }, ct);

    public async Task<(int Returned, int Failed)> ReleaseStaleAsync(
        DateTime claimedBefore, int maxAttempts, DateTime now, CancellationToken ct = default)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        var statuses = (await connection.QueryAsync<string>(new CommandDefinition(
            ReleaseStaleSql, new { claimedBefore, maxAttempts, now }, cancellationToken: ct))).AsList();

        var failed = statuses.Count(x => x == "failed");
        return (statuses.Count - failed, failed);
    }

    public async Task<int> AbandonOpenAsync(DateTime openedBefore, DateTime now, CancellationToken ct = default)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        return await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            AbandonOpenSql, new { openedBefore, now }, cancellationToken: ct));
    }

    public async Task<IReadOnlyList<Guid>> SweepAsync(
        DateTime finishedBefore, DateTime now, int limit, CancellationToken ct = default)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(ct);

        await connection.ExecuteAsync(new CommandDefinition(
            PruneEventsSql, new { finishedBefore }, cancellationToken: ct));

        return (await connection.QueryAsync<Guid>(new CommandDefinition(
            SweepSql, new { finishedBefore, now, limit }, cancellationToken: ct))).AsList();
    }

    public async Task<int> CompleteDispatchesAsync(
        IReadOnlyCollection<Guid> dispatchIds, DateTime now, CancellationToken ct = default)
    {
        if (dispatchIds.Count == 0)
            return 0;

        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        return await connection.ExecuteAsync(new CommandDefinition(
            CompleteSql, new { dispatchIds = dispatchIds.ToArray(), now }, cancellationToken: ct));
    }

    private async Task<bool> UpdateAsync(string sql, object parameters, CancellationToken ct)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        return await connection.ExecuteAsync(
            new CommandDefinition(sql, parameters, cancellationToken: ct)) == 1;
    }
}
