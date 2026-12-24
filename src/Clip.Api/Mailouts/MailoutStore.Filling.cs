using Dapper;

namespace Clip.Api.Mailouts;

public enum AppendOutcome
{
    NotFound,

    /// <summary>The recipients are in the mailout, whether this request put them there or an earlier one did.</summary>
    Appended,

    /// <summary>The mailout is sealed, cancelled or finished, and takes no more recipients.</summary>
    NotOpen,

    /// <summary>
    /// A delivery id already belongs to a recipient with different content, or to a recipient
    /// of another mailout.
    /// </summary>
    Conflict
}

public sealed record AppendResult(
    AppendOutcome Outcome, MailoutRecord? Mailout, int Added = 0, Guid? ConflictingId = null);

public enum SealOutcome
{
    NotFound,

    /// <summary>The mailout is complete and will be sent.</summary>
    Sealed,

    /// <summary>It was sealed before, with the same count.</summary>
    AlreadySealed,

    /// <summary>The mailout does not hold the number of recipients the app believes it sent.</summary>
    CountMismatch,

    /// <summary>The mailout holds nobody.</summary>
    Empty,

    /// <summary>The mailout was cancelled.</summary>
    Cancelled
}

public partial interface IMailoutStore
{
    /// <summary>
    /// Adds recipients to an open mailout. A recipient already there with the same content is
    /// left alone, so a batch can be sent again after a timeout.
    /// </summary>
    Task<AppendResult> AppendAsync(
        Guid appId, Guid mailoutId, IReadOnlyList<NewDelivery> deliveries, CancellationToken ct = default);

    /// <summary>
    /// Declares an open mailout complete, provided it holds exactly
    /// <paramref name="expectedCount"/> recipients.
    /// </summary>
    Task<(SealOutcome Outcome, MailoutRecord? Mailout)> SealAsync(
        Guid appId, Guid mailoutId, int expectedCount, DateTime now, CancellationToken ct = default);
}

public sealed partial class MailoutStore
{
    // Locks the mailout row for the length of the transaction. An append and a seal on the
    // same mailout therefore run one after the other, and a seal can never count the
    // recipients while a batch is half inserted.
    private const string LockMailoutSql = """
        select mailout_state
        from public.mailout
        where app_id = @appId and mailout_id = @mailoutId
        for update;
        """;

    // An id that was skipped as already present is a harmless repeat only if it is in this
    // mailout and what is stored matches what was sent. This finds one that is not.
    private const string FindMismatchSql = """
        select v.delivery_id
        from jsonb_array_elements(@rows::jsonb) as r(item)
        join public.delivery v
          on v.delivery_id = (r.item ->> 'id')::uuid
        where v.mailout_id <> @mailoutId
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
        update public.mailout
        set mailout_delivery_count = mailout_delivery_count + @added
        where mailout_id = @mailoutId;
        """;

    // The count is taken from the rows themselves at the moment of sealing, and written back,
    // so the number a sealed mailout reports is the number it holds.
    private const string SealSql = """
        update public.mailout
        set mailout_state = 'ready',
            mailout_sealed_at = @now,
            mailout_delivery_count = @count
        where mailout_id = @mailoutId;
        """;

    private const string CountDeliveriesSql =
        "select count(*)::int from public.delivery where mailout_id = @mailoutId;";

    public async Task<AppendResult> AppendAsync(
        Guid appId, Guid mailoutId, IReadOnlyList<NewDelivery> deliveries, CancellationToken ct = default)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        var state = await connection.ExecuteScalarAsync<string?>(new CommandDefinition(
            LockMailoutSql, new { appId, mailoutId }, transaction, cancellationToken: ct));

        if (state is null)
            return new AppendResult(AppendOutcome.NotFound, null);

        if (state != MailoutState.Open)
        {
            await transaction.RollbackAsync(ct);
            return new AppendResult(AppendOutcome.NotOpen, await FindAsync(connection, appId, mailoutId, ct));
        }

        var rows = Rows(deliveries);

        var added = await connection.ExecuteAsync(new CommandDefinition(
            InsertDeliveriesSql,
            new { mailoutId, rows, claimedBy = (string?)null, claimedAt = (DateTime?)null },
            transaction, cancellationToken: ct));

        if (added < deliveries.Count)
        {
            var mismatch = await connection.ExecuteScalarAsync<Guid?>(new CommandDefinition(
                FindMismatchSql, new { mailoutId, rows }, transaction, cancellationToken: ct));

            // One id claimed by two different recipients refuses the whole batch. Keeping the
            // rest would leave the app unable to tell which of its rows were stored.
            if (mismatch is not null)
            {
                await transaction.RollbackAsync(ct);
                return new AppendResult(
                    AppendOutcome.Conflict, await FindAsync(connection, appId, mailoutId, ct),
                    ConflictingId: mismatch);
            }
        }

        if (added > 0)
            await connection.ExecuteAsync(new CommandDefinition(
                AddToCountSql, new { mailoutId, added }, transaction, cancellationToken: ct));

        await transaction.CommitAsync(ct);

        return new AppendResult(
            AppendOutcome.Appended, await FindAsync(connection, appId, mailoutId, ct), added);
    }

    public async Task<(SealOutcome Outcome, MailoutRecord? Mailout)> SealAsync(
        Guid appId, Guid mailoutId, int expectedCount, DateTime now, CancellationToken ct = default)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        var state = await connection.ExecuteScalarAsync<string?>(new CommandDefinition(
            LockMailoutSql, new { appId, mailoutId }, transaction, cancellationToken: ct));

        if (state is null)
            return (SealOutcome.NotFound, null);

        var count = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            CountDeliveriesSql, new { mailoutId }, transaction, cancellationToken: ct));

        SealOutcome outcome;

        if (state == MailoutState.Cancelled)
            outcome = SealOutcome.Cancelled;
        else if (count != expectedCount)
            outcome = SealOutcome.CountMismatch;
        else if (state != MailoutState.Open)
            outcome = SealOutcome.AlreadySealed;
        else if (count == 0)
            outcome = SealOutcome.Empty;
        else
        {
            await connection.ExecuteAsync(new CommandDefinition(
                SealSql, new { mailoutId, now, count }, transaction, cancellationToken: ct));
            outcome = SealOutcome.Sealed;
        }

        await transaction.CommitAsync(ct);

        return (outcome, await FindAsync(connection, appId, mailoutId, ct));
    }
}
