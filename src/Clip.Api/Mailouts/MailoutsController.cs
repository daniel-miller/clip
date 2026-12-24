using Clip.Api.Apps;
using Clip.Api.Delivering;
using Clip.Api.Mail;

using Microsoft.AspNetCore.Mvc;

namespace Clip.Api.Mailouts;

/// <summary>
/// Where an app hands Clip a mailout, and asks what became of it.
/// </summary>
[ApiController]
public sealed class MailoutsController(
    IMailoutStore store,
    IDeliveryQueue queue,
    DeliveryPump pump,
    WorkerSettings worker,
    WorkerSignal signal,
    Couriers couriers,
    TimeProvider clock) : ControllerBase
{
    private const int DefaultPage = 100;
    private const int MaxPage = 500;

    /// <summary>
    /// Accepts a whole mailout.
    /// </summary>
    /// <remarks>
    /// Answers 201 for a new mailout and 200 when this exact mailout was accepted before, so
    /// an app whose request timed out can send it again and learn what happened. The same
    /// id with different content is a 409: that is two mailouts claiming one id, and
    /// guessing which the app meant could mail the wrong thing to everyone. A delivery id
    /// that another mailout already holds is a 409 as well, and nothing is stored.
    /// </remarks>
    [HttpPost("mailouts")]
    [HttpPost("dispatches", Order = 1)]
    [RequestSizeLimit(10 * 1024 * 1024)]
    [ProducesResponseType(typeof(MailoutResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(MailoutResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Create(
        [FromBody] MailoutRequest request, CancellationToken cancellationToken)
    {
        var app = AppIdentity.From(User);
        if (app is null)
            return Unauthorized();

        var (mailout, errors) = MailoutValidator.Validate(request);
        if (mailout is null)
        {
            foreach (var (field, messages) in errors)
                foreach (var message in messages)
                    ModelState.AddModelError(field, message);

            return ValidationProblem(ModelState);
        }

        if (!app.MayUse(mailout.Domain))
            return Problem(
                title: "That domain is not yours to send from.",
                statusCode: StatusCodes.Status403Forbidden,
                detail: $"The app '{app.Handle}' has not been granted '{mailout.Domain}'. "
                    + "GET /me lists the domains it may use.");

        // Refused now, while the app is still on the line, and not discovered recipient
        // by recipient when the mailout comes due.
        var courier = await couriers.ActiveAsync(cancellationToken);
        if (!courier.Carries(mailout.Domain))
            return Problem(
                title: $"The {courier.Name} courier cannot send from that domain.",
                statusCode: StatusCodes.Status422UnprocessableEntity,
                detail: $"Clip holds no {courier.Name} credentials for {mailout.Domain}.");

        // A small mailout that is due now is sent by this request and not left for the
        // worker: an alert or a password reset should not wait on a queue behind a mailout.
        // Its deliveries are stored already claimed under this request's name, so there is
        // no moment at which a worker could take them first.
        var immediate = worker.Enabled
            && mailout.Sealed
            && mailout.Deliveries.Count <= worker.ImmediateMax
            && (mailout.SendAt is null || mailout.SendAt <= Now());

        var claim = immediate ? $"request:{HttpContext.TraceIdentifier}" : null;

        var result = await store.CreateAsync(app.Id, mailout, claim, Now(), cancellationToken);
        var record = result.Mailout;

        if (result.Outcome == CreateOutcome.Created)
        {
            if (claim is not null)
            {
                // Seen through even if the app hangs up: these deliveries are claimed, and
                // abandoning them would leave them waiting out the lease.
                await pump.SendClaimedAsync(mailout.MailoutId, claim, CancellationToken.None);
                record = await store.FindAsync(app.Id, mailout.MailoutId, CancellationToken.None) ?? record;
            }

            // Whatever is left - all of a larger mailout, or what an immediate one did not
            // reach in time - is the worker's, and it is told now and not at its next poll.
            signal.Notify();
        }

        return result.Outcome switch
        {
            CreateOutcome.Created => CreatedAtAction(
                nameof(Get), new { mailoutId = mailout.MailoutId },
                await WithResults(app.Id, record!, cancellationToken)),

            CreateOutcome.Replayed => Ok(await WithResults(app.Id, record!, cancellationToken)),

            CreateOutcome.DeliveryTaken => Problem(
                title: "That delivery id is already in use.",
                statusCode: StatusCodes.Status409Conflict,
                detail: $"The delivery id {result.TakenDeliveryId} belongs to a recipient of "
                    + "another mailout. Nothing from this request was stored. Give each "
                    + "recipient an id of its own."),

            _ => Problem(
                title: "That mailout id is already in use.",
                statusCode: StatusCodes.Status409Conflict,
                detail: $"Mailout {mailout.MailoutId} was submitted before with different "
                    + "content. Send the original content again to read it back, or use a new id.")
        };
    }

    /// <summary>
    /// The answer to a submission. A mailout small enough to have been sent in the request
    /// carries each recipient's outcome, so the app has the courier's message ids without
    /// asking again. That holds for a repeat of the request too.
    /// </summary>
    private async Task<MailoutResponse> WithResults(
        Guid appId, MailoutRecord record, CancellationToken cancellationToken)
    {
        var response = ToResponse(record);

        if (record.State != MailoutState.Open && record.DeliveryCount <= worker.ImmediateMax)
        {
            var deliveries = await store.ListDeliveriesAsync(
                appId, record.MailoutId, null, null, worker.ImmediateMax, cancellationToken);

            response.Results = deliveries?.Select(ToResponse).ToList();
        }

        return response;
    }

    [HttpGet("mailouts/{mailoutId:guid}")]
    [HttpGet("dispatches/{mailoutId:guid}", Order = 1)]
    [ProducesResponseType(typeof(MailoutResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid mailoutId, CancellationToken cancellationToken)
    {
        var app = AppIdentity.From(User);
        if (app is null)
            return Unauthorized();

        var record = await store.FindAsync(app.Id, mailoutId, cancellationToken);

        return record is null ? NoSuchMailout() : Ok(ToResponse(record));
    }

    /// <summary>
    /// One page of a mailout's deliveries, in the order they were submitted.
    /// </summary>
    [HttpGet("mailouts/{mailoutId:guid}/deliveries")]
    [HttpGet("dispatches/{mailoutId:guid}/deliveries", Order = 1)]
    [ProducesResponseType(typeof(DeliveryListResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Deliveries(
        Guid mailoutId,
        [FromQuery] string? status,
        [FromQuery] long? after,
        [FromQuery] int? take,
        CancellationToken cancellationToken)
    {
        var app = AppIdentity.From(User);
        if (app is null)
            return Unauthorized();

        status = string.IsNullOrWhiteSpace(status) ? null : status.Trim().ToLowerInvariant();
        if (status is not null && !DeliveryStatus.All.Contains(status))
            return Problem(
                title: "That is not a delivery status.",
                statusCode: StatusCodes.Status400BadRequest,
                detail: $"Use one of {string.Join(", ", DeliveryStatus.All)}.");

        var page = Math.Clamp(take ?? DefaultPage, 1, MaxPage);

        // One more than the page, which is how the last page is told from a full one.
        var rows = await store.ListDeliveriesAsync(
            app.Id, mailoutId, status, after, page + 1, cancellationToken);

        if (rows is null)
            return NoSuchMailout();

        var items = rows.Take(page).ToList();

        return Ok(new DeliveryListResponse
        {
            Items =
            [
                .. items.Select(ToResponse)
            ],
            Next = rows.Count > page ? items[^1].Number : null
        });
    }

    /// <summary>
    /// Adds up to 500 recipients to a mailout that was opened with <c>sealed: false</c>.
    /// </summary>
    /// <remarks>
    /// Safe to repeat: a recipient the mailout already holds, with the same content, is
    /// counted as already present and left alone. A delivery id that is already in use with
    /// different content, or by another mailout, refuses the whole batch with a 409.
    /// </remarks>
    [HttpPost("mailouts/{mailoutId:guid}/deliveries")]
    [HttpPost("dispatches/{mailoutId:guid}/deliveries", Order = 1)]
    [RequestSizeLimit(10 * 1024 * 1024)]
    [ProducesResponseType(typeof(AppendResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Append(
        Guid mailoutId, [FromBody] AppendRequest request, CancellationToken cancellationToken)
    {
        var app = AppIdentity.From(User);
        if (app is null)
            return Unauthorized();

        // The mailout is read first because its wording decides what a recipient may omit.
        var mailout = await store.FindAsync(app.Id, mailoutId, cancellationToken);
        if (mailout is null)
            return NoSuchMailout();

        var (deliveries, errors) = MailoutValidator.ValidateRecipients(
            request.Recipients, mailout.HasSubject, mailout.HasBody);

        if (deliveries is null)
        {
            foreach (var (field, messages) in errors)
                foreach (var message in messages)
                    ModelState.AddModelError(field, message);

            return ValidationProblem(ModelState);
        }

        var result = await store.AppendAsync(app.Id, mailoutId, deliveries, cancellationToken);

        return result.Outcome switch
        {
            AppendOutcome.NotFound => NoSuchMailout(),

            AppendOutcome.NotOpen => Problem(
                title: "The mailout is not open.",
                statusCode: StatusCodes.Status409Conflict,
                detail: $"Mailout {mailoutId} is {result.Mailout!.State}, and only an open "
                    + "mailout takes more recipients."),

            AppendOutcome.Conflict => Problem(
                title: "That delivery id is already in use.",
                statusCode: StatusCodes.Status409Conflict,
                detail: $"The delivery id {result.ConflictingId} belongs to a recipient with "
                    + "different content, in this mailout or another. Nothing from this "
                    + "request was added."),

            _ => Ok(new AppendResponse
            {
                MailoutId = mailoutId,
                State = result.Mailout!.State,
                Added = result.Added,
                AlreadyPresent = deliveries.Count - result.Added,
                DeliveryCount = result.Mailout.DeliveryCount
            })
        };
    }

    /// <summary>
    /// Declares an open mailout complete. From here it is sent when it is due.
    /// </summary>
    /// <remarks>
    /// The app says how many recipients it sent, and the seal is refused unless Clip holds
    /// exactly that many. Nothing of an open mailout is ever sent, so an app that fails
    /// partway through filling one has mailed nobody. Sealing twice with the same count is
    /// harmless.
    /// </remarks>
    [HttpPost("mailouts/{mailoutId:guid}/seal")]
    [HttpPost("dispatches/{mailoutId:guid}/seal", Order = 1)]
    [ProducesResponseType(typeof(MailoutResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Seal(
        Guid mailoutId, [FromBody] SealRequest request, CancellationToken cancellationToken)
    {
        var app = AppIdentity.From(User);
        if (app is null)
            return Unauthorized();

        if (request.ExpectedCount is not { } expected || expected < 0)
        {
            ModelState.AddModelError(
                "expectedCount", "Send the number of recipients the mailout should hold.");
            return ValidationProblem(ModelState);
        }

        // Checked before the seal, and safely so: files can only be added while the mailout
        // is open, so the count cannot rise after a seal that this check let through.
        if (request.ExpectedAttachments is { } expectedFiles)
        {
            var attached = await store.ListAttachmentsAsync(app.Id, mailoutId, cancellationToken);
            if (attached is null)
                return NoSuchMailout();

            if (attached.Count != expectedFiles)
                return Problem(
                    title: "The mailout does not hold that many files.",
                    statusCode: StatusCodes.Status409Conflict,
                    detail: $"Mailout {mailoutId} holds {attached.Count} file(s), not {expectedFiles}. "
                        + "It has not been sealed.");
        }

        var (outcome, record) = await store.SealAsync(app.Id, mailoutId, expected, Now(), cancellationToken);

        return outcome switch
        {
            SealOutcome.NotFound => NoSuchMailout(),

            SealOutcome.CountMismatch => Problem(
                title: "The mailout does not hold that many recipients.",
                statusCode: StatusCodes.Status409Conflict,
                detail: $"Mailout {mailoutId} holds {record!.Deliveries().Values.Sum()} "
                    + $"recipient(s), not {expected}. It has not been sealed."),

            SealOutcome.Empty => Problem(
                title: "The mailout has no recipients.",
                statusCode: StatusCodes.Status409Conflict,
                detail: "Add at least one recipient before sealing, or cancel the mailout."),

            SealOutcome.Sealed => Ok(await SendSealedAsync(app.Id, record!, cancellationToken)),

            SealOutcome.Cancelled => Problem(
                title: "The mailout was cancelled.",
                statusCode: StatusCodes.Status409Conflict,
                detail: $"Mailout {mailoutId} is cancelled and cannot be sealed. A mailout "
                    + "left open for too long is cancelled automatically."),

            _ => Ok(ToResponse(record!))
        };
    }

    /// <summary>
    /// Stops a mailout. Deliveries still waiting are cancelled and will never be sent.
    /// </summary>
    /// <remarks>
    /// The answer is the mailout as it now stands, and its delivery counts say what the
    /// cancel achieved: <c>cancelled</c> were stopped in time, anything else had already gone
    /// to the courier or was in a worker's hands at that moment. Cancelling twice is harmless.
    /// A mailout that has already completed is a 409, because there is nothing left to stop
    /// and answering 200 would read as though something had been.
    /// </remarks>
    [HttpPost("mailouts/{mailoutId:guid}/cancel")]
    [HttpPost("dispatches/{mailoutId:guid}/cancel", Order = 1)]
    [ProducesResponseType(typeof(MailoutResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Cancel(Guid mailoutId, CancellationToken cancellationToken)
    {
        var app = AppIdentity.From(User);
        if (app is null)
            return Unauthorized();

        var (outcome, record) = await store.CancelAsync(
            app.Id, mailoutId, By(app), Now(), cancellationToken);

        return Changed(outcome, record, "cancelled");
    }

    /// <summary>
    /// Pauses a mailout: nothing more of it is sent until it is released.
    /// </summary>
    [HttpPost("mailouts/{mailoutId:guid}/hold")]
    [HttpPost("dispatches/{mailoutId:guid}/hold", Order = 1)]
    [ProducesResponseType(typeof(MailoutResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Hold(Guid mailoutId, CancellationToken cancellationToken)
    {
        var app = AppIdentity.From(User);
        if (app is null)
            return Unauthorized();

        var (outcome, record) = await store.HoldAsync(
            app.Id, mailoutId, By(app), Now(), cancellationToken);

        return Changed(outcome, record, "put on hold");
    }

    /// <summary>
    /// Lets a held mailout carry on.
    /// </summary>
    [HttpPost("mailouts/{mailoutId:guid}/release")]
    [HttpPost("dispatches/{mailoutId:guid}/release", Order = 1)]
    [ProducesResponseType(typeof(MailoutResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Release(Guid mailoutId, CancellationToken cancellationToken)
    {
        var app = AppIdentity.From(User);
        if (app is null)
            return Unauthorized();

        var (outcome, record) = await store.ReleaseAsync(app.Id, mailoutId, Now(), cancellationToken);

        // A mailout whose last deliveries finished while it was held has nothing left for a
        // worker to do, so no worker will ever mark it completed. It is checked here instead.
        if (outcome == ChangeOutcome.Changed
            && await queue.CompleteMailoutsAsync([mailoutId], Now(), cancellationToken) == 1)
            record = await store.FindAsync(app.Id, mailoutId, cancellationToken);

        if (outcome == ChangeOutcome.Changed)
            signal.Notify();

        return Changed(outcome, record, "released");
    }

    /// <summary>
    /// Cancels one recipient of a mailout.
    /// </summary>
    /// <remarks>
    /// The answer is the delivery as it now stands. A status of <c>cancelled</c> means it was
    /// stopped; any other status means the cancel came too late and says what happened.
    /// </remarks>
    [HttpPost("mailouts/{mailoutId:guid}/deliveries/{deliveryId:guid}/cancel")]
    [HttpPost("dispatches/{mailoutId:guid}/deliveries/{deliveryId:guid}/cancel", Order = 1)]
    [ProducesResponseType(typeof(DeliveryResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> CancelDelivery(
        Guid mailoutId, Guid deliveryId, CancellationToken cancellationToken)
    {
        var app = AppIdentity.From(User);
        if (app is null)
            return Unauthorized();

        var delivery = await store.CancelDeliveryAsync(
            app.Id, mailoutId, deliveryId, Now(), cancellationToken);

        if (delivery is null)
            return Problem(
                title: "No such delivery",
                statusCode: StatusCodes.Status404NotFound,
                detail: "This app has no delivery with that id in that mailout.");

        // If that was the last delivery still waiting, the mailout is done.
        await queue.CompleteMailoutsAsync([mailoutId], Now(), cancellationToken);

        return Ok(ToResponse(delivery));
    }

    private IActionResult Changed(ChangeOutcome outcome, MailoutRecord? record, string verb) => outcome switch
    {
        ChangeOutcome.NotFound => NoSuchMailout(),

        ChangeOutcome.Refused => Problem(
            title: $"The mailout cannot be {verb}.",
            statusCode: StatusCodes.Status409Conflict,
            detail: $"Mailout {record!.MailoutId} is {record.State}, and a {record.State} "
                + $"mailout cannot be {verb}."),

        _ => Ok(ToResponse(record!))
    };

    /// <summary>Tells the worker there is something due, and passes the answer through.</summary>
    /// <summary>
    /// What a seal answers. A small mailout that is due now is sent by this request, exactly
    /// as one sealed in the request that created it is: an alert that carries a file has to
    /// be opened, given the file and then sealed, and it should not wait behind a mailout for
    /// that. Anything else is the worker's, and it is told now.
    /// </summary>
    private async Task<MailoutResponse> SendSealedAsync(
        Guid appId, MailoutRecord record, CancellationToken cancellationToken)
    {
        var immediate = worker.Enabled
            && record.State == MailoutState.Ready
            && record.DeliveryCount <= worker.ImmediateMax
            && (record.SendAt is null || record.SendAt <= Now());

        if (immediate)
        {
            var claim = $"request:{HttpContext.TraceIdentifier}";

            // Seen through even if the app hangs up, as it is when a mailout is created.
            if (await queue.ClaimMailoutAsync(record.MailoutId, claim, Now(), CancellationToken.None) > 0)
            {
                await pump.SendClaimedAsync(record.MailoutId, claim, CancellationToken.None);
                record = await store.FindAsync(appId, record.MailoutId, CancellationToken.None)
                    ?? record;
            }
        }

        signal.Notify();

        return immediate ? await WithResults(appId, record, cancellationToken) : ToResponse(record);
    }

    /// <summary>Who is making a change, as it is written beside the change.</summary>
    private static string By(AppIdentity app) => $"{app.Handle}/{app.KeyPrefix}";

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    // The same answer whether the mailout does not exist or belongs to another app, so
    // one app cannot learn which ids are in use.
    private ObjectResult NoSuchMailout() => Problem(
        title: "No such mailout",
        statusCode: StatusCodes.Status404NotFound,
        detail: "This app has no mailout with that id.");

    private static MailoutResponse ToResponse(MailoutRecord record) => new()
    {
        MailoutId = record.MailoutId,
        Label = record.Label,
        State = record.State,
        Sender = new SenderResponse
        {
            Domain = record.Domain,
            FromName = record.FromName,
            FromAddress = record.FromAddress,
            ReplyTo = record.ReplyTo,
            SenderAddress = record.SenderAddress
        },
        Tag = record.Tag,
        SendAt = record.SendAt,
        DeliveryCount = record.DeliveryCount,
        Deliveries = record.Deliveries(),
        CreatedAt = record.CreatedAt,
        CompletedAt = record.CompletedAt,
        HeldAt = record.HeldAt,
        CancelledAt = record.CancelledAt,
        SealedAt = record.SealedAt
    };

    private static DeliveryResponse ToResponse(DeliveryRecord record) => new()
    {
        DeliveryId = record.DeliveryId,
        Address = record.Address,
        Status = record.Status,
        Attempts = record.Attempts,
        Courier = record.Courier,
        CourierMessageId = record.CourierMessageId,
        Error = record.Error,
        SentAt = record.SentAt,
        SettledAt = record.SettledAt,
        UpdatedAt = record.UpdatedAt
    };
}
