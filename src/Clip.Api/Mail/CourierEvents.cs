using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Clip.Api.Dispatches;

namespace Clip.Api.Mail;

/// <summary>One thing a courier reported about a message it had already accepted.</summary>
/// <remarks>
/// The courier's vocabulary, not Clip's. The translation to a delivery status is
/// <see cref="CourierEvents.Settles"/>, in one place.
/// </remarks>
public sealed record CourierEvent
{
    /// <summary>delivered, failed, rejected, complained, opened, clicked, and others.</summary>
    public required string Type { get; init; }

    /// <summary>permanent or temporary on a failure, absent on everything else.</summary>
    public string? Severity { get; init; }

    /// <summary>The courier's message identifier, without angle brackets.</summary>
    public string? CourierMessageId { get; init; }

    public string? Recipient { get; init; }

    public string? Reason { get; init; }

    public string? Code { get; init; }

    /// <summary>When the courier says it happened, which is not when it reached Clip.</summary>
    public required DateTimeOffset OccurredAt { get; init; }

    /// <summary>The single-use token the event was signed with. Unique per event.</summary>
    public required string Token { get; init; }

    /// <summary>
    /// The delivery the message was tagged with on its way out. Null for a message Clip did
    /// not send.
    /// </summary>
    public Guid? DeliveryId { get; init; }

    /// <summary>The courier's identifier for the account the event came from.</summary>
    public string? Account { get; init; }

    /// <summary>The sending domain the event is about, in lower case.</summary>
    public string? Domain { get; init; }

    /// <summary>
    /// The variables the sender attached to the message, as the JSON object the courier
    /// returned. Null when there were none or they were too large to keep.
    /// </summary>
    public string? Variables { get; init; }

    /// <summary>
    /// The courier's name for what the message was sent with: the id of an API key or an SMTP
    /// login. Never a secret.
    /// </summary>
    public string? Credential { get; init; }

    /// <summary>Everything the courier sent, exactly as it arrived.</summary>
    public required string Payload { get; init; }
}

/// <summary>Why a webhook request was turned away.</summary>
public enum EventRefusal
{
    None,

    /// <summary>Not JSON, or JSON without the shape a webhook has.</summary>
    Unreadable,

    /// <summary>The signature did not match, so this did not come from the courier.</summary>
    Unsigned,

    /// <summary>Correctly signed, but old enough to be a replay and not a report.</summary>
    Stale
}

/// <summary>
/// Reading and verifying what Mailgun posts back.
/// </summary>
/// <remarks>
/// Every part of this is pure: text in, an event or a refusal out, no clock of its own and no
/// database. The endpoint that uses it takes no client key, because the caller is Mailgun and
/// has none. The signature is the credential.
/// </remarks>
public static class CourierEvents
{
    /// <summary>
    /// How old a correctly signed event may be before it is treated as a replay.
    /// </summary>
    /// <remarks>
    /// The unique token in the database is the real defence: an event cannot be recorded twice
    /// whatever its age. This stops a captured request being held and used much later.
    /// Mailgun's own retries are signed afresh, so they are never stale.
    /// </remarks>
    public static readonly TimeSpan Freshness = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Whether this request really came from the courier: HMAC-SHA256 over the timestamp and
    /// token, keyed with the webhook signing key, compared in fixed time.
    /// </summary>
    public static bool Signed(string timestamp, string token, string signature, string signingKey)
    {
        if (string.IsNullOrEmpty(signingKey)) return false;
        if (string.IsNullOrEmpty(timestamp) || string.IsNullOrEmpty(token)) return false;
        if (string.IsNullOrEmpty(signature)) return false;

        var expected = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(signingKey), Encoding.UTF8.GetBytes(timestamp + token));

        // A signature that is not hex is a forgery or a broken client. Either way it fails
        // here and does not throw.
        if (!TryHex(signature, out var offered)) return false;

