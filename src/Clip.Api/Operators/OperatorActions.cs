using Clip.Api.Delivering;
using Clip.Api.Mailouts;

using Dapper;

using Npgsql;

namespace Clip.Api.Operators;

/// <summary>What became of an operator's change to a mailout.</summary>
/// <param name="Outcome">Whether it was made.</param>
/// <param name="Reason">Why not, when it was refused.</param>
/// <param name="Retried">How many deliveries a retry put back in the queue.</param>
public sealed record MailoutChange(ChangeOutcome Outcome, string? Reason = null, int Retried = 0);

/// <summary>What became of an operator's change to one delivery.</summary>
/// <param name="Outcome">Whether it was made.</param>
/// <param name="Delivery">The delivery as it now stands, or null when there is none.</param>
/// <param name="MailoutId">The mailout the delivery belongs to.</param>
/// <param name="Reason">Why not, when it was refused.</param>
public sealed record DeliveryChange(
    ChangeOutcome Outcome, OperatorDelivery? Delivery = null, Guid? MailoutId = null, string? Reason = null);

/// <summary>
/// The changes an operator can make. Unlike an app's, they reach any app's mailout.
/// </summary>
public interface IOperatorActions
{
    /// <summary>Pauses a ready mailout. Its deliveries are untouched.</summary>
    Task<MailoutChange> HoldAsync(Guid mailoutId, string by, DateTime now, CancellationToken ct = default);

    /// <summary>Makes a held mailout ready again.</summary>
    Task<MailoutChange> ReleaseAsync(Guid mailoutId, CancellationToken ct = default);

    /// <summary>
    /// Stops a mailout and cancels every delivery still waiting. Deliveries already sent, or
    /// in a worker's hands at this moment, are left as they are.
    /// </summary>
    Task<MailoutChange> CancelAsync(Guid mailoutId, string by, DateTime now, CancellationToken ct = default);

    /// <summary>
    /// Puts back in the queue every delivery of a mailout that failed or was rejected before
    /// the courier ever took it. Mail the courier accepted and then bounced is left alone:
    /// sending that again is a decision to make one recipient at a time.
    /// </summary>
    Task<MailoutChange> RetryAsync(Guid mailoutId, DateTime now, CancellationToken ct = default);

    /// <summary>Cancels one delivery if it is still waiting.</summary>
    Task<DeliveryChange> CancelDeliveryAsync(Guid deliveryId, DateTime now, CancellationToken ct = default);

    /// <summary>
    /// Puts one failed or rejected delivery back in the queue, with its attempts counted
    /// from nothing. A completed mailout becomes ready again so a worker picks it up.
    /// </summary>
    Task<DeliveryChange> RetryDeliveryAsync(Guid deliveryId, DateTime now, CancellationToken ct = default);
}

public sealed class OperatorActions(NpgsqlDataSource dataSource) : IOperatorActions
{
    private const string HoldSql = """
        update public.mailout
        set mailout_state = 'held',
            mailout_held_at = @now,
            mailout_held_by = @by
        where mailout_id = @mailoutId
          and mailout_state = 'ready';
        """;

    private const string ReleaseSql = """
        update public.mailout
        set mailout_state = 'ready'
        where mailout_id = @mailoutId
          and mailout_state = 'held';
        """;

    private const string CancelSql = """
        update public.mailout
        set mailout_state = 'cancelled',
            mailout_cancelled_at = @now,
            mailout_cancelled_by = @by
        where mailout_id = @mailoutId
          and mailout_state in ('open', 'ready', 'held');
        """;

    // Only pending rows. A delivery a worker has claimed is already on its way to the
    // courier, and calling it cancelled would be recording something that did not happen.
    private const string CancelDeliveriesSql = """
        update public.delivery
        set delivery_status = 'cancelled',
            delivery_updated_at = @now
        where mailout_id = @mailoutId
          and delivery_status = 'pending';
        """;

    private const string StateSql = """
        select mailout_state from public.mailout where mailout_id = @mailoutId;
        """;

    // The mailout row is locked for the length of the change, so the retention sweep cannot
    // remove the bodies of a mailout between the check and the retry.
    private const string LockMailoutSql = """
        select
            mailout_state               as State,
            mailout_swept_at is not null as Swept
        from public.mailout
        where mailout_id = @mailoutId
        for update;
        """;

    private const string LockDeliverySql = """
        select
            v.mailout_id                   as MailoutId,
            v.delivery_status               as Status,
            m.mailout_state                as State,
            m.mailout_swept_at is not null as Swept
        from public.delivery v
        join public.mailout m on m.mailout_id = v.mailout_id
        where v.delivery_id = @deliveryId
        for update of v, m;
        """;

