using System.Text;
using System.Text.Json;

namespace Clip.Api.Mail;

public sealed record ShredderOptions
{
    /// <summary>
    /// Where the shredded mail is written, or blank to write nothing and only log.
    /// </summary>
    /// <remarks>
    /// A log line tells you a message was composed. Opening the file tells you whether it
    /// looks right, which is what you want to know while developing.
    /// </remarks>
    public string? Path { get; init; }

    /// <summary>
    /// How many files to keep before the oldest are removed. Zero or less keeps them all.
    /// </summary>
    /// <remarks>
    /// One mailout can be 20,000 messages, and nobody reads the six hundredth. Bounded here
    /// so the folder never depends on a cleanup script somebody has to remember. Five hundred
    /// is also the most the shredded mail page lists, so everything kept can be seen there.
    /// </remarks>
    public int Keep { get; init; } = 500;
}

/// <summary>
/// The courier that eats the mail.
/// </summary>
/// <remarks>
/// <para>
/// This is the safety valve. A developer's clone and the test environment run the whole path -
/// accept, hold, claim, send, record - and then hand the finished message to something that
/// will not deliver it. Nothing about the run is faked except the last step.
/// </para>
/// <para>
/// It is the default, and it carries every domain. Naming a real courier is a deliberate act
/// of configuration, so a config copied from somewhere else fails closed.
/// </para>
/// </remarks>
public sealed class ShredderCourier(ShredderOptions options, ILogger<ShredderCourier> logger) : ICourier
{
    /// <summary>The marker that opens a shredded file, followed by what a listing needs.</summary>
    public const string HeaderPrefix = "<!-- shredded ";

    public string Name => "shredder";

    public bool Sends => false;

    public bool Carries(string domain) => true;

    public Task<CourierResult> SendAsync(
        CourierMessage message, CancellationToken cancellationToken = default)
    {
        // Shaped like a Mailgun identifier so nothing downstream has to special-case it, and
        // unmistakable to anybody reading a delivery row.
        var messageId = $"<{Guid.CreateVersion7():N}@shredder.invalid>";

        var written = Write(message, messageId);

        logger.LogInformation(
            "Shredded a message from {From} to {To} ({Cc} cc, {Bcc} bcc), subject {Subject}. {Written}",
            message.From,
            message.To,
            message.Cc.Count,
            message.Bcc.Count,
            message.Subject,
            written is null ? "Not written to disk." : $"Written to {written}.");

        return Task.FromResult(CourierResult.Queued(messageId) with { Reason = Reason(message) });
    }

    /// <summary>
    /// Why the message came here: what whoever passed it on said, or else that the shredder is
    /// the courier in force.
    /// </summary>
    private static DeliveryReason Reason(CourierMessage message) =>
        message.ShreddedBecause ?? new DeliveryReason(DeliveryReason.Shredder);

    /// <summary>Writes the message as a file, and returns where, or null if disabled.</summary>
    private string? Write(CourierMessage message, string messageId)
    {
        if (string.IsNullOrWhiteSpace(options.Path))
            return null;

        try
        {
            Directory.CreateDirectory(options.Path);

            // Two hex identifiers and nothing else, so a file name can never express a path.
            var name = $"{message.DeliveryId:N}-{messageId.Trim('<', '>').Split('@')[0]}.html";
            var path = Path.Combine(options.Path, name);

            File.WriteAllText(path, Document(message), Encoding.UTF8);

            Prune();

            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A shredder that cannot write is still a shredder. Failing a send over a file
            // that exists only to be looked at would be the tail wagging the dog.
            logger.LogWarning(ex, "Could not write the shredded message to {Path}.", options.Path);

            return null;
        }
    }

