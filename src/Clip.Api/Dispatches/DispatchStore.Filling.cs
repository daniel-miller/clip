using Dapper;

namespace Clip.Api.Dispatches;

public enum AppendOutcome
{
    NotFound,

    /// <summary>The recipients are in the dispatch, whether this request put them there or an earlier one did.</summary>
    Appended,

    /// <summary>The dispatch is sealed, cancelled or finished, and takes no more recipients.</summary>
    NotOpen,

    /// <summary>
    /// A delivery id already belongs to a recipient with different content, or to a recipient
    /// of another dispatch.
    /// </summary>
    Conflict
}

public sealed record AppendResult(
    AppendOutcome Outcome, DispatchRecord? Dispatch, int Added = 0, Guid? ConflictingId = null);

public enum SealOutcome
{
    NotFound,

    /// <summary>The dispatch is complete and will be sent.</summary>
    Sealed,

    /// <summary>It was sealed before, with the same count.</summary>
    AlreadySealed,

    /// <summary>The dispatch does not hold the number of recipients the client believes it sent.</summary>
    CountMismatch,

    /// <summary>The dispatch holds nobody.</summary>
    Empty,

    /// <summary>The dispatch was cancelled.</summary>
    Cancelled
}

public partial interface IDispatchStore
{
    /// <summary>
    /// Adds recipients to an open dispatch. A recipient already there with the same content is
    /// left alone, so a batch can be sent again after a timeout.
    /// </summary>
    Task<AppendResult> AppendAsync(
        Guid clientId, Guid dispatchId, IReadOnlyList<NewDelivery> deliveries, CancellationToken ct = default);

    /// <summary>
    /// Declares an open dispatch complete, provided it holds exactly
    /// <paramref name="expectedCount"/> recipients.
    /// </summary>
    Task<(SealOutcome Outcome, DispatchRecord? Dispatch)> SealAsync(
        Guid clientId, Guid dispatchId, int expectedCount, DateTime now, CancellationToken ct = default);
}

public sealed partial class DispatchStore
{
    // Locks the dispatch row for the length of the transaction. An append and a seal on the
    // same dispatch therefore run one after the other, and a seal can never count the
    // recipients while a batch is half inserted.
    private const string LockDispatchSql = """
        select dispatch_state
        from public.dispatch
        where client_id = @clientId and dispatch_id = @dispatchId
        for update;
        """;

    // An id that was skipped as already present is a harmless repeat only if it is in this
    // dispatch and what is stored matches what was sent. This finds one that is not.
    private const string FindMismatchSql = """
        select v.delivery_id
        from jsonb_array_elements(@rows::jsonb) as r(item)
        join public.delivery v
          on v.delivery_id = (r.item ->> 'id')::uuid
        where v.dispatch_id <> @dispatchId
           or v.delivery_address is distinct from r.item ->> 'address'
           or v.delivery_name    is distinct from r.item ->> 'name'
           or v.delivery_subject is distinct from r.item ->> 'subject'
           or v.delivery_html    is distinct from r.item ->> 'html'
           or v.delivery_text    is distinct from r.item ->> 'text'
           or v.delivery_cc      is distinct from array(select jsonb_array_elements_text(r.item -> 'cc'))
           or v.delivery_bcc     is distinct from array(select jsonb_array_elements_text(r.item -> 'bcc'))
        limit 1;
        """;

    private const string AddToCountSql = """
        update public.dispatch
        set dispatch_delivery_count = dispatch_delivery_count + @added
        where dispatch_id = @dispatchId;
        """;

    // The count is taken from the rows themselves at the moment of sealing, and written back,
    // so the number a sealed dispatch reports is the number it holds.
    private const string SealSql = """
        update public.dispatch
        set dispatch_state = 'ready',
            dispatch_sealed_at = @now,
            dispatch_delivery_count = @count
        where dispatch_id = @dispatchId;
        """;

    private const string CountDeliveriesSql =
        "select count(*)::int from public.delivery where dispatch_id = @dispatchId;";

    public async Task<AppendResult> AppendAsync(
        Guid clientId, Guid dispatchId, IReadOnlyList<NewDelivery> deliveries, CancellationToken ct = default)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        var state = await connection.ExecuteScalarAsync<string?>(new CommandDefinition(
            LockDispatchSql, new { clientId, dispatchId }, transaction, cancellationToken: ct));

        if (state is null)
            return new AppendResult(AppendOutcome.NotFound, null);

        if (state != DispatchState.Open)
        {
            await transaction.RollbackAsync(ct);
            return new AppendResult(AppendOutcome.NotOpen, await FindAsync(connection, clientId, dispatchId, ct));
        }

        var rows = Rows(deliveries);

        var added = await connection.ExecuteAsync(new CommandDefinition(
            InsertDeliveriesSql,
            new { dispatchId, rows, claimedBy = (string?)null, claimedAt = (DateTime?)null },
            transaction, cancellationToken: ct));

        if (added < deliveries.Count)
        {
            var mismatch = await connection.ExecuteScalarAsync<Guid?>(new CommandDefinition(
                FindMismatchSql, new { dispatchId, rows }, transaction, cancellationToken: ct));

            // One id claimed by two different recipients refuses the whole batch. Keeping the
            // rest would leave the client unable to tell which of its rows were stored.
            if (mismatch is not null)
            {
                await transaction.RollbackAsync(ct);
                return new AppendResult(
                    AppendOutcome.Conflict, await FindAsync(connection, clientId, dispatchId, ct),
                    ConflictingId: mismatch);
            }
        }

        if (added > 0)
            await connection.ExecuteAsync(new CommandDefinition(
                AddToCountSql, new { dispatchId, added }, transaction, cancellationToken: ct));

        await transaction.CommitAsync(ct);

        return new AppendResult(
            AppendOutcome.Appended, await FindAsync(connection, clientId, dispatchId, ct), added);
    }

    public async Task<(SealOutcome Outcome, DispatchRecord? Dispatch)> SealAsync(
        Guid clientId, Guid dispatchId, int expectedCount, DateTime now, CancellationToken ct = default)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        var state = await connection.ExecuteScalarAsync<string?>(new CommandDefinition(
            LockDispatchSql, new { clientId, dispatchId }, transaction, cancellationToken: ct));

        if (state is null)
            return (SealOutcome.NotFound, null);

        var count = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            CountDeliveriesSql, new { dispatchId }, transaction, cancellationToken: ct));

        SealOutcome outcome;

        if (state == DispatchState.Cancelled)
            outcome = SealOutcome.Cancelled;
        else if (count != expectedCount)
            outcome = SealOutcome.CountMismatch;
        else if (state != DispatchState.Open)
            outcome = SealOutcome.AlreadySealed;
        else if (count == 0)
            outcome = SealOutcome.Empty;
        else
        {
            await connection.ExecuteAsync(new CommandDefinition(
                SealSql, new { dispatchId, now, count }, transaction, cancellationToken: ct));
            outcome = SealOutcome.Sealed;
        }

        await transaction.CommitAsync(ct);

        return (outcome, await FindAsync(connection, clientId, dispatchId, ct));
    }
}
