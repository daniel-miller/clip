using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Clip.Api.Mail;

/// <summary>
/// What the mail service reports back after it has taken a message.
/// </summary>
/// <remarks>
/// <para>
/// The one endpoint a stranger can reach, so what authenticates it matters. There is no client
/// key, because Mailgun has none to send. The credential is the signature: an HMAC over the
/// timestamp and token, keyed with a secret only Mailgun and this deployment hold. An unsigned
/// request is refused before anything is read out of it, and a correctly signed one that is
/// fifteen minutes old is refused as a replay.
/// </para>
/// <para>
/// It answers 200 to anything it accepted, including an event about a message it has never
/// heard of, because Mailgun retries until it gets one and an event this database cannot
/// match will never become matchable. Those are stored with no delivery.
/// </para>
/// </remarks>
[ApiController]
public sealed class CourierEventsController(
    ICourierEventStore store,
    CourierSettings settings,
    TimeProvider clock,
    ILogger<CourierEventsController> logger) : ControllerBase
{
    /// <summary>
    /// Receives one delivery event from Mailgun.
    /// </summary>
    /// <remarks>
    /// The body is read as text and not bound to a model: it is what gets stored, exactly as
    /// it arrived. Mailgun's events are a few kilobytes, so anything much larger is not one.
    /// </remarks>
    [AllowAnonymous]
    [HttpPost("couriers/mailgun/events")]
    [RequestSizeLimit(256 * 1024)]
    [ProducesResponseType(typeof(CourierEventResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Mailgun(CancellationToken cancellationToken)
    {
        var keys = settings.Mailgun.SigningKeys();

        if (keys.Count == 0)
        {
            // Not configured is not the same as forged, and this line is the only place the
            // difference shows. Mailgun keeps the event and tries again.
            logger.LogWarning(
                "Courier event refused: Clip:Couriers:Mailgun:WebhookSigningKey is not set.");

            return Problem(
                title: "Not accepting events",
                detail: "This deployment has no webhook signing key.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        using var reader = new StreamReader(Request.Body);
        var body = await reader.ReadToEndAsync(cancellationToken);

        var now = clock.GetUtcNow();
        // The domains can be in more than one Mailgun account, and each account signs with its
        // own key. An event is taken when any of them signed it; nothing in the event says
        // which account it came from before the signature has been checked.
        var refusal = EventRefusal.Unsigned;
        CourierEvent? read = null;

        foreach (var key in keys)
        {
            refusal = CourierEvents.Read(body, key, now, out read);

            if (refusal is not EventRefusal.Unsigned)
                break;
        }

        if (refusal is not EventRefusal.None || read is null)
        {
            logger.LogWarning("Courier event refused as {Refusal}.", refusal);

            // 406 is the status Mailgun stops retrying on. Any other refusal would have it
            // resend a forgery for hours.
            return Problem(
                title: "Event refused",
                detail: "The event is unreadable, unsigned or stale.",
                statusCode: StatusCodes.Status406NotAcceptable);
        }

        var outcome = await store.RecordAsync(
            Couriers.Mailgun, read, now.UtcDateTime, cancellationToken);

        if (!outcome.Stored)
            logger.LogDebug("Courier event {Token} had already been recorded.", read.Token);
        else if (outcome.DeliveryId is null)
            logger.LogInformation(
                "Courier event {Type} for {MessageId} matched no delivery and was kept.",
                read.Type, read.CourierMessageId);
        else if (outcome.Settled is not null)
            logger.LogInformation(
                "Delivery {DeliveryId} settled as {Status} by a {Type} event.",
                outcome.DeliveryId, outcome.Settled, read.Type);

        return Ok(new CourierEventResponse
        {
            Recorded = outcome.Stored,
            Matched = outcome.DeliveryId is not null,
            Settled = outcome.Settled
        });
    }
}

public sealed class CourierEventResponse
{
    /// <summary>False when the event had been received before.</summary>
    public bool Recorded { get; set; }

    /// <summary>Whether the event is about a delivery Clip holds.</summary>
    public bool Matched { get; set; }

    /// <summary>The status the delivery moved to, when the event moved it.</summary>
    public string? Settled { get; set; }
}
