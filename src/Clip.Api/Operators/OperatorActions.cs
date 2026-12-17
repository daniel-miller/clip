using Clip.Api.Delivering;
using Clip.Api.Dispatches;

using Dapper;

using Npgsql;

namespace Clip.Api.Operators;

/// <summary>What became of an operator's change to a dispatch.</summary>
/// <param name="Outcome">Whether it was made.</param>
/// <param name="Reason">Why not, when it was refused.</param>
/// <param name="Retried">How many deliveries a retry put back in the queue.</param>
public sealed record DispatchChange(ChangeOutcome Outcome, string? Reason = null, int Retried = 0);

/// <summary>What became of an operator's change to one delivery.</summary>
/// <param name="Outcome">Whether it was made.</param>
/// <param name="Delivery">The delivery as it now stands, or null when there is none.</param>
/// <param name="DispatchId">The dispatch the delivery belongs to.</param>
/// <param name="Reason">Why not, when it was refused.</param>
public sealed record DeliveryChange(
    ChangeOutcome Outcome, OperatorDelivery? Delivery = null, Guid? DispatchId = null, string? Reason = null);

/// <summary>
/// The changes an operator can make. Unlike a client's, they reach any client's dispatch.
/// </summary>
public interface IOperatorActions
{
    /// <summary>Pauses a ready dispatch. Its deliveries are untouched.</summary>
    Task<DispatchChange> HoldAsync(Guid dispatchId, string by, DateTime now, CancellationToken ct = default);

    /// <summary>Makes a held dispatch ready again.</summary>
    Task<DispatchChange> ReleaseAsync(Guid dispatchId, CancellationToken ct = default);

    /// <summary>
    /// Stops a dispatch and cancels every delivery still waiting. Deliveries already sent, or
    /// in a worker's hands at this moment, are left as they are.
    /// </summary>
    Task<DispatchChange> CancelAsync(Guid dispatchId, string by, DateTime now, CancellationToken ct = default);

    /// <summary>
    /// Puts back in the queue every delivery of a dispatch that failed or was rejected before
    /// the courier ever took it. Mail the courier accepted and then bounced is left alone:
    /// sending that again is a decision to make one recipient at a time.
    /// </summary>
    Task<DispatchChange> RetryAsync(Guid dispatchId, DateTime now, CancellationToken ct = default);

    /// <summary>Cancels one delivery if it is still waiting.</summary>
    Task<DeliveryChange> CancelDeliveryAsync(Guid deliveryId, DateTime now, CancellationToken ct = default);

    /// <summary>
    /// Puts one failed or rejected delivery back in the queue, with its attempts counted
    /// from nothing. A completed dispatch becomes ready again so a worker picks it up.
    /// </summary>
    Task<DeliveryChange> RetryDeliveryAsync(Guid deliveryId, DateTime now, CancellationToken ct = default);
}

public sealed class OperatorActions(NpgsqlDataSource dataSource) : IOperatorActions
{
    private const string HoldSql = """
        update public.dispatch
        set dispatch_state = 'held',
            dispatch_held_at = @now,
            dispatch_held_by = @by
        where dispatch_id = @dispatchId
          and dispatch_state = 'ready';
        """;

    private const string ReleaseSql = """
        update public.dispatch
        set dispatch_state = 'ready'
        where dispatch_id = @dispatchId
          and dispatch_state = 'held';
        """;

    private const string CancelSql = """
        update public.dispatch
        set dispatch_state = 'cancelled',
            dispatch_cancelled_at = @now,
            dispatch_cancelled_by = @by
        where dispatch_id = @dispatchId
          and dispatch_state in ('open', 'ready', 'held');
        """;

    // Only pending rows. A delivery a worker has claimed is already on its way to the
    // courier, and calling it cancelled would be recording something that did not happen.
    private const string CancelDeliveriesSql = """
        update public.delivery
        set delivery_status = 'cancelled',
            delivery_updated_at = @now
        where dispatch_id = @dispatchId
          and delivery_status = 'pending';
        """;

    private const string StateSql = """
        select dispatch_state from public.dispatch where dispatch_id = @dispatchId;
        """;

    // The dispatch row is locked for the length of the change, so the retention sweep cannot
    // remove the bodies of a dispatch between the check and the retry.
    private const string LockDispatchSql = """
        select
            dispatch_state               as State,
            dispatch_swept_at is not null as Swept
        from public.dispatch
        where dispatch_id = @dispatchId
        for update;
        """;

    private const string LockDeliverySql = """
        select
            v.dispatch_id                   as DispatchId,
            v.delivery_status               as Status,
            d.dispatch_state                as State,
            d.dispatch_swept_at is not null as Swept
        from public.delivery v
        join public.dispatch d on d.dispatch_id = v.dispatch_id
        where v.delivery_id = @deliveryId
        for update of v, d;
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
        where dispatch_id = @dispatchId
          and delivery_status in ('failed', 'rejected')
          and delivery_sent_at is null;
        """;

