using Clip.Api.Clients;
using Clip.Api.Delivering;
using Clip.Api.Mail;

using Microsoft.AspNetCore.Mvc;

namespace Clip.Api.Dispatches;

/// <summary>
/// Where a client hands Clip a dispatch, and asks what became of it.
/// </summary>
[ApiController]
public sealed class DispatchesController(
    IDispatchStore store,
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
    /// Accepts a whole dispatch.
    /// </summary>
    /// <remarks>
    /// Answers 201 for a new dispatch and 200 when this exact dispatch was accepted before, so
    /// a client whose request timed out can send it again and learn what happened. The same
    /// id with different content is a 409: that is two dispatches claiming one id, and
    /// guessing which the client meant could mail the wrong thing to everyone. A delivery id
    /// that another dispatch already holds is a 409 as well, and nothing is stored.
    /// </remarks>
    [HttpPost("dispatches")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    [ProducesResponseType(typeof(DispatchResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(DispatchResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Create(
        [FromBody] DispatchRequest request, CancellationToken cancellationToken)
    {
        var client = ClientIdentity.From(User);
        if (client is null)
            return Unauthorized();

        var (dispatch, errors) = DispatchValidator.Validate(request);
        if (dispatch is null)
        {
            foreach (var (field, messages) in errors)
                foreach (var message in messages)
                    ModelState.AddModelError(field, message);

            return ValidationProblem(ModelState);
        }

        if (!client.MayUse(dispatch.Domain))
            return Problem(
                title: "That domain is not yours to send from.",
                statusCode: StatusCodes.Status403Forbidden,
                detail: $"The client '{client.Handle}' has not been granted '{dispatch.Domain}'. "
                    + "GET /me lists the domains it may use.");

        // Refused now, while the client is still on the line, and not discovered recipient
        // by recipient when the dispatch comes due.
        var courier = await couriers.ActiveAsync(cancellationToken);
        if (!courier.Carries(dispatch.Domain))
            return Problem(
                title: $"The {courier.Name} courier cannot send from that domain.",
                statusCode: StatusCodes.Status422UnprocessableEntity,
                detail: $"Clip holds no {courier.Name} credentials for {dispatch.Domain}.");

        // A small dispatch that is due now is sent by this request and not left for the
        // worker: an alert or a password reset should not wait on a queue behind a mailout.
        // Its deliveries are stored already claimed under this request's name, so there is
        // no moment at which a worker could take them first.
        var immediate = worker.Enabled
            && dispatch.Sealed
            && dispatch.Deliveries.Count <= worker.ImmediateMax
            && (dispatch.SendAt is null || dispatch.SendAt <= Now());

        var claim = immediate ? $"request:{HttpContext.TraceIdentifier}" : null;

        var result = await store.CreateAsync(client.Id, dispatch, claim, Now(), cancellationToken);
        var record = result.Dispatch;

        if (result.Outcome == CreateOutcome.Created)
        {
            if (claim is not null)
            {
                // Seen through even if the client hangs up: these deliveries are claimed, and
                // abandoning them would leave them waiting out the lease.
                await pump.SendClaimedAsync(dispatch.DispatchId, claim, CancellationToken.None);
                record = await store.FindAsync(client.Id, dispatch.DispatchId, CancellationToken.None) ?? record;
            }

            // Whatever is left - all of a larger dispatch, or what an immediate one did not
            // reach in time - is the worker's, and it is told now and not at its next poll.
            signal.Notify();
        }

        return result.Outcome switch
        {
            CreateOutcome.Created => CreatedAtAction(
                nameof(Get), new { dispatchId = dispatch.DispatchId },
                await WithResults(client.Id, record!, cancellationToken)),

            CreateOutcome.Replayed => Ok(await WithResults(client.Id, record!, cancellationToken)),

            CreateOutcome.DeliveryTaken => Problem(
                title: "That delivery id is already in use.",
                statusCode: StatusCodes.Status409Conflict,
                detail: $"The delivery id {result.TakenDeliveryId} belongs to a recipient of "
                    + "another dispatch. Nothing from this request was stored. Give each "
                    + "recipient an id of its own."),

            _ => Problem(
                title: "That dispatch id is already in use.",
                statusCode: StatusCodes.Status409Conflict,
                detail: $"Dispatch {dispatch.DispatchId} was submitted before with different "
                    + "content. Send the original content again to read it back, or use a new id.")
        };
    }

    /// <summary>
    /// The answer to a submission. A dispatch small enough to have been sent in the request
    /// carries each recipient's outcome, so the client has the courier's message ids without
    /// asking again. That holds for a repeat of the request too.
    /// </summary>
    private async Task<DispatchResponse> WithResults(
        Guid clientId, DispatchRecord record, CancellationToken cancellationToken)
    {
        var response = ToResponse(record);

        if (record.State != DispatchState.Open && record.DeliveryCount <= worker.ImmediateMax)
        {
            var deliveries = await store.ListDeliveriesAsync(
                clientId, record.DispatchId, null, null, worker.ImmediateMax, cancellationToken);

            response.Results = deliveries?.Select(ToResponse).ToList();
        }

        return response;
    }

    [HttpGet("dispatches/{dispatchId:guid}")]
    [ProducesResponseType(typeof(DispatchResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid dispatchId, CancellationToken cancellationToken)
    {
        var client = ClientIdentity.From(User);
        if (client is null)
            return Unauthorized();

        var record = await store.FindAsync(client.Id, dispatchId, cancellationToken);

        return record is null ? NoSuchDispatch() : Ok(ToResponse(record));
    }

    /// <summary>
    /// One page of a dispatch's deliveries, in the order they were submitted.
    /// </summary>
    [HttpGet("dispatches/{dispatchId:guid}/deliveries")]
    [ProducesResponseType(typeof(DeliveryListResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Deliveries(
        Guid dispatchId,
        [FromQuery] string? status,
        [FromQuery] long? after,
        [FromQuery] int? take,
        CancellationToken cancellationToken)
    {
        var client = ClientIdentity.From(User);
        if (client is null)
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
            client.Id, dispatchId, status, after, page + 1, cancellationToken);

        if (rows is null)
            return NoSuchDispatch();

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
    /// Adds up to 500 recipients to a dispatch that was opened with <c>sealed: false</c>.
    /// </summary>
    /// <remarks>
    /// Safe to repeat: a recipient the dispatch already holds, with the same content, is
    /// counted as already present and left alone. A delivery id that is already in use with
    /// different content, or by another dispatch, refuses the whole batch with a 409.
    /// </remarks>
    [HttpPost("dispatches/{dispatchId:guid}/deliveries")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    [ProducesResponseType(typeof(AppendResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Append(
        Guid dispatchId, [FromBody] AppendRequest request, CancellationToken cancellationToken)
    {
        var client = ClientIdentity.From(User);
        if (client is null)
            return Unauthorized();

        // The dispatch is read first because its wording decides what a recipient may omit.
        var dispatch = await store.FindAsync(client.Id, dispatchId, cancellationToken);
        if (dispatch is null)
            return NoSuchDispatch();

        var (deliveries, errors) = DispatchValidator.ValidateRecipients(
            request.Recipients, dispatch.HasSubject, dispatch.HasBody);

        if (deliveries is null)
        {
            foreach (var (field, messages) in errors)
                foreach (var message in messages)
                    ModelState.AddModelError(field, message);

            return ValidationProblem(ModelState);
        }

        var result = await store.AppendAsync(client.Id, dispatchId, deliveries, cancellationToken);

        return result.Outcome switch
        {
            AppendOutcome.NotFound => NoSuchDispatch(),

            AppendOutcome.NotOpen => Problem(
                title: "The dispatch is not open.",
                statusCode: StatusCodes.Status409Conflict,
                detail: $"Dispatch {dispatchId} is {result.Dispatch!.State}, and only an open "
                    + "dispatch takes more recipients."),

            AppendOutcome.Conflict => Problem(
                title: "That delivery id is already in use.",
                statusCode: StatusCodes.Status409Conflict,
                detail: $"The delivery id {result.ConflictingId} belongs to a recipient with "
                    + "different content, in this dispatch or another. Nothing from this "
                    + "request was added."),

            _ => Ok(new AppendResponse
            {
                DispatchId = dispatchId,
                State = result.Dispatch!.State,
                Added = result.Added,
                AlreadyPresent = deliveries.Count - result.Added,
                DeliveryCount = result.Dispatch.DeliveryCount
            })
        };
    }

    /// <summary>
    /// Declares an open dispatch complete. From here it is sent when it is due.
    /// </summary>
    /// <remarks>
    /// The client says how many recipients it sent, and the seal is refused unless Clip holds
    /// exactly that many. Nothing of an open dispatch is ever sent, so a client that fails
    /// partway through filling one has mailed nobody. Sealing twice with the same count is
    /// harmless.
    /// </remarks>
    [HttpPost("dispatches/{dispatchId:guid}/seal")]
    [ProducesResponseType(typeof(DispatchResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Seal(
        Guid dispatchId, [FromBody] SealRequest request, CancellationToken cancellationToken)
    {
        var client = ClientIdentity.From(User);
        if (client is null)
            return Unauthorized();

        if (request.ExpectedCount is not { } expected || expected < 0)
        {
            ModelState.AddModelError(
                "expectedCount", "Send the number of recipients the dispatch should hold.");
            return ValidationProblem(ModelState);
        }

        // Checked before the seal, and safely so: files can only be added while the dispatch
        // is open, so the count cannot rise after a seal that this check let through.
        if (request.ExpectedAttachments is { } expectedFiles)
        {
            var attached = await store.ListAttachmentsAsync(client.Id, dispatchId, cancellationToken);
            if (attached is null)
                return NoSuchDispatch();

            if (attached.Count != expectedFiles)
                return Problem(
                    title: "The dispatch does not hold that many files.",
                    statusCode: StatusCodes.Status409Conflict,
                    detail: $"Dispatch {dispatchId} holds {attached.Count} file(s), not {expectedFiles}. "
                        + "It has not been sealed.");
        }

        var (outcome, record) = await store.SealAsync(client.Id, dispatchId, expected, Now(), cancellationToken);

        return outcome switch
        {
            SealOutcome.NotFound => NoSuchDispatch(),

            SealOutcome.CountMismatch => Problem(
                title: "The dispatch does not hold that many recipients.",
                statusCode: StatusCodes.Status409Conflict,
                detail: $"Dispatch {dispatchId} holds {record!.Deliveries().Values.Sum()} "
                    + $"recipient(s), not {expected}. It has not been sealed."),

            SealOutcome.Empty => Problem(
                title: "The dispatch has no recipients.",
                statusCode: StatusCodes.Status409Conflict,
                detail: "Add at least one recipient before sealing, or cancel the dispatch."),

            SealOutcome.Sealed => Ok(await SendSealedAsync(client.Id, record!, cancellationToken)),

            SealOutcome.Cancelled => Problem(
                title: "The dispatch was cancelled.",
                statusCode: StatusCodes.Status409Conflict,
                detail: $"Dispatch {dispatchId} is cancelled and cannot be sealed. A dispatch "
                    + "left open for too long is cancelled automatically."),

            _ => Ok(ToResponse(record!))
        };
    }

    /// <summary>
    /// Stops a dispatch. Deliveries still waiting are cancelled and will never be sent.
    /// </summary>
    /// <remarks>
    /// The answer is the dispatch as it now stands, and its delivery counts say what the
    /// cancel achieved: <c>cancelled</c> were stopped in time, anything else had already gone
    /// to the courier or was in a worker's hands at that moment. Cancelling twice is harmless.
    /// A dispatch that has already completed is a 409, because there is nothing left to stop
    /// and answering 200 would read as though something had been.
    /// </remarks>
    [HttpPost("dispatches/{dispatchId:guid}/cancel")]
    [ProducesResponseType(typeof(DispatchResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Cancel(Guid dispatchId, CancellationToken cancellationToken)
    {
        var client = ClientIdentity.From(User);
        if (client is null)
            return Unauthorized();

        var (outcome, record) = await store.CancelAsync(
            client.Id, dispatchId, By(client), Now(), cancellationToken);

        return Changed(outcome, record, "cancelled");
    }

    /// <summary>
    /// Pauses a dispatch: nothing more of it is sent until it is released.
    /// </summary>
    [HttpPost("dispatches/{dispatchId:guid}/hold")]
    [ProducesResponseType(typeof(DispatchResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Hold(Guid dispatchId, CancellationToken cancellationToken)
    {
        var client = ClientIdentity.From(User);
        if (client is null)
            return Unauthorized();

        var (outcome, record) = await store.HoldAsync(
            client.Id, dispatchId, By(client), Now(), cancellationToken);

        return Changed(outcome, record, "put on hold");
    }

    /// <summary>
    /// Lets a held dispatch carry on.
    /// </summary>
    [HttpPost("dispatches/{dispatchId:guid}/release")]
    [ProducesResponseType(typeof(DispatchResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Release(Guid dispatchId, CancellationToken cancellationToken)
    {
        var client = ClientIdentity.From(User);
        if (client is null)
            return Unauthorized();

        var (outcome, record) = await store.ReleaseAsync(client.Id, dispatchId, Now(), cancellationToken);

        // A dispatch whose last deliveries finished while it was held has nothing left for a
        // worker to do, so no worker will ever mark it completed. It is checked here instead.
        if (outcome == ChangeOutcome.Changed
            && await queue.CompleteDispatchesAsync([dispatchId], Now(), cancellationToken) == 1)
            record = await store.FindAsync(client.Id, dispatchId, cancellationToken);

        if (outcome == ChangeOutcome.Changed)
            signal.Notify();

        return Changed(outcome, record, "released");
    }

    /// <summary>
    /// Cancels one recipient of a dispatch.
    /// </summary>
    /// <remarks>
    /// The answer is the delivery as it now stands. A status of <c>cancelled</c> means it was
    /// stopped; any other status means the cancel came too late and says what happened.
    /// </remarks>
    [HttpPost("dispatches/{dispatchId:guid}/deliveries/{deliveryId:guid}/cancel")]
    [ProducesResponseType(typeof(DeliveryResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> CancelDelivery(
        Guid dispatchId, Guid deliveryId, CancellationToken cancellationToken)
    {
        var client = ClientIdentity.From(User);
        if (client is null)
            return Unauthorized();

        var delivery = await store.CancelDeliveryAsync(
            client.Id, dispatchId, deliveryId, Now(), cancellationToken);

        if (delivery is null)
            return Problem(
                title: "No such delivery",
                statusCode: StatusCodes.Status404NotFound,
                detail: "This client has no delivery with that id in that dispatch.");

        // If that was the last delivery still waiting, the dispatch is done.
        await queue.CompleteDispatchesAsync([dispatchId], Now(), cancellationToken);

        return Ok(ToResponse(delivery));
    }

    private IActionResult Changed(ChangeOutcome outcome, DispatchRecord? record, string verb) => outcome switch
    {
        ChangeOutcome.NotFound => NoSuchDispatch(),

        ChangeOutcome.Refused => Problem(
            title: $"The dispatch cannot be {verb}.",
            statusCode: StatusCodes.Status409Conflict,
            detail: $"Dispatch {record!.DispatchId} is {record.State}, and a {record.State} "
                + $"dispatch cannot be {verb}."),

        _ => Ok(ToResponse(record!))
    };

    /// <summary>Tells the worker there is something due, and passes the answer through.</summary>
    /// <summary>
    /// What a seal answers. A small dispatch that is due now is sent by this request, exactly
    /// as one sealed in the request that created it is: an alert that carries a file has to
    /// be opened, given the file and then sealed, and it should not wait behind a mailout for
    /// that. Anything else is the worker's, and it is told now.
    /// </summary>
    private async Task<DispatchResponse> SendSealedAsync(
        Guid clientId, DispatchRecord record, CancellationToken cancellationToken)
    {
        var immediate = worker.Enabled
            && record.State == DispatchState.Ready
            && record.DeliveryCount <= worker.ImmediateMax
            && (record.SendAt is null || record.SendAt <= Now());

        if (immediate)
        {
            var claim = $"request:{HttpContext.TraceIdentifier}";

            // Seen through even if the client hangs up, as it is when a dispatch is created.
            if (await queue.ClaimDispatchAsync(record.DispatchId, claim, Now(), CancellationToken.None) > 0)
            {
                await pump.SendClaimedAsync(record.DispatchId, claim, CancellationToken.None);
                record = await store.FindAsync(clientId, record.DispatchId, CancellationToken.None)
                    ?? record;
            }
        }

        signal.Notify();

        return immediate ? await WithResults(clientId, record, cancellationToken) : ToResponse(record);
    }

    /// <summary>Who is making a change, as it is written beside the change.</summary>
    private static string By(ClientIdentity client) => $"{client.Handle}/{client.KeyPrefix}";

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    // The same answer whether the dispatch does not exist or belongs to another client, so
    // one client cannot learn which ids are in use.
    private ObjectResult NoSuchDispatch() => Problem(
        title: "No such dispatch",
        statusCode: StatusCodes.Status404NotFound,
        detail: "This client has no dispatch with that id.");

    private static DispatchResponse ToResponse(DispatchRecord record) => new()
    {
        DispatchId = record.DispatchId,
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
