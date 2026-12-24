namespace Clip.Api.Mailouts;

/// <summary>The states a mailout moves through, as they are stored and reported.</summary>
public static class MailoutState
{
    public const string Open = "open";
    public const string Ready = "ready";
    public const string Held = "held";
    public const string Completed = "completed";
    public const string Cancelled = "cancelled";

    public static readonly IReadOnlyList<string> All = [Open, Ready, Held, Completed, Cancelled];
}

/// <summary>The statuses a delivery moves through, as they are stored and reported.</summary>
public static class DeliveryStatus
{
    public const string Pending = "pending";
    public const string Sending = "sending";
    public const string Queued = "queued";
    public const string Delivered = "delivered";
    public const string Failed = "failed";
    public const string Rejected = "rejected";
    public const string Cancelled = "cancelled";
    public const string Shredded = "shredded";

    public static readonly IReadOnlyList<string> All =
        [Pending, Sending, Queued, Delivered, Failed, Rejected, Cancelled, Shredded];
}

// ── What an app sends ──────────────────────────────────────────────────────

/// <summary>
/// A whole mailout: who it is from, what it says, and everyone it goes to.
/// </summary>
public sealed class MailoutRequest
{
    /// <summary>
    /// The app's own id for this mailout, for example the id of a newsletter in the calling
    /// app. Sending the same id again returns the mailout that already exists, which is what
    /// makes a timed-out request safe to repeat.
    /// </summary>
    public Guid? MailoutId { get; set; }

    /// <summary>The same id under its old name. Read at <c>/dispatches</c> only.</summary>
    public Guid? DispatchId { get; set; }

    /// <summary>What a person would call it. Shown to operators and never sent.</summary>
    public string? Label { get; set; }

    public SenderRequest? Sender { get; set; }

    /// <summary>A label the app groups its mail by, passed to the courier.</summary>
    public string? Tag { get; set; }

    /// <summary>
    /// What the X-Priority header of each message says, for example "High". Left out, the
    /// messages carry no such header.
    /// </summary>
    public string? Priority { get; set; }

    /// <summary>Name-value pairs the courier quotes back in every delivery event.</summary>
    public Dictionary<string, string>? Variables { get; set; }

    /// <summary>The subject for every recipient that does not carry its own.</summary>
    public string? Subject { get; set; }

    public string? Html { get; set; }

    public string? Text { get; set; }

    /// <summary>
    /// When to send, as an ISO 8601 time with an offset or Z, for example
    /// <c>2026-12-01T09:00:00-07:00</c>. Clip holds the mailout until then, and it can be
    /// cancelled at any moment before. Omit it to send as soon as possible.
    /// </summary>
    public string? SendAt { get; set; }

    /// <summary>
    /// Whether the mailout is complete as sent. True unless said otherwise. Send false to
    /// open a mailout too large for one request, add the rest of its recipients in batches,
    /// and seal it when they are all in. An open mailout is never sent.
    /// </summary>
    public bool? Sealed { get; set; }

    public List<RecipientRequest>? Recipients { get; set; }
}

/// <summary>More recipients for a mailout that is still open.</summary>
public sealed class AppendRequest
{
    public List<RecipientRequest>? Recipients { get; set; }
}

public sealed class SealRequest
{
    /// <summary>
    /// How many recipients the app believes the mailout holds. The seal is refused unless
    /// Clip holds exactly that many, so a batch lost on the way is caught before anything is sent.
    /// </summary>
    public int? ExpectedCount { get; set; }

    /// <summary>
    /// How many files the app uploaded. Optional; when sent, the seal is refused unless
    /// the mailout holds exactly that many, so a message is never sent missing a file.
    /// </summary>
    public int? ExpectedAttachments { get; set; }
}

public sealed class SenderRequest
{
    /// <summary>The sending domain. The app must have been granted it.</summary>
    public string? Domain { get; set; }

    public string? FromName { get; set; }