    private const string ReopenSql = """
        update public.dispatch
        set dispatch_state = 'ready',
            dispatch_completed_at = null
        where dispatch_id = @dispatchId
          and dispatch_state = 'completed';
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
        public Guid DispatchId { get; set; }

        public string Status { get; set; } = string.Empty;

        public string State { get; set; } = string.Empty;

        public bool Swept { get; set; }
    }

    public Task<DispatchChange> HoldAsync(
        Guid dispatchId, string by, DateTime now, CancellationToken ct = default) =>
        MoveAsync(HoldSql, new { dispatchId, by, now }, dispatchId, DispatchState.Held, "put on hold", ct);

    public Task<DispatchChange> ReleaseAsync(Guid dispatchId, CancellationToken ct = default) =>
        MoveAsync(ReleaseSql, new { dispatchId }, dispatchId, DispatchState.Ready, "released", ct);

    public async Task<DispatchChange> CancelAsync(
        Guid dispatchId, string by, DateTime now, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        // The dispatch and its waiting deliveries change together or not at all, so no
        // reader ever sees a cancelled dispatch that still has deliveries due.
        var changed = await connection.ExecuteAsync(new CommandDefinition(
            CancelSql, new { dispatchId, by, now }, transaction, cancellationToken: ct));

        if (changed == 1)
            await connection.ExecuteAsync(new CommandDefinition(
                CancelDeliveriesSql, new { dispatchId, now }, transaction, cancellationToken: ct));

        await transaction.CommitAsync(ct);

        return changed == 1
            ? new DispatchChange(ChangeOutcome.Changed)
            : await UnmovedAsync(connection, dispatchId, DispatchState.Cancelled, "cancelled", ct);
    }

    public async Task<DispatchChange> RetryAsync(Guid dispatchId, DateTime now, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        var dispatch = await connection.QuerySingleOrDefaultAsync<Locked>(new CommandDefinition(
            LockDispatchSql, new { dispatchId }, transaction, cancellationToken: ct));

        if (dispatch is null)
            return new DispatchChange(ChangeOutcome.NotFound);

        if (Unsendable(dispatch) is { } reason)
            return new DispatchChange(ChangeOutcome.Refused, reason);

        var retried = await connection.ExecuteAsync(new CommandDefinition(
            RetryUnsentSql, new { dispatchId, now }, transaction, cancellationToken: ct));

        if (retried > 0)
            await connection.ExecuteAsync(new CommandDefinition(
                ReopenSql, new { dispatchId }, transaction, cancellationToken: ct));

        await transaction.CommitAsync(ct);

        return new DispatchChange(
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

        var dispatchId = await connection.ExecuteScalarAsync<Guid>(new CommandDefinition(
            "select dispatch_id from public.delivery where delivery_id = @deliveryId;",
            new { deliveryId }, cancellationToken: ct));

        if (changed == 1)
            return new DeliveryChange(ChangeOutcome.Changed, delivery, dispatchId);

        return delivery.Status == DeliveryStatus.Cancelled
            ? new DeliveryChange(ChangeOutcome.Unchanged, delivery, dispatchId)
            : new DeliveryChange(
                ChangeOutcome.Refused, delivery, dispatchId,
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
                await FindDeliveryAsync(connection, deliveryId, transaction, ct), locked.DispatchId);

        if (reason is null && locked.Status is not (DeliveryStatus.Failed or DeliveryStatus.Rejected))
            reason = $"The delivery is {locked.Status}, and only a failed or rejected delivery "
                + "can be sent again.";

        if (reason is not null)
            return new DeliveryChange(
                ChangeOutcome.Refused,
                await FindDeliveryAsync(connection, deliveryId, transaction, ct), locked.DispatchId, reason);

        await connection.ExecuteAsync(new CommandDefinition(
            RetryDeliverySql, new { deliveryId, now }, transaction, cancellationToken: ct));

        await connection.ExecuteAsync(new CommandDefinition(
            ReopenSql, new { dispatchId = locked.DispatchId }, transaction, cancellationToken: ct));

        var delivery = await FindDeliveryAsync(connection, deliveryId, transaction, ct);
        await transaction.CommitAsync(ct);

        return new DeliveryChange(ChangeOutcome.Changed, delivery, locked.DispatchId);
    }

    /// <summary>Why nothing of this dispatch can be sent again, or null when it can.</summary>
    private static string? Unsendable(Locked dispatch)
    {
        if (dispatch.State is DispatchState.Open or DispatchState.Cancelled)
            return $"The dispatch is {dispatch.State}, and nothing of a {dispatch.State} dispatch is sent.";

        return dispatch.Swept
            ? "The message bodies of this dispatch were removed to save space, so there is nothing left to send."
            : null;
    }

    private async Task<DispatchChange> MoveAsync(
        string sql, object parameters, Guid dispatchId, string target, string verb, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        var changed = await connection.ExecuteAsync(new CommandDefinition(sql, parameters, cancellationToken: ct));

        return changed == 1
            ? new DispatchChange(ChangeOutcome.Changed)
            : await UnmovedAsync(connection, dispatchId, target, verb, ct);
    }

    // Nothing was updated. Asking for the state a dispatch is already in is a repeat and not
    // an error, which keeps these calls safe to send twice.
    private static async Task<DispatchChange> UnmovedAsync(
        NpgsqlConnection connection, Guid dispatchId, string target, string verb, CancellationToken ct)
    {
        var state = await connection.ExecuteScalarAsync<string?>(new CommandDefinition(
            StateSql, new { dispatchId }, cancellationToken: ct));

        if (state is null)
            return new DispatchChange(ChangeOutcome.NotFound);

        return state == target
            ? new DispatchChange(ChangeOutcome.Unchanged)
            : new DispatchChange(
                ChangeOutcome.Refused, $"The dispatch is {state}, and a {state} dispatch cannot be {verb}.");
    }

    private static Task<OperatorDelivery?> FindDeliveryAsync(
        NpgsqlConnection connection, Guid deliveryId, NpgsqlTransaction? transaction, CancellationToken ct) =>
        connection.QuerySingleOrDefaultAsync<OperatorDelivery>(new CommandDefinition(
            FindDeliverySql, new { deliveryId }, transaction, cancellationToken: ct));
}