    /// <summary>
    /// The message as one file: a machine-readable header, the envelope as a header block,
    /// then the HTML body as it was sent, so opening it in a browser shows what the recipient
    /// would have seen and a listing can describe it without parsing the markup.
    /// </summary>
    private static string Document(CourierMessage message)
    {
        var envelope = new StringBuilder();

        envelope.AppendLine(Header(message));
        envelope.AppendLine("<pre style=\"background:#f5f5f5;padding:12px;font:13px/1.5 monospace\">");
        envelope.AppendLine($"From:     {Escaped(message.From)}");

        if (!string.IsNullOrWhiteSpace(message.Sender))
            envelope.AppendLine($"Sender:   {Escaped(message.Sender)}");

        if (!string.IsNullOrWhiteSpace(message.ReplyTo))
            envelope.AppendLine($"Reply-To: {Escaped(message.ReplyTo)}");

        envelope.AppendLine($"To:       {Escaped(message.To)}");

        if (message.Cc.Count > 0)
            envelope.AppendLine($"Cc:       {Escaped(string.Join(", ", message.Cc))}");

        if (message.Bcc.Count > 0)
            envelope.AppendLine($"Bcc:      {Escaped(string.Join(", ", message.Bcc))}");

        envelope.AppendLine($"Subject:  {Escaped(message.Subject)}");

        if (!string.IsNullOrWhiteSpace(message.Tag))
            envelope.AppendLine($"Tag:      {Escaped(message.Tag)}");

        if (!string.IsNullOrWhiteSpace(message.Priority))
            envelope.AppendLine($"Priority: {Escaped(message.Priority)}");

        foreach (var variable in message.Variables)
            envelope.AppendLine($"v:{Escaped(variable.Key)} = {Escaped(variable.Value)}");

        foreach (var attachment in message.Attachments)
            envelope.AppendLine(attachment.IsInline
                ? $"Inline:   {Escaped(attachment.Name)} as cid:{Escaped(attachment.ContentId!)} ({Size(attachment)})"
                : $"Attached: {Escaped(attachment.Name)} ({Size(attachment)})");

        envelope.AppendLine("</pre>");

        // The text alternative when there is no HTML.
        var body = string.IsNullOrWhiteSpace(message.Html)
            ? $"<pre>{Escaped(message.Text ?? string.Empty)}</pre>"
            : WithImages(message.Html, message.Attachments);

        return envelope + body;
    }

    /// <summary>
    /// The html with each inline image's <c>cid:</c> reference replaced by the image itself,
    /// so the shredded file shows in a browser what a mail client would have shown.
    /// </summary>
    private static string WithImages(string html, IReadOnlyList<CourierAttachment> attachments)
    {
        foreach (var image in attachments.Where(x => x.IsInline))
        {
            try
            {
                var file = new FileInfo(image.Path);
                if (!file.Exists || file.Length > MaxEmbeddedBytes)
                    continue;

                var data = $"data:{image.ContentType};base64,{Convert.ToBase64String(File.ReadAllBytes(image.Path))}";
                html = html.Replace($"cid:{image.ContentId}", data, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The reference is left as it was, which shows as a broken image: accurate.
            }
        }

        return html;
    }

    /// <summary>The largest inline image copied into a shredded file.</summary>
    private const long MaxEmbeddedBytes = 2 * 1024 * 1024;

    private static string Size(CourierAttachment attachment)
    {
        try
        {
            var file = new FileInfo(attachment.Path);
            return file.Exists ? $"{file.Length:n0} bytes" : "missing from disk";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "unreadable";
        }
    }

    private static string Header(CourierMessage message)
    {
        var facts = JsonSerializer.Serialize(new
        {
            deliveryId = message.DeliveryId,
            domain = message.Domain,
            from = message.From,
            to = message.To,
            cc = message.Cc,
            bcc = message.Bcc,
            subject = message.Subject,
            tag = message.Tag,
            // All of them: which one names the sender's queue is the listing's to say, so a
            // deployment that changes it changes it for the mail already shredded too.
            variables = message.Variables,
            reason = Reason(message).Code,
            reasonDetail = Reason(message).Detail
        });

        // No newlines and no "--", so the comment cannot be closed early by anything it carries.
        return HeaderPrefix + facts.Replace("--", "- -").ReplaceLineEndings(" ") + " -->";
    }

    private static string Escaped(string value) =>
        value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    /// <summary>Keeps the newest files and removes the rest.</summary>
    private void Prune()
    {
        if (options.Keep <= 0)
            return;

        var files = new DirectoryInfo(options.Path!)
            .GetFiles("*.html")
            .OrderByDescending(x => x.CreationTimeUtc)
            .ThenByDescending(x => x.Name, StringComparer.Ordinal)
            .Skip(options.Keep);

        foreach (var file in files)
        {
            try
            {
                file.Delete();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Somebody has it open. It will be pruned on the next send.
            }
        }
    }
}
