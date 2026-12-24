using System.Text.RegularExpressions;

using Clip.Api.Apps;
using Clip.Api.Mailouts;

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;

namespace Clip.Api.Attachments;

/// <summary>
/// The files a mailout sends with every message.
/// </summary>
[ApiController]
public sealed partial class AttachmentsController(
    IMailoutStore store, AttachmentFiles files, AttachmentSettings settings) : ControllerBase
{
    public const string Attachment = "attachment";
    public const string Inline = "inline";

    private const string Unknown = "application/octet-stream";

    private static readonly FileExtensionContentTypeProvider ByExtension = new();

    [GeneratedRegex("^[A-Za-z0-9._@-]{1,200}$")]
    private static partial Regex ContentIdFormat();

    [GeneratedRegex("^[A-Za-z0-9!#$&^_.+-]{1,100}/[A-Za-z0-9!#$&^_.+-]{1,100}$")]
    private static partial Regex MediaType();

    /// <summary>
    /// Uploads one file to an open mailout, as multipart form data.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The form carries <c>file</c>, and optionally <c>disposition</c> (<c>attachment</c>, the
    /// default, or <c>inline</c>) and <c>contentId</c>. An inline image is shown where the
    /// html says <c>&lt;img src="cid:{contentId}"&gt;</c>; its content id defaults to its
    /// file name.
    /// </para>
    /// <para>
    /// A file is uploaded once and sent with every delivery of the mailout. Uploading the
    /// same file again under the same name answers 200 with the first upload; a different
    /// file under a name already used is a 409.
    /// </para>
    /// </remarks>
    [HttpPost("mailouts/{mailoutId:guid}/attachments")]
    [HttpPost("dispatches/{mailoutId:guid}/attachments", Order = 1)]
    [RequestSizeLimit(64 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 64 * 1024 * 1024)]
    [ProducesResponseType(typeof(AttachmentResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(AttachmentResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Upload(
        Guid mailoutId,
        IFormFile? file,
        [FromForm] string? disposition,
        [FromForm] string? contentId,
        CancellationToken cancellationToken)
    {
        var app = AppIdentity.From(User);
        if (app is null)
            return Unauthorized();

        if (!files.IsConfigured)
            return Problem(
                title: "Attachments are switched off.",
                statusCode: StatusCodes.Status503ServiceUnavailable,
                detail: "This Clip has no folder to keep attachments in (Clip:Attachments:Path).");

        // ── What was sent ──

        if (file is null || file.Length == 0)
            return Invalid("file", "Send the file as the 'file' part of a multipart form.");

        // Only the last segment of whatever the app called it, so a name can never be
        // read as a folder. It is stored and shown; it is never used to build a path.
        // Cut at either kind of separator, whatever this server runs on. Path.GetFileName only
        // knows the host's own: on Linux it would keep "..\..\evil.txt" whole, as one name.
        var offered = file.FileName ?? string.Empty;
        var name = offered[(offered.LastIndexOfAny(['/', '\\']) + 1)..].Trim();
        if (name.Length is 0 or > 255 || name.Any(char.IsControl))
            return Invalid("file", "The file needs a name of at most 255 characters.");

        disposition = string.IsNullOrWhiteSpace(disposition) ? Attachment : disposition.Trim().ToLowerInvariant();
        if (disposition is not (Attachment or Inline))
            return Invalid("disposition", "Use 'attachment' or 'inline'.");

        contentId = string.IsNullOrWhiteSpace(contentId) ? null : contentId.Trim();

        if (disposition == Attachment && contentId is not null)
            return Invalid("contentId", "Only an inline file has a content id.");

        if (disposition == Inline)
        {
            contentId ??= name;
            if (!ContentIdFormat().IsMatch(contentId))
                return Invalid("contentId",
                    "A content id is letters, digits, dots, hyphens, underscores and at signs, 200 at most. "
                    + "Send one if the file name has other characters.");
        }

        // Only a plain type/subtype is kept. The value is written back out into headers and,
        // by the shredder, into html, so anything else is replaced and never passed through.
        var contentType = MediaType().IsMatch(file.ContentType ?? string.Empty)
            ? file.ContentType!.ToLowerInvariant()
            : Unknown;

        // Many apps upload everything as application/octet-stream. An inline image sent
        // under that type is not shown by most mail programs, so when the app did not say
        // what the file is, the extension does.
        if (contentType == Unknown && ByExtension.TryGetContentType(name, out var inferred))
            contentType = inferred;

        // ── Whose mailout ──

        // Checked before a byte is written, so a stranger cannot fill the disk.
        if (await store.FindAsync(app.Id, mailoutId, cancellationToken) is null)
            return NoSuchMailout();

        // ── Keep the bytes, then record them ──

        StoredFile stored;
        try
        {
            await using var content = file.OpenReadStream();
            stored = await files.SaveAsync(mailoutId, content, settings.MaxTotalBytes, cancellationToken);
        }
        catch (FileTooLargeException)
        {
            return TooLarge();
        }

        var (outcome, record) = await store.AttachAsync(
            app.Id, mailoutId,
            new NewAttachment(name, disposition, contentId, contentType, stored.Size, stored.Sha256),
            settings.MaxCount, settings.MaxTotalBytes, cancellationToken);

        return outcome switch
        {
            AttachOutcome.NotFound => NoSuchMailout(),

            AttachOutcome.Attached => CreatedAtAction(nameof(List), new { mailoutId }, ToResponse(record!)),

            AttachOutcome.Replayed => Ok(ToResponse(record!)),

            AttachOutcome.NotOpen => Problem(
                title: "The mailout is not open.",
                statusCode: StatusCodes.Status409Conflict,
                detail: "Files are added while a mailout is open, before it is sealed. Open it "
                    + "with \"sealed\": false, upload its files, then seal it."),

            AttachOutcome.Conflict => Problem(
                title: "That name is already in use.",
                statusCode: StatusCodes.Status409Conflict,
                detail: $"The mailout already has a different {record!.Disposition} file called "
                    + $"'{record.Name}'" + (record.ContentId is null ? "." : $" with the content id '{record.ContentId}'.")),

            AttachOutcome.TooMany => Problem(
                title: "The mailout has too many files.",
                statusCode: StatusCodes.Status422UnprocessableEntity,
                detail: $"A mailout carries at most {settings.MaxCount} files."),

            _ => TooLarge()
        };
    }

    [HttpGet("mailouts/{mailoutId:guid}/attachments")]
    [HttpGet("dispatches/{mailoutId:guid}/attachments", Order = 1)]
    [ProducesResponseType(typeof(List<AttachmentResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(Guid mailoutId, CancellationToken cancellationToken)
    {
        var app = AppIdentity.From(User);
        if (app is null)
            return Unauthorized();

        var records = await store.ListAttachmentsAsync(app.Id, mailoutId, cancellationToken);

        return records is null ? NoSuchMailout() : Ok(records.Select(ToResponse).ToList());
    }

    private ObjectResult TooLarge() => Problem(
        title: "The mailout's files are too large.",
        statusCode: StatusCodes.Status413PayloadTooLarge,
        detail: $"The files of one mailout may total {settings.MaxTotalMegabytes} MB, because "
            + "every one of them is sent with every message.");

    private ActionResult Invalid(string field, string message)
    {
        ModelState.AddModelError(field, message);
        return ValidationProblem(ModelState);
    }

    private ObjectResult NoSuchMailout() => Problem(
        title: "No such mailout",
        statusCode: StatusCodes.Status404NotFound,
        detail: "This app has no mailout with that id.");

    private static AttachmentResponse ToResponse(AttachmentRecord record) => new()
    {
        AttachmentId = record.AttachmentId,
        Name = record.Name,
        Disposition = record.Disposition,
        ContentId = record.ContentId,
        ContentType = record.ContentType,
        Size = record.Size,
        Sha256 = Convert.ToHexStringLower(record.Sha256)
    };
}

public sealed class AttachmentResponse
{
    public Guid AttachmentId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Disposition { get; set; } = string.Empty;

    /// <summary>For an inline image, the name the html refers to it by.</summary>
    public string? ContentId { get; set; }

    public string ContentType { get; set; } = string.Empty;

    public long Size { get; set; }

    /// <summary>SHA-256 of the bytes Clip stored, to compare with the file that was sent.</summary>
    public string Sha256 { get; set; } = string.Empty;
}
