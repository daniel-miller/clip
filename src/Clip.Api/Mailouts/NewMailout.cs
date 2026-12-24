using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using Clip.Api.Mail;

namespace Clip.Api.Mailouts;

/// <summary>
/// A mailout that passed validation, tidied and ready to store.
/// </summary>
public sealed record NewMailout
{
    public required Guid MailoutId { get; init; }

    public string? Label { get; init; }

    public required string Domain { get; init; }

    public string? FromName { get; init; }

    public required string FromAddress { get; init; }

    public string? ReplyTo { get; init; }

    public string? SenderAddress { get; init; }

    public string? Tag { get; init; }

    public string? Priority { get; init; }

    /// <summary>Sorted by name, so the order an app happened to send them in never matters.</summary>
    public required SortedDictionary<string, string> Variables { get; init; }

    public string? Subject { get; init; }

    public string? Html { get; init; }

    public string? Text { get; init; }

    /// <summary>When the mailout is due, in UTC. Null means as soon as possible.</summary>
    public DateTime? SendAt { get; init; }

    /// <summary>
    /// Whether the mailout is complete as submitted. False leaves it open for more
    /// recipients, and it is not sent until it is sealed.
    /// </summary>
    public bool Sealed { get; init; } = true;

    public required IReadOnlyList<NewDelivery> Deliveries { get; init; }

    /// <summary>
    /// SHA-256 of the mailout's content in a fixed order.
    /// </summary>
    /// <remarks>
    /// Two submissions under one id are the same mailout exactly when this matches. It is
    /// taken over the tidied content and not the request's bytes, so a retry that serializes
    /// its variables or its recipients in a different order is still recognized as a retry.
    /// </remarks>
    public byte[] Hash()
    {
        var canonical = JsonSerializer.SerializeToUtf8Bytes(new
        {
            // The old name, because the hashes already stored were taken over it. Under any other a
            // repeat of a request made before the rename would be refused as different content.
            DispatchId = MailoutId,
            Label,
            Domain,
            FromName,
            FromAddress,
            ReplyTo,
            SenderAddress,
            Tag,
            Variables,
            Subject,
            Html,
            Text,
            SendAt,
            Sealed,
            Deliveries = Deliveries.OrderBy(x => x.DeliveryId)
        });

        // Added to the content only when there is one, so a mailout stored before a priority
        // could be given still answers a repeat of its request as the same mailout.
        if (Priority is not null)
            canonical = [.. canonical, .. Encoding.UTF8.GetBytes($"|priority={Priority}")];

        return SHA256.HashData(canonical);
    }
}

public sealed record NewDelivery
{
    public required Guid DeliveryId { get; init; }

    public required string Address { get; init; }

    public string? Name { get; init; }

    public required IReadOnlyList<string> Cc { get; init; }

    public required IReadOnlyList<string> Bcc { get; init; }

    public string? Subject { get; init; }

    public string? Html { get; init; }

    public string? Text { get; init; }
}