    // A retried delivery starts again as though it had never been tried: what the courier
    // said about the earlier attempt stays in delivery_event, and the row itself describes
    // only the attempt to come.
    private const string Requeue = """
        set delivery_status = 'pending',
            delivery_attempt_count = 0,
            delivery_next_attempt_at = @now,
            delivery_error = null,
            delivery_courier_message_id = null,
            delivery_reason = null,
            delivery_reason_detail = null,
            delivery_removed_copies = '{}',
            delivery_is_past_allow_list = false,
            delivery_sent_at = null,
            delivery_settled_at = null,
            delivery_claimed_at = null,
            delivery_claimed_by = null,
            delivery_updated_at = @now
        """;

    private const string RetryDeliverySql = $"""
        update public.delivery
        {Requeue}
        where delivery_id = @deliveryId
          and delivery_status in ('failed', 'rejected');
        """;

    private const string RetryUnsentSql = $"""
        update public.delivery
        {Requeue}
        where mailout_id = @mailoutId
          and delivery_status in ('failed', 'rejected')
          and delivery_sent_at is null;
        """;

    private const string ReopenSql = """
        update public.mailout
        set mailout_state = 'ready',
            mailout_completed_at = null
        where mailout_id = @mailoutId
          and mailout_state = 'completed';
        """;

    private const string CancelDeliverySql = """
        update public.delivery
        set delivery_status = 'cancelled',
            delivery_updated_at = @now
        where delivery_id = @deliveryId
          and delivery_status = 'pending';
        """;

    private const string FindDeliverySql = """
        select
            delivery_id                  as DeliveryId,
            delivery_number              as Number,
            delivery_address             as Address,
            delivery_name                as Name,
            delivery_status              as Status,
            delivery_attempt_count       as Attempts,
            delivery_courier             as Courier,
            delivery_courier_message_id  as CourierMessageId,
            delivery_reason              as Reason,
            delivery_reason_detail       as ReasonDetail,
            delivery_removed_copies      as RemovedCopies,
            delivery_error               as Error,
            delivery_sent_at             as SentAt,
            delivery_settled_at          as SettledAt,
            delivery_updated_at          as UpdatedAt
        from public.delivery
        where delivery_id = @deliveryId;
        """;

    private sealed class Locked
    {
        public Guid MailoutId { get; set; }

        public string Status { get; set; } = string.Empty;

        public string State { get; set; } = string.Empty;

        public bool Swept { get; set; }
    }

    public Task<MailoutChange> HoldAsync(
        Guid mailoutId, string by, DateTime now, CancellationToken ct = default) =>
        MoveAsync(HoldSql, new { mailoutId, by, now }, mailoutId, MailoutState.Held, "put on hold", ct);

    public Task<MailoutChange> ReleaseAsync(Guid mailoutId, CancellationToken ct = default) =>
        MoveAsync(ReleaseSql, new { mailoutId }, mailoutId, MailoutState.Ready, "released", ct);

    public async Task<MailoutChange> CancelAsync(
        Guid mailoutId, string by, DateTime now, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        // The mailout and its waiting deliveries change together or not at all, so no
        // reader ever sees a cancelled mailout that still has deliveries due.
        var changed = await connection.ExecuteAsync(new CommandDefinition(
            CancelSql, new { mailoutId, by, now }, transaction, cancellationToken: ct));

        if (changed == 1)
            await connection.ExecuteAsync(new CommandDefinition(
                CancelDeliveriesSql, new { mailoutId, now }, transaction, cancellationToken: ct));

        await transaction.CommitAsync(ct);

        return changed == 1
            ? new MailoutChange(ChangeOutcome.Changed)
            : await UnmovedAsync(connection, mailoutId, MailoutState.Cancelled, "cancelled", ct);
    }

    public async Task<MailoutChange> RetryAsync(Guid mailoutId, DateTime now, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        var mailout = await connection.QuerySingleOrDefaultAsync<Locked>(new CommandDefinition(
            LockMailoutSql, new { mailoutId }, transaction, cancellationToken: ct));

        if (mailout is null)
            return new MailoutChange(ChangeOutcome.NotFound);

        if (Unsendable(mailout) is { } reason)
            return new MailoutChange(ChangeOutcome.Refused, reason);

        var retried = await connection.ExecuteAsync(new CommandDefinition(
            RetryUnsentSql, new { mailoutId, now }, transaction, cancellationToken: ct));

        if (retried > 0)
            await connection.ExecuteAsync(new CommandDefinition(
                ReopenSql, new { mailoutId }, transaction, cancellationToken: ct));

        await transaction.CommitAsync(ct);

        return new MailoutChange(
            retried > 0 ? ChangeOutcome.Changed : ChangeOutcome.Unchanged, Retried: retried);
    }

