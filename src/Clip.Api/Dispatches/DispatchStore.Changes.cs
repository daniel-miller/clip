using Dapper;

namespace Clip.Api.Dispatches;

public enum ChangeOutcome
{
    /// <summary>The client has no such dispatch.</summary>
    NotFound,

    /// <summary>The dispatch moved to the state that was asked for.</summary>
    Changed,

    /// <summary>The dispatch was already in the state that was asked for.</summary>
    Unchanged,

    /// <summary>The dispatch is in a state the change cannot be made from.</summary>
    Refused
}

public partial interface IDispatchStore
{
    /// <summary>
    /// Stops a dispatch: it is never offered to a worker again, and every delivery still
    /// waiting becomes cancelled. Deliveries already sent, or in a worker's hands at this
    /// moment, are left as they are.
    /// </summary>
    Task<(ChangeOutcome Outcome, DispatchRecord? Dispatch)> CancelAsync(
        Guid clientId, Guid dispatchId, string by, DateTime now, CancellationToken ct = default);

    /// <summary>Pauses a ready dispatch. Its deliveries are untouched.</summary>
    Task<(ChangeOutcome Outcome, DispatchRecord? Dispatch)> HoldAsync(
        Guid clientId, Guid dispatchId, string by, DateTime now, CancellationToken ct = default);

    /// <summary>Makes a held dispatch ready again.</summary>
    Task<(ChangeOutcome Outcome, DispatchRecord? Dispatch)> ReleaseAsync(
        Guid clientId, Guid dispatchId, DateTime now, CancellationToken ct = default);

    /// <summary>
    /// Cancels one recipient if it is still waiting, and returns the delivery as it stands
    /// afterwards, or null when the client has no such delivery. The caller reads the status
    /// to learn whether the cancel came in time.
    /// </summary>
    Task<DeliveryRecord?> CancelDeliveryAsync(
        Guid clientId, Guid dispatchId, Guid deliveryId, DateTime now, CancellationToken ct = default);
}

public sealed partial class DispatchStore
{
    private const string CancelDispatchSql = """
        update public.dispatch
        set dispatch_state = 'cancelled',
            dispatch_cancelled_at = @now,
            dispatch_cancelled_by = @by
        where client_id = @clientId
          and dispatch_id = @dispatchId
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

    private const string HoldSql = """
        update public.dispatch
        set dispatch_state = 'held',
            dispatch_held_at = @now,
            dispatch_held_by = @by
        where client_id = @clientId
          and dispatch_id = @dispatchId
          and dispatch_state = 'ready';
        """;

    private const string ReleaseSql = """
        update public.dispatch
        set dispatch_state = 'ready'
        where client_id = @clientId
          and dispatch_id = @dispatchId
          and dispatch_state = 'held';
        """;

    private const string CancelDeliverySql = """
        update public.delivery v
        set delivery_status = 'cancelled',
            delivery_updated_at = @now
        from public.dispatch d
        where d.dispatch_id = v.dispatch_id
          and d.client_id = @clientId
          and v.dispatch_id = @dispatchId
          and v.delivery_id = @deliveryId
          and v.delivery_status = 'pending';
        """;

    private const string SelectDeliverySql = """
        select
            v.delivery_id                  as DeliveryId,
            v.delivery_number              as Number,
            v.delivery_address             as Address,
            v.delivery_status              as Status,
            v.delivery_attempt_count       as Attempts,
            v.delivery_courier             as Courier,
            v.delivery_courier_message_id  as CourierMessageId,
            v.delivery_error               as Error,
            v.delivery_sent_at             as SentAt,
            v.delivery_settled_at          as SettledAt,
            v.delivery_updated_at          as UpdatedAt
        from public.delivery v
        join public.dispatch d on d.dispatch_id = v.dispatch_id
        where d.client_id = @clientId
          and v.dispatch_id = @dispatchId
          and v.delivery_id = @deliveryId;
        """;

    public async Task<(ChangeOutcome Outcome, DispatchRecord? Dispatch)> CancelAsync(
        Guid clientId, Guid dispatchId, string by, DateTime now, CancellationToken ct = default)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        // The dispatch and its waiting deliveries change together or not at all, so no
        // reader ever sees a cancelled dispatch that still has deliveries due.
        var changed = await connection.ExecuteAsync(new CommandDefinition(
            CancelDispatchSql, new { clientId, dispatchId, by, now }, transaction, cancellationToken: ct));

        if (changed == 1)
            await connection.ExecuteAsync(new CommandDefinition(
                CancelDeliveriesSql, new { dispatchId, now }, transaction, cancellationToken: ct));

        await transaction.CommitAsync(ct);

        var record = await FindAsync(connection, clientId, dispatchId, ct);
        return (Outcome(changed, record, DispatchState.Cancelled), record);
    }

    public Task<(ChangeOutcome Outcome, DispatchRecord? Dispatch)> HoldAsync(
        Guid clientId, Guid dispatchId, string by, DateTime now, CancellationToken ct = default) =>
        MoveAsync(HoldSql, new { clientId, dispatchId, by, now }, clientId, dispatchId, DispatchState.Held, ct);

    public Task<(ChangeOutcome Outcome, DispatchRecord? Dispatch)> ReleaseAsync(
        Guid clientId, Guid dispatchId, DateTime now, CancellationToken ct = default) =>
        MoveAsync(ReleaseSql, new { clientId, dispatchId, now }, clientId, dispatchId, DispatchState.Ready, ct);

    public async Task<DeliveryRecord?> CancelDeliveryAsync(
        Guid clientId, Guid dispatchId, Guid deliveryId, DateTime now, CancellationToken ct = default)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(ct);

        var parameters = new { clientId, dispatchId, deliveryId, now };

        await connection.ExecuteAsync(
            new CommandDefinition(CancelDeliverySql, parameters, cancellationToken: ct));

        return await connection.QuerySingleOrDefaultAsync<DeliveryRecord>(
            new CommandDefinition(SelectDeliverySql, parameters, cancellationToken: ct));
    }

    private async Task<(ChangeOutcome Outcome, DispatchRecord? Dispatch)> MoveAsync(
        string sql, object parameters, Guid clientId, Guid dispatchId, string target, CancellationToken ct)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(ct);

        var changed = await connection.ExecuteAsync(
            new CommandDefinition(sql, parameters, cancellationToken: ct));

        var record = await FindAsync(connection, clientId, dispatchId, ct);
        return (Outcome(changed, record, target), record);
    }

    private static ChangeOutcome Outcome(int changed, DispatchRecord? record, string target)
    {
        if (record is null)
            return ChangeOutcome.NotFound;

        if (changed == 1)
            return ChangeOutcome.Changed;

        // Nothing was updated. Asking for the state a dispatch is already in is a repeat and
        // not an error, which keeps these calls safe to send twice.
        return record.State == target ? ChangeOutcome.Unchanged : ChangeOutcome.Refused;
    }
}
