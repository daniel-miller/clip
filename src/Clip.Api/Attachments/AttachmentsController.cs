using System.Text.RegularExpressions;

using Clip.Api.Clients;
using Clip.Api.Dispatches;

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;

namespace Clip.Api.Attachments;

/// <summary>
/// The files a dispatch sends with every message.
/// </summary>
[ApiController]
public sealed partial class AttachmentsController(
    IDispatchStore store, AttachmentFiles files, AttachmentSettings settings) : ControllerBase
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
    /// Uploads one file to an open dispatch, as multipart form data.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The form carries <c>file</c>, and optionally <c>disposition</c> (<c>attachment</c>, the
    /// default, or <c>inline</c>) and <c>contentId</c>. An inline image is shown where the
    /// html says <c>&lt;img src="cid:{contentId}"&gt;</c>; its content id defaults to its
    /// file name.
    /// </para>
    /// <para>
    /// A file is uploaded once and sent with every delivery of the dispatch. Uploading the
    /// same file again under the same name answers 200 with the first upload; a different
    /// file under a name already used is a 409.
    /// </para>
    /// </remarks>
    [HttpPost("dispatches/{dispatchId:guid}/attachments")]
    [RequestSizeLimit(64 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 64 * 1024 * 1024)]
    [ProducesResponseType(typeof(AttachmentResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(AttachmentResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Upload(
        Guid dispatchId,
        IFormFile? file,
        [FromForm] string? disposition,
        [FromForm] string? contentId,
        CancellationToken cancellationToken)
    {
        var client = ClientIdentity.From(User);
        if (client is null)
            return Unauthorized();

        if (!files.IsConfigured)
            return Problem(
                title: "Attachments are switched off.",
                statusCode: StatusCodes.Status503ServiceUnavailable,
                detail: "This Clip has no folder to keep attachments in (Clip:Attachments:Path).");

        // ── What was sent ──

        if (file is null || file.Length == 0)
            return Invalid("file", "Send the file as the 'file' part of a multipart form.");

        // Only the last segment of whatever the client called it, so a name can never be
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

        // Many clients upload everything as application/octet-stream. An inline image sent
        // under that type is not shown by most mail programs, so when the client did not say
        // what the file is, the extension does.
        if (contentType == Unknown && ByExtension.TryGetContentType(name, out var inferred))
            contentType = inferred;

        // ── Whose dispatch ──

        // Checked before a byte is written, so a stranger cannot fill the disk.
        if (await store.FindAsync(client.Id, dispatchId, cancellationToken) is null)
            return NoSuchDispatch();

        // ── Keep the bytes, then record them ──

        StoredFile stored;
        try
        {
            await using var content = file.OpenReadStream();
            stored = await files.SaveAsync(dispatchId, content, settings.MaxTotalBytes, cancellationToken);
        }
        catch (FileTooLargeException)
        {
            return TooLarge();
        }

        var (outcome, record) = await store.AttachAsync(
            client.Id, dispatchId,
            new NewAttachment(name, disposition, contentId, contentType, stored.Size, stored.Sha256),
            settings.MaxCount, settings.MaxTotalBytes, cancellationToken);

        return outcome switch
        {
            AttachOutcome.NotFound => NoSuchDispatch(),

            AttachOutcome.Attached => CreatedAtAction(nameof(List), new { dispatchId }, ToResponse(record!)),

            AttachOutcome.Replayed => Ok(ToResponse(record!)),

            AttachOutcome.NotOpen => Problem(
                title: "The dispatch is not open.",
                statusCode: StatusCodes.Status409Conflict,
                detail: "Files are added while a dispatch is open, before it is sealed. Open it "
                    + "with \"sealed\": false, upload its files, then seal it."),

            AttachOutcome.Conflict => Problem(
                title: "That name is already in use.",
                statusCode: StatusCodes.Status409Conflict,
                detail: $"The dispatch already has a different {record!.Disposition} file called "
                    + $"'{record.Name}'" + (record.ContentId is null ? "." : $" with the content id '{record.ContentId}'.")),

            AttachOutcome.TooMany => Problem(
                title: "The dispatch has too many files.",
                statusCode: StatusCodes.Status422UnprocessableEntity,
                detail: $"A dispatch carries at most {settings.MaxCount} files."),

            _ => TooLarge()
        };
    }

    [HttpGet("dispatches/{dispatchId:guid}/attachments")]
    [ProducesResponseType(typeof(List<AttachmentResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(Guid dispatchId, CancellationToken cancellationToken)
    {
        var client = ClientIdentity.From(User);
        if (client is null)
            return Unauthorized();

        var records = await store.ListAttachmentsAsync(client.Id, dispatchId, cancellationToken);

        return records is null ? NoSuchDispatch() : Ok(records.Select(ToResponse).ToList());
    }

    private ObjectResult TooLarge() => Problem(
        title: "The dispatch's files are too large.",
        statusCode: StatusCodes.Status413PayloadTooLarge,
        detail: $"The files of one dispatch may total {settings.MaxTotalMegabytes} MB, because "
            + "every one of them is sent with every message.");

    private ActionResult Invalid(string field, string message)
    {
        ModelState.AddModelError(field, message);
        return ValidationProblem(ModelState);
    }

    private ObjectResult NoSuchDispatch() => Problem(
        title: "No such dispatch",
        statusCode: StatusCodes.Status404NotFound,
        detail: "This client has no dispatch with that id.");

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