    public async Task<DeliveryChange> CancelDeliveryAsync(
        Guid deliveryId, DateTime now, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        var changed = await connection.ExecuteAsync(new CommandDefinition(
            CancelDeliverySql, new { deliveryId, now }, cancellationToken: ct));

        var delivery = await FindDeliveryAsync(connection, deliveryId, null, ct);
        if (delivery is null)
            return new DeliveryChange(ChangeOutcome.NotFound);

        var mailoutId = await connection.ExecuteScalarAsync<Guid>(new CommandDefinition(
            "select mailout_id from public.delivery where delivery_id = @deliveryId;",
            new { deliveryId }, cancellationToken: ct));

        if (changed == 1)
            return new DeliveryChange(ChangeOutcome.Changed, delivery, mailoutId);

        return delivery.Status == DeliveryStatus.Cancelled
            ? new DeliveryChange(ChangeOutcome.Unchanged, delivery, mailoutId)
            : new DeliveryChange(
                ChangeOutcome.Refused, delivery, mailoutId,
                $"The delivery is {delivery.Status}, and only a pending delivery can be cancelled.");
    }

    public async Task<DeliveryChange> RetryDeliveryAsync(
        Guid deliveryId, DateTime now, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        var locked = await connection.QuerySingleOrDefaultAsync<Locked>(new CommandDefinition(
            LockDeliverySql, new { deliveryId }, transaction, cancellationToken: ct));

        if (locked is null)
            return new DeliveryChange(ChangeOutcome.NotFound);

        var reason = Unsendable(locked);

        // Asked twice, the second finds the delivery already waiting. That is a repeat.
        if (reason is null && locked.Status == DeliveryStatus.Pending)
            return new DeliveryChange(
                ChangeOutcome.Unchanged,
                await FindDeliveryAsync(connection, deliveryId, transaction, ct), locked.MailoutId);

        if (reason is null && locked.Status is not (DeliveryStatus.Failed or DeliveryStatus.Rejected))
            reason = $"The delivery is {locked.Status}, and only a failed or rejected delivery "
                + "can be sent again.";

        if (reason is not null)
            return new DeliveryChange(
                ChangeOutcome.Refused,
                await FindDeliveryAsync(connection, deliveryId, transaction, ct), locked.MailoutId, reason);

        await connection.ExecuteAsync(new CommandDefinition(
            RetryDeliverySql, new { deliveryId, now }, transaction, cancellationToken: ct));

        await connection.ExecuteAsync(new CommandDefinition(
            ReopenSql, new { mailoutId = locked.MailoutId }, transaction, cancellationToken: ct));

        var delivery = await FindDeliveryAsync(connection, deliveryId, transaction, ct);
        await transaction.CommitAsync(ct);

        return new DeliveryChange(ChangeOutcome.Changed, delivery, locked.MailoutId);
    }

    /// <summary>Why nothing of this mailout can be sent again, or null when it can.</summary>
    private static string? Unsendable(Locked mailout)
    {
        if (mailout.State is MailoutState.Open or MailoutState.Cancelled)
            return $"The mailout is {mailout.State}, and nothing of a {mailout.State} mailout is sent.";

        return mailout.Swept
            ? "The message bodies of this mailout were removed to save space, so there is nothing left to send."
            : null;
    }

    private async Task<MailoutChange> MoveAsync(
        string sql, object parameters, Guid mailoutId, string target, string verb, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        var changed = await connection.ExecuteAsync(new CommandDefinition(sql, parameters, cancellationToken: ct));

        return changed == 1
            ? new MailoutChange(ChangeOutcome.Changed)
            : await UnmovedAsync(connection, mailoutId, target, verb, ct);
    }

    // Nothing was updated. Asking for the state a mailout is already in is a repeat and not
    // an error, which keeps these calls safe to send twice.
    private static async Task<MailoutChange> UnmovedAsync(
        NpgsqlConnection connection, Guid mailoutId, string target, string verb, CancellationToken ct)
    {
        var state = await connection.ExecuteScalarAsync<string?>(new CommandDefinition(
            StateSql, new { mailoutId }, cancellationToken: ct));

        if (state is null)
            return new MailoutChange(ChangeOutcome.NotFound);

        return state == target
            ? new MailoutChange(ChangeOutcome.Unchanged)
            : new MailoutChange(
                ChangeOutcome.Refused, $"The mailout is {state}, and a {state} mailout cannot be {verb}.");
    }

    private static Task<OperatorDelivery?> FindDeliveryAsync(
        NpgsqlConnection connection, Guid deliveryId, NpgsqlTransaction? transaction, CancellationToken ct) =>
        connection.QuerySingleOrDefaultAsync<OperatorDelivery>(new CommandDefinition(
            FindDeliverySql, new { deliveryId }, transaction, cancellationToken: ct));
}
