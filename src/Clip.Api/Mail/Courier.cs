namespace Clip.Api.Mail;

/// <summary>One message to one recipient, complete and on its way out.</summary>
/// <remarks>
/// The sender travels with the message. Clip serves several applications and several sending
/// domains, so who a message is from is a fact about the dispatch and not about the courier.
/// </remarks>
public sealed record CourierMessage
{
    /// <summary>The delivery this message is, or <see cref="Guid.Empty"/> for a test send.</summary>
    public required Guid DeliveryId { get; init; }

    /// <summary>The sending domain, which decides whose credentials carry the message.</summary>
    public required string Domain { get; init; }

    /// <summary>The From header as it is sent, for example <c>"Example Mailer" &lt;noreply@mg.example.org&gt;</c>.</summary>
    public required string From { get; init; }

    /// <summary>The Sender header, when the mailbox that sends differs from the author in From.</summary>
    public string? Sender { get; init; }

    public string? ReplyTo { get; init; }

    public required string To { get; init; }

    public IReadOnlyList<string> Cc { get; init; } = [];

    /// <summary>Copied without the recipient being told.</summary>
    public IReadOnlyList<string> Bcc { get; init; } = [];

    public required string Subject { get; init; }

    public string? Html { get; init; }

    public string? Text { get; init; }

    /// <summary>A label the caller groups its mail by, passed to the courier as it is.</summary>
    public string? Tag { get; init; }

    /// <summary>What the X-Priority header says. Null sends no such header.</summary>
    public string? Priority { get; init; }

    /// <summary>The handle of the client whose mail this is. Null for a courier test.</summary>
    public string? Client { get; init; }

    /// <summary>
    /// How many messages the dispatch holds, this one included. Zero for a courier test, which
    /// belongs to no dispatch.
    /// </summary>
    public int DispatchSize { get; init; }

    /// <summary>
    /// Why the message is being shredded, when something other than the shredder decided it.
    /// The shredder writes it into the file it keeps. Null everywhere else.
    /// </summary>
    public DeliveryReason? ShreddedBecause { get; init; }

    /// <summary>
    /// The caller's own name-value pairs, which the courier quotes back in every delivery event.
    /// </summary>
    public IReadOnlyDictionary<string, string> Variables { get; init; } = new Dictionary<string, string>();

    /// <summary>Files sent with the message. The same files go with every delivery of a dispatch.</summary>
    public IReadOnlyList<CourierAttachment> Attachments { get; init; } = [];

    /// <summary>
    /// A From header from a display name and an address. The name is quoted, so a comma or a
    /// bracket in it cannot be read as a second address.
    /// </summary>
    public static string FormatFrom(string? name, string address)
    {
        if (string.IsNullOrWhiteSpace(name))
            return address;

        var quoted = name.Trim().Replace("\\", "\\\\").Replace("\"", "\\\"");
        return $"\"{quoted}\" <{address}>";
    }
}

/// <summary>One file on disk, to be sent with a message.</summary>
public sealed record CourierAttachment
{
    /// <summary>The file name the recipient sees.</summary>
    public required string Name { get; init; }

    public required string ContentType { get; init; }

    /// <summary>
    /// For an inline image, the name the html refers to it by (<c>cid:...</c>). Null for a file
    /// the recipient opens or saves.
    /// </summary>
    public string? ContentId { get; init; }

    /// <summary>Where the bytes are.</summary>
    public required string Path { get; init; }

    public bool IsInline => ContentId is not null;
}

/// <summary>What the courier did with a message.</summary>
public sealed record CourierResult
{
    public required bool Accepted { get; init; }

    /// <summary>The courier's own identifier, which is what a webhook will quote back.</summary>
    public string? MessageId { get; init; }

    public string? Error { get; init; }

    /// <summary>
    /// Whether the same message might be accepted later. True when the courier was busy or
    /// unreachable; false when it understood the message and said no.
    /// </summary>
    public bool Retryable { get; init; }

    /// <summary>
    /// True when the courier was not judging the message at all but saying the whole sending
    /// domain is going too fast. The answer to that is to slow the domain down, not to retry
    /// this one message.
    /// </summary>
    public bool Throttled { get; init; }

    /// <summary>How long the courier asked to be left alone, when it said.</summary>
    public TimeSpan? RetryAfter { get; init; }

    /// <summary>
    /// The courier that actually handled the message, when that is not the one that was
    /// asked. Null means the one that was asked.
    /// </summary>
    public string? CarriedBy { get; init; }

    /// <summary>
    /// Whether the message left the building, when that differs from what the courier that
    /// was asked normally does. Null means it did what that courier does.
    /// </summary>
    public bool? Sent { get; init; }

    /// <summary>
    /// Why the message was sent or shredded. Null where every message is sent, since there was
    /// nothing to decide.
    /// </summary>
    public DeliveryReason? Reason { get; init; }

    /// <summary>
    /// The cc and bcc addresses left out of the message that was sent, because the deployment's
    /// allow-list does not hold them.
    /// </summary>
    public IReadOnlyList<string> RemovedCopies { get; init; } = [];

    public static CourierResult Queued(string? messageId) => new() { Accepted = true, MessageId = messageId };

    /// <summary>The courier said no, and asking again will get the same answer.</summary>
    public static CourierResult Refused(string error) => new() { Accepted = false, Error = error };

    /// <summary>The courier could not be reached, or asked to be tried later.</summary>
    public static CourierResult Unavailable(string error) =>
        new() { Accepted = false, Error = error, Retryable = true };

    /// <summary>The courier said the sending domain is going too fast.</summary>
    public static CourierResult TooFast(string error, TimeSpan? retryAfter) =>
        new() { Accepted = false, Error = error, Retryable = true, Throttled = true, RetryAfter = retryAfter };
}

public interface ICourier
{
    /// <summary>What this courier is called, so a delivery can say who carried it.</summary>
    string Name { get; }

    /// <summary>
    /// Whether mail actually leaves the building.
    /// </summary>
    /// <remarks>
    /// A courier that does not send is different from a dispatch that was never due. The
    /// delivery records which it was, so a tester can see that the whole path ran and that
    /// nothing reached a real mailbox.
    /// </remarks>
    bool Sends { get; }

    /// <summary>Whether this courier holds what it needs to send from the domain.</summary>
    bool Carries(string domain);

    Task<CourierResult> SendAsync(CourierMessage message, CancellationToken cancellationToken = default);
}
