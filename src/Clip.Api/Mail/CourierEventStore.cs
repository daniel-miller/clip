using Dapper;

using Npgsql;

namespace Clip.Api.Mail;

/// <summary>What recording one courier event came to.</summary>
/// <param name="Stored">False when the event had already been recorded.</param>
/// <param name="DeliveryId">The delivery it is about, when one was found.</param>
/// <param name="Settled">The status the delivery moved to, when it moved.</param>
public sealed record CourierEventOutcome(bool Stored, Guid? DeliveryId, string? Settled);

public interface ICourierEventStore
{
    /// <summary>
    /// Stores the event and, when it is the courier's final word on a delivery, settles the
    /// delivery. Recording the same event twice changes nothing the second time.
    /// </summary>
    Task<CourierEventOutcome> RecordAsync(
        string courier, CourierEvent read, DateTime now, CancellationToken ct = default);
}

public sealed class CourierEventStore : ICourierEventStore
{
    // The message's own variable names the delivery exactly. A message without it is found
    // by its id, which is stored as the courier returned it, in angle brackets.
    private const string FindSql = """
        select delivery_id
        from public.delivery
        where delivery_id = @deliveryId
        union all
        select delivery_id
        from public.delivery
        where @deliveryId::uuid is null
          and delivery_courier_message_id in (@bare, @bracketed)
        limit 1;
        """;

    private const string InsertSql = """
        insert into public.delivery_event (
            delivery_id, delivery_event_courier, delivery_event_type, delivery_event_severity,
            delivery_event_courier_message_id, delivery_event_recipient, delivery_event_reason,
            delivery_event_code, delivery_event_occurred_at, delivery_event_received_at,
            delivery_event_token, delivery_event_payload, delivery_event_account,
            delivery_event_domain, delivery_event_variables, delivery_event_credential)
        values (
            @deliveryId, @courier, @type, @severity, @bare,
            @recipient, @reason, @code, @occurredAt, @now,
            @token, @payload::jsonb, @account,
            @domain, @variables::jsonb, @credential)
        on conflict (delivery_event_courier, delivery_event_token) do nothing;
        """;

    // Only a delivery still waiting on the courier is settled, so a second event about one
    // that already has its outcome changes nothing. The courier is waited on from the moment
    // a worker first claims the delivery, not from the moment its answer is stored: a report
    // can overtake the answer, and a worker can stop between the two. Settling then is what
    // keeps that message from being sent a second time.
    //
    // The address has to be the delivery's own. A message with copies produces an event for
    // each of them, and a copy that arrived says nothing about the recipient.
    private const string SettleSql = """
        update public.delivery
        set delivery_status = @status,
            delivery_error = @error,
            delivery_settled_at = @occurredAt,
            delivery_sent_at = coalesce(delivery_sent_at, @occurredAt),
            delivery_courier = coalesce(delivery_courier, @courier),
            delivery_courier_message_id = coalesce(delivery_courier_message_id, @bracketed),
            delivery_claimed_at = null,
            delivery_claimed_by = null,
            delivery_updated_at = @now
        where delivery_id = @deliveryId
          and lower(delivery_address) = lower(@recipient)
          and (delivery_status = 'queued'
               or (delivery_status in ('pending', 'sending') and delivery_attempt_count > 0))
        returning dispatch_id;
        """;

    // The same rule the worker completes a dispatch by. It matters here only when the event
    // settled the last delivery a worker still had in hand.
    private const string CompleteSql = """
        update public.dispatch d
        set dispatch_state = 'completed',
            dispatch_completed_at = @now
        where d.dispatch_id = @dispatchId
          and d.dispatch_state = 'ready'
          and not exists (
              select 1 from public.delivery v
              where v.dispatch_id = d.dispatch_id
                and v.delivery_status in ('pending', 'sending'));
        """;

    private readonly NpgsqlDataSource _dataSource;

    public CourierEventStore(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    public async Task<CourierEventOutcome> RecordAsync(
        string courier, CourierEvent read, DateTime now, CancellationToken ct = default)
    {
        var bare = CourierEvents.Bare(read.CourierMessageId);
        var bracketed = bare is null ? null : $"<{bare}>";

        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        var deliveryId = await connection.QueryFirstOrDefaultAsync<Guid?>(new CommandDefinition(
            FindSql, new { deliveryId = read.DeliveryId, bare, bracketed }, transaction,
            cancellationToken: ct));

        var stored = await connection.ExecuteAsync(new CommandDefinition(
            InsertSql,
            new
            {
                deliveryId,
                courier,
                type = Cut(read.Type, 40),
                severity = Cut(read.Severity, 20),
                bare = Cut(bare, 300),
                recipient = Cut(read.Recipient, 254),
                reason = read.Reason,
                code = Cut(read.Code, 20),
                occurredAt = read.OccurredAt.UtcDateTime,
                now,
                token = read.Token,
                payload = read.Payload,
                account = Cut(read.Account, 100),
                domain = Cut(read.Domain, 253),
                variables = read.Variables,
                credential = Cut(read.Credential, 254)
            },
            transaction, cancellationToken: ct)) == 1;

        if (!stored)
        {
            await transaction.RollbackAsync(ct);
            return new CourierEventOutcome(false, deliveryId, null);
        }

        string? settled = null;
        var status = CourierEvents.Settles(read);

        if (deliveryId is not null && status is not null && !string.IsNullOrWhiteSpace(read.Recipient))
        {
            var dispatchId = await connection.QueryFirstOrDefaultAsync<Guid?>(new CommandDefinition(
                SettleSql,
                new
                {
                    deliveryId,
                    status,
                    error = status == Dispatches.DeliveryStatus.Delivered ? null : CourierEvents.Error(read),
                    occurredAt = read.OccurredAt.UtcDateTime,
                    courier,
                    bracketed,
                    recipient = read.Recipient.Trim(),
                    now
                },
                transaction, cancellationToken: ct));

            if (dispatchId is not null)
            {
                settled = status;

                await connection.ExecuteAsync(new CommandDefinition(
                    CompleteSql, new { dispatchId, now }, transaction, cancellationToken: ct));
            }
        }

        await transaction.CommitAsync(ct);

        return new CourierEventOutcome(true, deliveryId, settled);
    }

    private static string? Cut(string? text, int length) =>
        text is null || text.Length <= length ? text : text[..length];
}