        return CryptographicOperations.FixedTimeEquals(expected, offered);
    }

    /// <summary>
    /// Reads a posted webhook body, verifying it on the way through.
    /// </summary>
    /// <param name="body">The raw request body, which is also what gets stored.</param>
    /// <param name="signingKey">The webhook signing key from configuration.</param>
    /// <param name="now">Passed in, so the freshness window is testable.</param>
    /// <param name="read">The event, when the request was accepted.</param>
    public static EventRefusal Read(
        string body, string signingKey, DateTimeOffset now, out CourierEvent? read)
    {
        read = null;

        JsonDocument document;

        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            return EventRefusal.Unreadable;
        }

        using (document)
        {
            var root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object) return EventRefusal.Unreadable;

            if (!root.TryGetProperty("signature", out var envelope)
                || envelope.ValueKind != JsonValueKind.Object)
                return EventRefusal.Unreadable;

            if (!root.TryGetProperty("event-data", out var data)
                || data.ValueKind != JsonValueKind.Object)
                return EventRefusal.Unreadable;

            var timestamp = Text(envelope, "timestamp");
            var token = Text(envelope, "token");
            var signature = Text(envelope, "signature");

            if (timestamp is null || token is null || signature is null)
                return EventRefusal.Unreadable;

            // Signature before freshness. An unsigned request learns nothing from the
            // difference between "too old" and "not from Mailgun".
            if (!Signed(timestamp, token, signature, signingKey)) return EventRefusal.Unsigned;

            if (!long.TryParse(timestamp, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds))
                return EventRefusal.Unreadable;

            DateTimeOffset signedAt;

            try
            {
                signedAt = DateTimeOffset.FromUnixTimeSeconds(seconds);
            }
            catch (ArgumentOutOfRangeException)
            {
                return EventRefusal.Unreadable;
            }

            // Both directions: a timestamp far in the future is as wrong as one far in the past.
            if (signedAt < now - Freshness || signedAt > now + Freshness) return EventRefusal.Stale;

            var type = Text(data, "event");

            if (string.IsNullOrWhiteSpace(type)) return EventRefusal.Unreadable;

            read = new CourierEvent
            {
                Type = type.Trim().ToLowerInvariant(),
                Severity = Text(data, "severity"),
                CourierMessageId = MessageId(data),
                Recipient = Text(data, "recipient"),
                Reason = Reason(data),
                Code = Code(data),
                OccurredAt = Occurred(data) ?? signedAt,
                Token = token,
                DeliveryId = DeliveryId(data),
                Account = Named(data, "account", "id"),
                Domain = Named(data, "domain", "name")?.ToLowerInvariant(),
                Variables = Variables(data),
                Credential = Credential(data),
                Payload = body
            };

            return EventRefusal.None;
        }
    }

    /// <summary>
    /// The status this event gives a delivery, or null when it changes nothing.
    /// </summary>
    /// <remarks>
    /// A temporary failure leaves the delivery queued, because the courier is still trying.
    /// Opens, clicks and complaints say something about the reader, not about whether the
    /// message arrived.
    /// </remarks>
    public static string? Settles(CourierEvent read) => read.Type switch
    {
        "delivered" => DeliveryStatus.Delivered,
        "failed" => Permanent(read.Severity) ? DeliveryStatus.Failed : null,
        "rejected" => DeliveryStatus.Rejected,
        _ => null
    };

    /// <summary>
    /// What the delivery's error reads after an event that ends it badly: the code and the
    /// reason, whichever of them the courier gave.
    /// </summary>
    public static string? Error(CourierEvent read)
    {
        var parts = new[] { read.Code, read.Reason }
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x!.Trim());

        var text = string.Join(" ", parts);

        return text.Length == 0 ? null : text;
    }

    /// <summary>
    /// A message id without the angle brackets. Mailgun returns <c>&lt;id@domain&gt;</c> when
    /// it accepts a message and reports <c>id@domain</c> in the events about it.
    /// </summary>
    public static string? Bare(string? messageId)
    {
        if (string.IsNullOrWhiteSpace(messageId)) return null;

        return messageId.Trim().Trim('<', '>');
    }

    private static bool Permanent(string? severity) =>
        string.Equals(severity, "permanent", StringComparison.OrdinalIgnoreCase);

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static JsonElement? Child(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object
            ? value
            : null;

    /// <summary>One named value of one of the event's objects, or null when it is blank or absent.</summary>
    private static string? Named(JsonElement data, string child, string name)
    {
        if (Child(data, child) is not { } found) return null;

        var value = Text(found, name);

        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static string? MessageId(JsonElement data)
    {
        if (Child(data, "message") is not { } message) return null;
        if (Child(message, "headers") is not { } headers) return null;

        return Bare(Text(headers, "message-id"));
    }

    /// <summary>
    /// Why it failed, preferring the receiving server's own sentence to Mailgun's one-word
    /// category. Both stay in the payload.
    /// </summary>
    private static string? Reason(JsonElement data)
    {
        if (Child(data, "delivery-status") is { } status)
        {
            var described = Text(status, "description");
            if (!string.IsNullOrWhiteSpace(described)) return described;

            var message = Text(status, "message");
            if (!string.IsNullOrWhiteSpace(message)) return message;
        }

        return Text(data, "reason");
    }

    private static string? Code(JsonElement data)
    {
        if (Child(data, "delivery-status") is not { } status) return null;
        if (!status.TryGetProperty("code", out var code)) return null;

        return code.ValueKind switch
        {
            JsonValueKind.Number => code.GetRawText(),
            JsonValueKind.String => code.GetString(),
            _ => null
        };
    }

    /// <summary>The event's own time, which is fractional seconds since the epoch.</summary>
    private static DateTimeOffset? Occurred(JsonElement data)
    {
        if (!data.TryGetProperty("timestamp", out var value)) return null;
        if (value.ValueKind != JsonValueKind.Number) return null;
        if (!value.TryGetDouble(out var seconds)) return null;

        try
        {
            return DateTimeOffset.FromUnixTimeMilliseconds((long)(seconds * 1000));
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>
    /// The delivery id the message was tagged with. Mailgun returns a message's variables
    /// under <c>user-variables</c>.
    /// </summary>
    private static Guid? DeliveryId(JsonElement data)
    {
        var variables = Child(data, "user-variables") ?? Child(data, "user_variables");

        if (variables is null) return null;

        return Guid.TryParse(Text(variables.Value, MailgunCourier.DeliveryVariable), out var id)
            ? id
            : null;
    }

    /// <summary>The most of a message's variables that is kept beside an event, in characters.</summary>
    public const int MaxVariables = 4000;

    /// <summary>
    /// The sender's own variables, whole. They outlive the payload, so that mail can still be
    /// told apart by them after the payload is removed.
    /// </summary>
    private static string? Variables(JsonElement data)
    {
        var variables = Child(data, "user-variables") ?? Child(data, "user_variables");

        if (variables is null) return null;

        var text = variables.Value.GetRawText();

        return text.Length <= MaxVariables ? text : null;
    }

    private static string? Credential(JsonElement data)
    {
        var value = Text(data, "api-key-id");

        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static bool TryHex(string text, out byte[] bytes)
    {
        bytes = [];

        if (text.Length % 2 != 0) return false;

        try
        {
            bytes = Convert.FromHexString(text);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
