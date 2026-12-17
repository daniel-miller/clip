using Dapper;

namespace Clip.Api.Dispatches;

public sealed class AttachmentRecord
{
    public Guid AttachmentId { get; set; }

    public Guid DispatchId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Disposition { get; set; } = string.Empty;

    public string? ContentId { get; set; }

    public string ContentType { get; set; } = string.Empty;

    public long Size { get; set; }

    public byte[] Sha256 { get; set; } = [];
}

/// <summary>A file about to be attached to a dispatch, already on disk.</summary>
public sealed record NewAttachment(
    string Name, string Disposition, string? ContentId, string ContentType, long Size, byte[] Sha256);

public enum AttachOutcome
{
    NotFound,

    Attached,

    /// <summary>The same file was attached before under the same name; nothing changed.</summary>
    Replayed,

    /// <summary>The dispatch is sealed, cancelled or finished.</summary>
    NotOpen,

    /// <summary>The name, or the content id, already belongs to a different file.</summary>
    Conflict,

    /// <summary>The dispatch already carries as many files as it may.</summary>
    TooMany,

    /// <summary>The file would take the dispatch's files past the size they may total.</summary>
    TooLarge
}

public partial interface IDispatchStore
{
    Task<(AttachOutcome Outcome, AttachmentRecord? Attachment)> AttachAsync(
        Guid clientId, Guid dispatchId, NewAttachment attachment, int maxCount, long maxTotalBytes,
        CancellationToken ct = default);

    /// <summary>A dispatch's files in the order they were attached, or null when the client has no such dispatch.</summary>
    Task<IReadOnlyList<AttachmentRecord>?> ListAttachmentsAsync(
        Guid clientId, Guid dispatchId, CancellationToken ct = default);
}

public sealed partial class DispatchStore
{
    private const string AttachmentColumns = """
        dispatch_attachment_id            as AttachmentId,
        dispatch_id                       as DispatchId,
        dispatch_attachment_name          as Name,
        dispatch_attachment_disposition   as Disposition,
        dispatch_attachment_content_id    as ContentId,
        dispatch_attachment_content_type  as ContentType,
        dispatch_attachment_size          as Size,
        dispatch_attachment_sha256        as Sha256
        """;

    private const string SelectAttachmentsSql = $"""
        select {AttachmentColumns}
        from public.dispatch_attachment
        where dispatch_id = @dispatchId
        order by dispatch_attachment_created_at, dispatch_attachment_name;
        """;

    private const string InsertAttachmentSql = $"""
        insert into public.dispatch_attachment (
            dispatch_id, dispatch_attachment_name, dispatch_attachment_disposition,
            dispatch_attachment_content_id, dispatch_attachment_content_type,
            dispatch_attachment_size, dispatch_attachment_sha256)
        values (
            @dispatchId, @Name, @Disposition, @ContentId, @ContentType, @Size, @Sha256)
        returning {AttachmentColumns};
        """;

    public async Task<(AttachOutcome Outcome, AttachmentRecord? Attachment)> AttachAsync(
        Guid clientId, Guid dispatchId, NewAttachment attachment, int maxCount, long maxTotalBytes,
        CancellationToken ct = default)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        // The same lock an append and a seal take, so the files of a dispatch cannot change
        // while it is being sealed.
        var state = await connection.ExecuteScalarAsync<string?>(new CommandDefinition(
            LockDispatchSql, new { clientId, dispatchId }, transaction, cancellationToken: ct));

        if (state is null)
            return (AttachOutcome.NotFound, null);

        var existing = (await connection.QueryAsync<AttachmentRecord>(new CommandDefinition(
            SelectAttachmentsSql, new { dispatchId }, transaction, cancellationToken: ct))).AsList();

        var sameName = existing.FirstOrDefault(x =>
            x.Disposition == attachment.Disposition && x.Name == attachment.Name);

        // The same file under the same name is a repeat of an earlier upload, whatever state
        // the dispatch has reached since.
        if (sameName is not null)
            return sameName.Sha256.AsSpan().SequenceEqual(attachment.Sha256)
                && sameName.ContentId == attachment.ContentId
                ? (AttachOutcome.Replayed, sameName)
                : (AttachOutcome.Conflict, sameName);

        if (state != DispatchState.Open)
            return (AttachOutcome.NotOpen, null);

        var sameContentId = attachment.ContentId is null
            ? null
            : existing.FirstOrDefault(x => x.ContentId == attachment.ContentId);

        if (sameContentId is not null)
            return (AttachOutcome.Conflict, sameContentId);

        if (existing.Count >= maxCount)
            return (AttachOutcome.TooMany, null);

        if (existing.Sum(x => x.Size) + attachment.Size > maxTotalBytes)
            return (AttachOutcome.TooLarge, null);

        var created = await connection.QuerySingleAsync<AttachmentRecord>(new CommandDefinition(
            InsertAttachmentSql,
            new
            {
                dispatchId,
                attachment.Name,
                attachment.Disposition,
                attachment.ContentId,
                attachment.ContentType,
                attachment.Size,
                attachment.Sha256
            },
            transaction, cancellationToken: ct));

        await transaction.CommitAsync(ct);

        return (AttachOutcome.Attached, created);
    }

    public async Task<IReadOnlyList<AttachmentRecord>?> ListAttachmentsAsync(
        Guid clientId, Guid dispatchId, CancellationToken ct = default)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(ct);

        var owned = await connection.ExecuteScalarAsync<bool>(new CommandDefinition(
            "select exists (select 1 from public.dispatch where client_id = @clientId and dispatch_id = @dispatchId);",
            new { clientId, dispatchId }, cancellationToken: ct));

        if (!owned)
            return null;

        return (await connection.QueryAsync<AttachmentRecord>(new CommandDefinition(
            SelectAttachmentsSql, new { dispatchId }, cancellationToken: ct))).AsList();
    }
}
