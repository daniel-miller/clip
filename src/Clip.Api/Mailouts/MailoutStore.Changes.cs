using Dapper;

namespace Clip.Api.Mailouts;

public enum ChangeOutcome
{
    /// <summary>The app has no such mailout.</summary>
    NotFound,

    /// <summary>The mailout moved to the state that was asked for.</summary>
    Changed,

    /// <summary>The mailout was already in the state that was asked for.</summary>
    Unchanged,

    /// <summary>The mailout is in a state the change cannot be made from.</summary>
    Refused
}

public partial interface IMailoutStore
{
    /// <summary>
    /// Stops a mailout: it is never offered to a worker again, and every delivery still
    /// waiting becomes cancelled. Deliveries already sent, or in a worker's hands at this
    /// moment, are left as they are.
    /// </summary>
    Task<(ChangeOutcome Outcome, MailoutRecord? Mailout)> CancelAsync(
        Guid appId, Guid mailoutId, string by, DateTime now, CancellationToken ct = default);

    /// <summary>Pauses a ready mailout. Its deliveries are untouched.</summary>
    Task<(ChangeOutcome Outcome, MailoutRecord? Mailout)> HoldAsync(
        Guid appId, Guid mailoutId, string by, DateTime now, CancellationToken ct = default);

    /// <summary>Makes a held mailout ready again.</summary>
    Task<(ChangeOutcome Outcome, MailoutRecord? Mailout)> ReleaseAsync(
        Guid appId, Guid mailoutId, DateTime now, CancellationToken ct = default);

    /// <summary>
    /// Cancels one recipient if it is still waiting, and returns the delivery as it stands
    /// afterwards, or null when the app has no such delivery. The caller reads the status
    /// to learn whether the cancel came in time.
    /// </summary>
    Task<DeliveryRecord?> CancelDeliveryAsync(
        Guid appId, Guid mailoutId, Guid deliveryId, DateTime now, CancellationToken ct = default);
}

public sealed partial class MailoutStore
{
    private const string CancelMailoutSql = """
        update public.mailout
        set mailout_state = 'cancelled',
            mailout_cancelled_at = @now,
            mailout_cancelled_by = @by
        where app_id = @appId
          and mailout_id = @mailoutId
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

    private const string HoldSql = """
        update public.mailout
        set mailout_state = 'held',
            mailout_held_at = @now,
            mailout_held_by = @by
        where app_id = @appId
          and mailout_id = @mailoutId
          and mailout_state = 'ready';
        """;

    private const string ReleaseSql = """
        update public.mailout
        set mailout_state = 'ready'
        where app_id = @appId
          and mailout_id = @mailoutId
          and mailout_state = 'held';
        """;

    private const string CancelDeliverySql = """
        update public.delivery v
        set delivery_status = 'cancelled',
            delivery_updated_at = @now
        from public.mailout m
        where m.mailout_id = v.mailout_id
          and m.app_id = @appId
          and v.mailout_id = @mailoutId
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
        join public.mailout m on m.mailout_id = v.mailout_id
        where m.app_id = @appId
          and v.mailout_id = @mailoutId
          and v.delivery_id = @deliveryId;
        """;

    public async Task<(ChangeOutcome Outcome, MailoutRecord? Mailout)> CancelAsync(
        Guid appId, Guid mailoutId, string by, DateTime now, CancellationToken ct = default)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        // The mailout and its waiting deliveries change together or not at all, so no
        // reader ever sees a cancelled mailout that still has deliveries due.
        var changed = await connection.ExecuteAsync(new CommandDefinition(
            CancelMailoutSql, new { appId, mailoutId, by, now }, transaction, cancellationToken: ct));

        if (changed == 1)
            await connection.ExecuteAsync(new CommandDefinition(
                CancelDeliveriesSql, new { mailoutId, now }, transaction, cancellationToken: ct));

        await transaction.CommitAsync(ct);

        var record = await FindAsync(connection, appId, mailoutId, ct);
        return (Outcome(changed, record, MailoutState.Cancelled), record);
    }

    public Task<(ChangeOutcome Outcome, MailoutRecord? Mailout)> HoldAsync(
        Guid appId, Guid mailoutId, string by, DateTime now, CancellationToken ct = default) =>
        MoveAsync(HoldSql, new { appId, mailoutId, by, now }, appId, mailoutId, MailoutState.Held, ct);

    public Task<(ChangeOutcome Outcome, MailoutRecord? Mailout)> ReleaseAsync(
        Guid appId, Guid mailoutId, DateTime now, CancellationToken ct = default) =>
        MoveAsync(ReleaseSql, new { appId, mailoutId, now }, appId, mailoutId, MailoutState.Ready, ct);

    public async Task<DeliveryRecord?> CancelDeliveryAsync(
        Guid appId, Guid mailoutId, Guid deliveryId, DateTime now, CancellationToken ct = default)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(ct);

        var parameters = new { appId, mailoutId, deliveryId, now };

        await connection.ExecuteAsync(
            new CommandDefinition(CancelDeliverySql, parameters, cancellationToken: ct));

        return await connection.QuerySingleOrDefaultAsync<DeliveryRecord>(
            new CommandDefinition(SelectDeliverySql, parameters, cancellationToken: ct));
    }

    private async Task<(ChangeOutcome Outcome, MailoutRecord? Mailout)> MoveAsync(
        string sql, object parameters, Guid appId, Guid mailoutId, string target, CancellationToken ct)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(ct);

        var changed = await connection.ExecuteAsync(
            new CommandDefinition(sql, parameters, cancellationToken: ct));

        var record = await FindAsync(connection, appId, mailoutId, ct);
        return (Outcome(changed, record, target), record);
    }

    private static ChangeOutcome Outcome(int changed, MailoutRecord? record, string target)
    {
        if (record is null)
            return ChangeOutcome.NotFound;

        if (changed == 1)
            return ChangeOutcome.Changed;

        // Nothing was updated. Asking for the state a mailout is already in is a repeat and
        // not an error, which keeps these calls safe to send twice.
        return record.State == target ? ChangeOutcome.Unchanged : ChangeOutcome.Refused;
    }
}