/// <summary>
/// Checks a submitted mailout and turns it into a <see cref="NewMailout"/>.
/// </summary>
/// <remarks>
/// Everything wrong is reported at once, each against the field it is about, so an app
/// fixes a bad submission in one round and not one error at a time. A mailout is accepted
/// whole or not at all: one bad recipient refuses it, because a mailout that quietly lost a
/// recipient is the failure Clip exists to prevent.
/// </remarks>
public static partial class MailoutValidator
{
    /// <summary>The most recipients one request may carry.</summary>
    public const int MaxRecipients = 500;

    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}$")]
    private static partial Regex VariableName();

    [GeneratedRegex("(Z|[+-]\\d{2}:\\d{2})$")]
    private static partial Regex CarriesAnOffset();

    public static (NewMailout? Mailout, Dictionary<string, List<string>> Errors) Validate(
        MailoutRequest request)
    {
        var errors = new Dictionary<string, List<string>>();

        void Error(string field, string message)
        {
            if (!errors.TryGetValue(field, out var messages))
                errors[field] = messages = [];
            messages.Add(message);
        }

        // ── The mailout itself ──

        var mailoutId = request.MailoutId ?? Guid.Empty;
        if (mailoutId == Guid.Empty)
            Error("mailoutId", "A mailout id is required.");

        var label = Tidy(request.Label);
        if (label is { Length: > 200 })
            Error("label", "A label is at most 200 characters.");

        var tag = Tidy(request.Tag);
        if (tag is { Length: > 128 })
            Error("tag", "A tag is at most 128 characters.");

        var priority = Tidy(request.Priority);
        if (priority is { Length: > 20 } || priority?.Any(char.IsControl) == true)
            Error("priority", "A priority is at most 20 characters, on one line.");

        // ── The sender ──

        var domain = Tidy(request.Sender?.Domain)?.ToLowerInvariant();
        if (domain is null)
            Error("sender.domain", "A sending domain is required.");

        var fromAddress = Tidy(request.Sender?.FromAddress);
        if (fromAddress is null)
            Error("sender.fromAddress", "A From address is required.");
        else if (!MailAddresses.LooksLikeOne(fromAddress))
            Error("sender.fromAddress", "The From address is not an email address.");
        else if (domain is not null && !MailAddresses.IsAt(fromAddress, domain))
            Error("sender.fromAddress", $"The From address must be at {domain}.");

        var fromName = Tidy(request.Sender?.FromName);
        if (fromName is { Length: > 200 })
            Error("sender.fromName", "A From name is at most 200 characters.");

        var replyTo = Tidy(request.Sender?.ReplyTo);
        if (replyTo is not null && !MailAddresses.LooksLikeOne(replyTo))
            Error("sender.replyTo", "The Reply-To address is not an email address.");

        var senderAddress = Tidy(request.Sender?.SenderAddress);
        if (senderAddress is not null && !MailAddresses.LooksLikeOne(senderAddress))
            Error("sender.senderAddress", "The Sender address is not an email address.");

        // ── Variables ──

        var variables = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, value) in request.Variables ?? [])
        {
            if (!VariableName().IsMatch(name))
                Error("variables", $"'{name}' is not a variable name. Use letters, digits, hyphens and underscores, 64 at most.");
            else if (string.Equals(name, MailgunCourier.DeliveryVariable, StringComparison.OrdinalIgnoreCase))
                Error("variables", $"'{name}' is set by Clip and cannot be supplied.");
            else
                variables[name] = value ?? string.Empty;
        }

        // ── Wording everyone shares ──

        var subject = Tidy(request.Subject);
        if (subject is { Length: > 998 })
            Error("subject", "A subject is at most 998 characters.");

        var html = Blank(request.Html);
        var text = Blank(request.Text);

        // ── When ──

        // A time without an offset would be read in the server's own zone, which is a guess
        // about what the app meant. An hour's error here mails thousands of people early,
        // so the offset is required and never assumed.
        DateTime? sendAt = null;
        var sendAtText = Tidy(request.SendAt);
        if (sendAtText is not null)
        {
            if (!CarriesAnOffset().IsMatch(sendAtText)
                || !DateTimeOffset.TryParse(
                    sendAtText, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                Error("sendAt", "Send a time with an offset or Z, for example 2026-12-01T09:00:00-07:00.");
            else
                sendAt = parsed.UtcDateTime;
        }

        // ── Recipients ──

        // A mailout sealed in the same request must have someone to send to. One left open
        // may start empty and be filled by later requests.
        var sealNow = request.Sealed ?? true;

        var deliveries = Recipients(
            request.Recipients,
            mailoutHasSubject: subject is not null,
            mailoutHasBody: html is not null || text is not null,
            atLeastOne: sealNow,
            Error);

        if (errors.Count > 0)
            return (null, errors);

        return (new NewMailout
        {
            MailoutId = mailoutId,
            Label = label,
            Domain = domain!,
            FromName = fromName,
            FromAddress = fromAddress!,
            ReplyTo = replyTo,
            SenderAddress = senderAddress,
            Tag = tag,
            Priority = priority,
            Variables = variables,
            Subject = subject,
            Html = html,
            Text = text,
            SendAt = sendAt,
            Sealed = sealNow,
            Deliveries = deliveries
        }, errors);
    }

    /// <summary>
    /// Checks recipients being added to a mailout that already exists, which is where their
    /// fallback wording comes from.
    /// </summary>
    public static (IReadOnlyList<NewDelivery>? Deliveries, Dictionary<string, List<string>> Errors)
        ValidateRecipients(List<RecipientRequest>? recipients, bool mailoutHasSubject, bool mailoutHasBody)
    {
        var errors = new Dictionary<string, List<string>>();

        void Error(string field, string message)
        {
            if (!errors.TryGetValue(field, out var messages))
                errors[field] = messages = [];
            messages.Add(message);
        }

        var deliveries = Recipients(recipients, mailoutHasSubject, mailoutHasBody, atLeastOne: true, Error);

        return errors.Count > 0 ? (null, errors) : (deliveries, errors);
    }

    private static List<NewDelivery> Recipients(
        List<RecipientRequest>? submitted,
        bool mailoutHasSubject,
        bool mailoutHasBody,
        bool atLeastOne,
        Action<string, string> Error)
    {
        var recipients = submitted ?? [];
        if (recipients.Count == 0 && atLeastOne)
            Error("recipients", "At least one recipient is required.");
        else if (recipients.Count > MaxRecipients)
            Error("recipients", $"A request carries at most {MaxRecipients} recipients; this one has {recipients.Count}.");

        var deliveries = new List<NewDelivery>(recipients.Count);
        var ids = new HashSet<Guid>();

        for (var i = 0; i < recipients.Count && i < MaxRecipients; i++)
        {
            var recipient = recipients[i];
            var at = $"recipients[{i}]";

            var deliveryId = recipient.DeliveryId ?? Guid.Empty;
            if (deliveryId == Guid.Empty)
                Error($"{at}.deliveryId", "A delivery id is required.");
            else if (!ids.Add(deliveryId))
                Error($"{at}.deliveryId", $"The delivery id {deliveryId} is used by an earlier recipient.");

            var to = Tidy(recipient.To);
            if (to is null)
                Error($"{at}.to", "An address is required.");
            else if (!MailAddresses.LooksLikeOne(to))
                Error($"{at}.to", $"'{to}' is not an email address.");

            var name = Tidy(recipient.Name);
            if (name is { Length: > 200 })
                Error($"{at}.name", "A name is at most 200 characters.");

            var cc = Addresses(recipient.Cc, $"{at}.cc", Error);
            var bcc = Addresses(recipient.Bcc, $"{at}.bcc", Error);

            var ownSubject = Tidy(recipient.Subject);
            if (ownSubject is { Length: > 998 })
                Error($"{at}.subject", "A subject is at most 998 characters.");

            var ownHtml = Blank(recipient.Html);
            var ownText = Blank(recipient.Text);

            // Every message needs a subject and a body from one place or the other.
            if (ownSubject is null && !mailoutHasSubject)
                Error($"{at}.subject", "This recipient has no subject, and the mailout has none to fall back on.");

            if (ownHtml is null && ownText is null && !mailoutHasBody)
                Error($"{at}.html", "This recipient has no html or text, and the mailout has none to fall back on.");

            deliveries.Add(new NewDelivery
            {
                DeliveryId = deliveryId,
                Address = to ?? string.Empty,
                Name = name,
                Cc = cc,
                Bcc = bcc,
                Subject = ownSubject,
                Html = ownHtml,
                Text = ownText
            });
        }

        return deliveries;
    }

    private static IReadOnlyList<string> Addresses(
        List<string>? values, string field, Action<string, string> error)
    {
        var addresses = new List<string>();

        foreach (var value in values ?? [])
        {
            var address = Tidy(value);
            if (address is null)
                continue;

            if (!MailAddresses.LooksLikeOne(address))
                error(field, $"'{address}' is not an email address.");
            else
                addresses.Add(address);
        }

        return addresses;
    }

    /// <summary>Trimmed, or null when there is nothing left.</summary>
    private static string? Tidy(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>As it was sent, or null when it is blank. A body is never trimmed.</summary>
    private static string? Blank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;
}