    /// <summary>The From address, which must be on the sending domain.</summary>
    public string? FromAddress { get; set; }

    public string? ReplyTo { get; set; }

    /// <summary>The Sender header, when it differs from the From address.</summary>
    public string? SenderAddress { get; set; }
}

public sealed class RecipientRequest
{
    /// <summary>
    /// The app's own id for this recipient. No two deliveries share an id, in one mailout
    /// or across mailouts.
    /// </summary>
    public Guid? DeliveryId { get; set; }

    public string? To { get; set; }

    /// <summary>The recipient's display name for the To header.</summary>
    public string? Name { get; set; }

    public List<string>? Cc { get; set; }

    public List<string>? Bcc { get; set; }

    /// <summary>This recipient's own subject, when it differs from the mailout's.</summary>
    public string? Subject { get; set; }

    public string? Html { get; set; }

    public string? Text { get; set; }
}

// ── What Clip answers ────────────────────────────────────────────────────────

public sealed class MailoutResponse
{
    public Guid MailoutId { get; set; }

    public string? Label { get; set; }

    public string State { get; set; } = string.Empty;

    public SenderResponse Sender { get; set; } = new();

    public string? Tag { get; set; }

    public DateTime? SendAt { get; set; }

    public int DeliveryCount { get; set; }

    /// <summary>How many deliveries are in each status. A status nobody is in is absent.</summary>
    public Dictionary<string, int> Deliveries { get; set; } = [];

    public DateTime CreatedAt { get; set; }

    /// <summary>When the last delivery got an outcome. Null while any is still waiting.</summary>
    public DateTime? CompletedAt { get; set; }

    /// <summary>When the mailout was last put on hold.</summary>
    public DateTime? HeldAt { get; set; }

    public DateTime? CancelledAt { get; set; }

    /// <summary>When the mailout was declared complete. Null while it is still open.</summary>
    public DateTime? SealedAt { get; set; }

    /// <summary>
    /// Each recipient's outcome, in the answer to a submission of a small mailout. Absent
    /// for a larger one, whose deliveries are read a page at a time.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<DeliveryResponse>? Results { get; set; }
}

public sealed class AppendResponse
{
    public Guid MailoutId { get; set; }

    public string State { get; set; } = string.Empty;

    /// <summary>How many recipients this request added.</summary>
    public int Added { get; set; }

    /// <summary>How many it carried that the mailout already held, from an earlier try.</summary>
    public int AlreadyPresent { get; set; }

    /// <summary>How many recipients the mailout holds now.</summary>
    public int DeliveryCount { get; set; }
}

public sealed class SenderResponse
{
    public string Domain { get; set; } = string.Empty;

    public string? FromName { get; set; }

    public string FromAddress { get; set; } = string.Empty;

    public string? ReplyTo { get; set; }

    public string? SenderAddress { get; set; }
}

public sealed class DeliveryListResponse
{
    public List<DeliveryResponse> Items { get; set; } = [];

    /// <summary>
    /// Pass this as <c>after</c> to read the next page. Null when this was the last one.
    /// </summary>
    public long? Next { get; set; }
}

public sealed class DeliveryResponse
{
    public Guid DeliveryId { get; set; }

    public string Address { get; set; } = string.Empty;

    public string Status { get; set; } = string.Empty;

    /// <summary>How many times Clip has tried to send it.</summary>
    public int Attempts { get; set; }

    /// <summary>The courier that carried it, once one has.</summary>
    public string? Courier { get; set; }

    public string? CourierMessageId { get; set; }

    /// <summary>What the courier last said when it refused or could not be reached.</summary>
    public string? Error { get; set; }

    /// <summary>When the courier accepted the message.</summary>
    public DateTime? SentAt { get; set; }

    /// <summary>
    /// When the courier says the message was delivered, or finally was not. Null until it
    /// reports.
    /// </summary>
    public DateTime? SettledAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}
