using Dapper;

namespace Clip.Api.Mailouts;

public sealed class AttachmentRecord
{
    public Guid AttachmentId { get; set; }

    public Guid MailoutId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Disposition { get; set; } = string.Empty;

    public string? ContentId { get; set; }

    public string ContentType { get; set; } = string.Empty;

    public long Size { get; set; }

    public byte[] Sha256 { get; set; } = [];
}

/// <summary>A file about to be attached to a mailout, already on disk.</summary>
public sealed record NewAttachment(
    string Name, string Disposition, string? ContentId, string ContentType, long Size, byte[] Sha256);

public enum AttachOutcome
{
    NotFound,

    Attached,

    /// <summary>The same file was attached before under the same name; nothing changed.</summary>
    Replayed,

    /// <summary>The mailout is sealed, cancelled or finished.</summary>
    NotOpen,

    /// <summary>The name, or the content id, already belongs to a different file.</summary>
    Conflict,

    /// <summary>The mailout already carries as many files as it may.</summary>
    TooMany,

    /// <summary>The file would take the mailout's files past the size they may total.</summary>
    TooLarge
}

public partial interface IMailoutStore
{
    Task<(AttachOutcome Outcome, AttachmentRecord? Attachment)> AttachAsync(
        Guid appId, Guid mailoutId, NewAttachment attachment, int maxCount, long maxTotalBytes,
        CancellationToken ct = default);

    /// <summary>A mailout's files in the order they were attached, or null when the app has no such mailout.</summary>
    Task<IReadOnlyList<AttachmentRecord>?> ListAttachmentsAsync(
        Guid appId, Guid mailoutId, CancellationToken ct = default);
}

public sealed partial class MailoutStore
{
    private const string AttachmentColumns = """
        mailout_attachment_id            as AttachmentId,
        mailout_id                       as MailoutId,
        mailout_attachment_name          as Name,
        mailout_attachment_disposition   as Disposition,
        mailout_attachment_content_id    as ContentId,
        mailout_attachment_content_type  as ContentType,
        mailout_attachment_size          as Size,
        mailout_attachment_sha256        as Sha256
        """;

    private const string SelectAttachmentsSql = $"""
        select {AttachmentColumns}
        from public.mailout_attachment
        where mailout_id = @mailoutId
        order by mailout_attachment_created_at, mailout_attachment_name;
        """;

    private const string InsertAttachmentSql = $"""
        insert into public.mailout_attachment (
            mailout_id, mailout_attachment_name, mailout_attachment_disposition,
            mailout_attachment_content_id, mailout_attachment_content_type,
            mailout_attachment_size, mailout_attachment_sha256)
        values (
            @mailoutId, @Name, @Disposition, @ContentId, @ContentType, @Size, @Sha256)
        returning {AttachmentColumns};
        """;

    public async Task<(AttachOutcome Outcome, AttachmentRecord? Attachment)> AttachAsync(
        Guid appId, Guid mailoutId, NewAttachment attachment, int maxCount, long maxTotalBytes,
        CancellationToken ct = default)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        // The same lock an append and a seal take, so the files of a mailout cannot change
        // while it is being sealed.
        var state = await connection.ExecuteScalarAsync<string?>(new CommandDefinition(
            LockMailoutSql, new { appId, mailoutId }, transaction, cancellationToken: ct));

        if (state is null)
            return (AttachOutcome.NotFound, null);

        var existing = (await connection.QueryAsync<AttachmentRecord>(new CommandDefinition(
            SelectAttachmentsSql, new { mailoutId }, transaction, cancellationToken: ct))).AsList();

        var sameName = existing.FirstOrDefault(x =>
            x.Disposition == attachment.Disposition && x.Name == attachment.Name);

        // The same file under the same name is a repeat of an earlier upload, whatever state
        // the mailout has reached since.
        if (sameName is not null)
            return sameName.Sha256.AsSpan().SequenceEqual(attachment.Sha256)
                && sameName.ContentId == attachment.ContentId
                ? (AttachOutcome.Replayed, sameName)
                : (AttachOutcome.Conflict, sameName);

        if (state != MailoutState.Open)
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
                mailoutId,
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
        Guid appId, Guid mailoutId, CancellationToken ct = default)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(ct);

        var owned = await connection.ExecuteScalarAsync<bool>(new CommandDefinition(
            "select exists (select 1 from public.mailout where app_id = @appId and mailout_id = @mailoutId);",
            new { appId, mailoutId }, cancellationToken: ct));

        if (!owned)
            return null;

        return (await connection.QueryAsync<AttachmentRecord>(new CommandDefinition(
            SelectAttachmentsSql, new { mailoutId }, cancellationToken: ct))).AsList();
    }
}
