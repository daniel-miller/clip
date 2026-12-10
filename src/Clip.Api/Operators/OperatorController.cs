using Clip.Api.Delivering;
using Clip.Api.Dispatches;
using Clip.Api.Internals;
using Clip.Api.Mail;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Clip.Api.Operators;

/// <summary>
/// What a signed-in person can look at and do: dispatches and their deliveries, and holding,
/// releasing, cancelling and retrying mail.
/// </summary>
/// <remarks>
/// An operator has all of it, for every client, and how this deployment is set up besides. A
/// manager has the mail of the clients they manage and nothing else: a dispatch or delivery
/// of any other client answers 404, exactly as one that does not exist would, so a manager
/// cannot tell what another client has sent.
/// </remarks>
[ApiController]
[Authorize(Policy = OperatorAuthenticationHandler.StaffPolicy)]
public sealed class OperatorController(
    IOperatorReader reader,
    IOperatorActions actions,
    IDeliveryQueue queue,
    WorkerSignal signal,
    ShreddedMail shredded,
    CourierSettings couriers,
    WorkerSettings worker,
    ReleaseSettings release,
    TimeProvider clock,
    ILogger<OperatorController> logger) : ControllerBase
{
    private const int MaxTake = 200;

    /// <summary>Rows in a page when the caller names no size. The web app's too.</summary>
    private const int DefaultPageSize = 25;

    /// <summary>The longest window the dashboard counts over.</summary>
    private const int MaxDashboardDays = 90;

    /// <summary>Dispatches, newest first: every client's, or a manager's own clients'.</summary>
    /// <param name="state">Only dispatches in this state.</param>
    /// <param name="client">Only this client's, by its handle.</param>
    /// <param name="search">Text in the label, the subject or the client's own key.</param>
    /// <param name="page">1-based. Below 1 is read as the first page.</param>
    /// <param name="pageSize">How many to a page, up to 200.</param>
    [HttpGet("operator/dispatches")]
    [ProducesResponseType(typeof(OperatorDispatchPage), StatusCodes.Status200OK)]
    public async Task<IActionResult> Dispatches(
        [FromQuery] string? state, [FromQuery] string? client, [FromQuery] string? search,
        [FromQuery] int page = 1, [FromQuery] int pageSize = DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(state) && !DispatchState.All.Contains(state.Trim()))
            return Problem(
                title: "Unknown state",
                detail: $"Use one of: {string.Join(", ", DispatchState.All)}.",
                statusCode: StatusCodes.Status400BadRequest);

        return Ok(await reader.ListDispatchesAsync(
            state,
            client,
            search,
            Math.Max(1, page),
            PageSize(pageSize),
            Within(),
            cancellationToken));
    }

    /// <summary>The size asked for, or the default when none or nonsense is asked; never past 200.</summary>
    private static int PageSize(int asked) => asked < 1 ? DefaultPageSize : Math.Min(asked, MaxTake);

    [HttpGet("operator/dispatches/{dispatchId:guid}")]
    [ProducesResponseType(typeof(OperatorDispatch), StatusCodes.Status200OK)]
    public async Task<IActionResult> Dispatch(Guid dispatchId, CancellationToken cancellationToken)
    {
        var dispatch = await reader.FindDispatchAsync(dispatchId, cancellationToken);

        return dispatch is null || !Sees(dispatch.ClientHandle) ? NoSuchDispatch() : Ok(dispatch);
    }

    /// <summary>A dispatch's deliveries, in the order they were submitted.</summary>
    /// <param name="dispatchId">The dispatch.</param>
    /// <param name="status">Only deliveries in this status.</param>
    /// <param name="address">Text in the recipient's address.</param>
    /// <param name="page">1-based. Below 1 is read as the first page.</param>
    /// <param name="pageSize">How many to a page, up to 200.</param>
    [HttpGet("operator/dispatches/{dispatchId:guid}/deliveries")]
    [ProducesResponseType(typeof(OperatorDeliveryPage), StatusCodes.Status200OK)]
    public async Task<IActionResult> Deliveries(
        Guid dispatchId, [FromQuery] string? status, [FromQuery] string? address,
        [FromQuery] int page = 1, [FromQuery] int pageSize = DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(status) && !DeliveryStatus.All.Contains(status.Trim()))
            return Problem(
                title: "Unknown status",
                detail: $"Use one of: {string.Join(", ", DeliveryStatus.All)}.",
                statusCode: StatusCodes.Status400BadRequest);

        if (!await SeesDispatch(dispatchId, cancellationToken))
            return NoSuchDispatch();

        var deliveries = await reader.ListDeliveriesAsync(
            dispatchId, status, address, Math.Max(1, page), PageSize(pageSize), cancellationToken);

        return deliveries is null ? NoSuchDispatch() : Ok(deliveries);
    }

    /// <summary>What the courier reported about one delivery, newest first.</summary>
    [HttpGet("operator/deliveries/{deliveryId:guid}/events")]
    [ProducesResponseType(typeof(IReadOnlyList<OperatorEvent>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Events(Guid deliveryId, CancellationToken cancellationToken) =>
        await SeesDelivery(deliveryId, cancellationToken)
            ? Ok(await reader.ListEventsAsync(deliveryId, cancellationToken))
            : Ok(Array.Empty<OperatorEvent>());

    /// <summary>
    /// The message one delivery carries: who it is from and to, its subject and its body.
    /// </summary>
    /// <remarks>
    /// The html is returned as text for the web app to show in a frame that runs no script.
    /// It is what a client submitted, so it is never to be put into a page as markup.
    /// </remarks>
    [HttpGet("operator/deliveries/{deliveryId:guid}/message")]
    [ProducesResponseType(typeof(OperatorMessage), StatusCodes.Status200OK)]
    public async Task<IActionResult> Message(Guid deliveryId, CancellationToken cancellationToken)
    {
        if (!await SeesDelivery(deliveryId, cancellationToken))
            return NoSuchDelivery();

        var message = await reader.FindMessageAsync(deliveryId, cancellationToken);

        return message is null ? NoSuchDelivery() : Ok(message);
    }

    /// <summary>
    /// The newest messages the shredder kept, newest first. Operators only: shredded mail is
    /// kept as files, which do not say whose they are.
    /// </summary>
    [Authorize(Policy = OperatorAuthenticationHandler.Policy)]
    [HttpGet("operator/shredded")]
    [ProducesResponseType(typeof(ShreddedListResponse), StatusCodes.Status200OK)]
    public ActionResult<ShreddedListResponse> Shredded([FromQuery] int take = 100) => Ok(new ShreddedListResponse
    {
        IsWriting = shredded.IsWriting,
        Keep = couriers.Shredder.Keep,
        Items = [.. shredded.Recent(Math.Clamp(take, 1, 500))]
    });

    /// <summary>One shredded message, as the file the shredder wrote. Operators only.</summary>
    [Authorize(Policy = OperatorAuthenticationHandler.Policy)]
    [HttpGet("operator/shredded/{name}")]
    [ProducesResponseType(typeof(ShreddedFileResponse), StatusCodes.Status200OK)]
    public IActionResult ShreddedFile(string name)
    {
        var html = shredded.Read(name);

        return html is null
            ? Problem(title: "No such shredded message", statusCode: StatusCodes.Status404NotFound)
            : Ok(new ShreddedFileResponse { Name = name, Html = html });
    }

    [HttpGet("operator/clients")]
    [ProducesResponseType(typeof(IReadOnlyList<OperatorClient>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Clients(CancellationToken cancellationToken) =>
        Ok(await reader.ListClientsAsync(Within(), cancellationToken));

    /// <summary>
    /// The home page: what became of the mail submitted in the last few days, and what is
    /// waiting now. Every client's for an operator, a manager's own clients' for a manager.
    /// </summary>
    /// <param name="days">How many days back the window reaches, 1 to 90. 1 unless asked.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    [HttpGet("operator/dashboard")]
    [ProducesResponseType(typeof(OperatorDashboard), StatusCodes.Status200OK)]
    public async Task<IActionResult> Dashboard(
        [FromQuery] int days = 1, CancellationToken cancellationToken = default)
    {
        if (days is < 1 or > MaxDashboardDays)
            return Problem(
                title: "Unknown window",
                detail: $"Ask for 1 to {MaxDashboardDays} days.",
                statusCode: StatusCodes.Status400BadRequest);

        return Ok(await reader.ReadDashboardAsync(days, Now(), Within(), cancellationToken));
    }

    /// <summary>
    /// How this deployment sends mail. Names and switches only: no key is ever returned.
    /// Operators only.
    /// </summary>
    [Authorize(Policy = OperatorAuthenticationHandler.Policy)]
    [HttpGet("operator/couriers")]
    [ProducesResponseType(typeof(CouriersResponse), StatusCodes.Status200OK)]
    public ActionResult<CouriersResponse> Couriers() => Ok(new CouriersResponse
    {
        Environment = release.Environment,
        Active = couriers.ActiveName(),
        MailgunDomains = [.. couriers.Mailgun.Domains.Select(x => x.Domain.Trim()).Order()],
        ReceivesEvents = couriers.Mailgun.SigningKeys().Count > 0,
        AllowedRecipients = [.. couriers.AllowedRecipients],
        AlwaysDeliver =
        [
            .. couriers.AlwaysDeliver
                .Select(x => new AlwaysDeliverRule { Client = x.Client.Trim(), Tag = x.Tag.Trim() })
                .OrderBy(x => x.Client, StringComparer.Ordinal)
                .ThenBy(x => x.Tag, StringComparer.Ordinal)
        ],
        WorkerEnabled = worker.Enabled,
        RetainDays = worker.RetainDays
    });

    /// <summary>Pauses a dispatch: nothing more of it is sent until it is released.</summary>
    [FromTheWebApp]
    [HttpPost("operator/dispatches/{dispatchId:guid}/hold")]
    [ProducesResponseType(typeof(OperatorDispatch), StatusCodes.Status200OK)]
    public async Task<IActionResult> Hold(Guid dispatchId, CancellationToken cancellationToken) =>
        await SeesDispatch(dispatchId, cancellationToken)
            ? await Changed(
                dispatchId, "held", await actions.HoldAsync(dispatchId, By(), Now(), cancellationToken))
            : NoSuchDispatch();

    /// <summary>Lets a held dispatch carry on.</summary>
    [FromTheWebApp]
    [HttpPost("operator/dispatches/{dispatchId:guid}/release")]
    [ProducesResponseType(typeof(OperatorDispatch), StatusCodes.Status200OK)]
    public async Task<IActionResult> Release(Guid dispatchId, CancellationToken cancellationToken)
    {
        if (!await SeesDispatch(dispatchId, cancellationToken))
            return NoSuchDispatch();

        var change = await actions.ReleaseAsync(dispatchId, cancellationToken);

        if (change.Outcome == ChangeOutcome.Changed)
        {
            // A dispatch whose last deliveries finished while it was held has nothing left
            // for a worker to do, so no worker will ever mark it completed.
            await queue.CompleteDispatchesAsync([dispatchId], Now(), cancellationToken);
            signal.Notify();
        }

        return await Changed(dispatchId, "released", change);
    }

    /// <summary>
    /// Stops a dispatch. Deliveries still waiting are cancelled and will never be sent; the
    /// counts in the answer say how many that was.
    /// </summary>
    [FromTheWebApp]
    [HttpPost("operator/dispatches/{dispatchId:guid}/cancel")]
    [ProducesResponseType(typeof(OperatorDispatch), StatusCodes.Status200OK)]
    public async Task<IActionResult> Cancel(Guid dispatchId, CancellationToken cancellationToken) =>
        await SeesDispatch(dispatchId, cancellationToken)
            ? await Changed(
                dispatchId, "cancelled",
                await actions.CancelAsync(dispatchId, By(), Now(), cancellationToken))
            : NoSuchDispatch();

    /// <summary>
    /// Sends again every delivery of a dispatch that failed or was rejected before the
    /// courier took it. Mail the courier accepted and later bounced is not included.
    /// </summary>
    [FromTheWebApp]
    [HttpPost("operator/dispatches/{dispatchId:guid}/retry")]
    [ProducesResponseType(typeof(RetryResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Retry(Guid dispatchId, CancellationToken cancellationToken)
    {
        if (!await SeesDispatch(dispatchId, cancellationToken))
            return NoSuchDispatch();

        var change = await actions.RetryAsync(dispatchId, Now(), cancellationToken);

        if (change.Outcome == ChangeOutcome.NotFound)
            return NoSuchDispatch();

        if (change.Outcome == ChangeOutcome.Refused)
            return Refused("The dispatch cannot be sent again.", change.Reason);

        if (change.Retried > 0)
        {
            logger.LogInformation(
                "Operator {Operator} retried {Count} deliveries of dispatch {DispatchId}",
                Email(), change.Retried, dispatchId);
            signal.Notify();
        }

        return Ok(new RetryResponse
        {
            Retried = change.Retried,
            Dispatch = await reader.FindDispatchAsync(dispatchId, cancellationToken)
        });
    }

    /// <summary>Cancels one recipient that is still waiting.</summary>
    [FromTheWebApp]
    [HttpPost("operator/deliveries/{deliveryId:guid}/cancel")]
    [ProducesResponseType(typeof(OperatorDelivery), StatusCodes.Status200OK)]
    public async Task<IActionResult> CancelDelivery(Guid deliveryId, CancellationToken cancellationToken)
    {
        if (!await SeesDelivery(deliveryId, cancellationToken))
            return NoSuchDelivery();

        var change = await actions.CancelDeliveryAsync(deliveryId, Now(), cancellationToken);

        // If that was the last delivery still waiting, the dispatch is done.
        if (change.Outcome == ChangeOutcome.Changed)
            await queue.CompleteDispatchesAsync([change.DispatchId!.Value], Now(), cancellationToken);

        return Changed(deliveryId, "cancelled", change);
    }

    /// <summary>
    /// Sends one failed or rejected delivery again, whether or not the courier took it the
    /// first time. Its attempts are counted from nothing.
    /// </summary>
    [FromTheWebApp]
    [HttpPost("operator/deliveries/{deliveryId:guid}/retry")]
    [ProducesResponseType(typeof(OperatorDelivery), StatusCodes.Status200OK)]
    public async Task<IActionResult> RetryDelivery(Guid deliveryId, CancellationToken cancellationToken)
    {
        if (!await SeesDelivery(deliveryId, cancellationToken))
            return NoSuchDelivery();

        var change = await actions.RetryDeliveryAsync(deliveryId, Now(), cancellationToken);

        if (change.Outcome == ChangeOutcome.Changed)
            signal.Notify();

        return Changed(deliveryId, "retried", change);
    }

    private async Task<IActionResult> Changed(Guid dispatchId, string verb, DispatchChange change)
    {
        if (change.Outcome == ChangeOutcome.NotFound)
            return NoSuchDispatch();

        if (change.Outcome == ChangeOutcome.Refused)
            return Refused("The dispatch cannot be changed.", change.Reason);

        if (change.Outcome == ChangeOutcome.Changed)
            logger.LogInformation(
                "Operator {Operator} {Verb} dispatch {DispatchId}", Email(), verb, dispatchId);

        return Ok(await reader.FindDispatchAsync(dispatchId, HttpContext.RequestAborted));
    }

    private IActionResult Changed(Guid deliveryId, string verb, DeliveryChange change)
    {
        if (change.Outcome == ChangeOutcome.NotFound)
            return NoSuchDelivery();

        if (change.Outcome == ChangeOutcome.Refused)
            return Refused("The delivery cannot be changed.", change.Reason);

        if (change.Outcome == ChangeOutcome.Changed)
            logger.LogInformation(
                "Operator {Operator} {Verb} delivery {DeliveryId} of dispatch {DispatchId}",
                Email(), verb, deliveryId, change.DispatchId);

        return Ok(change.Delivery);
    }

    private ObjectResult Refused(string title, string? reason) => Problem(
        title: title,
        detail: reason,
        statusCode: StatusCodes.Status409Conflict);

    private string Email() =>
        User.FindFirst(OperatorAuthenticationHandler.EmailClaim)?.Value ?? "unknown";

    /// <summary>
    /// The handles of the only clients this person sees, or null for an operator, who sees
    /// them all.
    /// </summary>
    private IReadOnlyList<string>? Within() =>
        User.HasClaim(OperatorAuthenticationHandler.RoleClaim, OperatorAuthenticationHandler.OperatorRole)
            ? null
            : [.. User.FindAll(OperatorAuthenticationHandler.ClientClaim).Select(x => x.Value)];

    private bool Sees(string? clientHandle)
    {
        var within = Within();

        return within is null
            || (clientHandle is not null && within.Contains(clientHandle, StringComparer.OrdinalIgnoreCase));
    }

    // An operator is not asked about: the read that follows says whether the thing exists.
    private async Task<bool> SeesDispatch(Guid dispatchId, CancellationToken cancellationToken) =>
        Within() is null || Sees(await reader.ClientOfDispatchAsync(dispatchId, cancellationToken));

    private async Task<bool> SeesDelivery(Guid deliveryId, CancellationToken cancellationToken) =>
        Within() is null || Sees(await reader.ClientOfDeliveryAsync(deliveryId, cancellationToken));

    /// <summary>Who is making a change, as it is written beside the change.</summary>
    private string By()
    {
        var by = $"operator/{Email()}";
        return by.Length <= 254 ? by : by[..254];
    }

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    private ObjectResult NoSuchDispatch() => Problem(
        title: "No such dispatch",
        statusCode: StatusCodes.Status404NotFound);

    private ObjectResult NoSuchDelivery() => Problem(
        title: "No such delivery",
        statusCode: StatusCodes.Status404NotFound);
}

public sealed class RetryResponse
{
    /// <summary>How many deliveries were put back in the queue. Zero when none qualified.</summary>
    public int Retried { get; set; }

    public OperatorDispatch? Dispatch { get; set; }
}

public sealed class ShreddedListResponse
{
    /// <summary>False when the shredder only logs, so there is nothing to list.</summary>
    public bool IsWriting { get; set; }

    /// <summary>How many files the shredder keeps before removing the oldest.</summary>
    public int Keep { get; set; }

    public List<ShreddedMessage> Items { get; set; } = [];
}

public sealed class ShreddedFileResponse
{
    public string Name { get; set; } = string.Empty;

    /// <summary>The whole file as text, for a frame that runs no script.</summary>
    public string Html { get; set; } = string.Empty;
}

public sealed class CouriersResponse
{
    public string Environment { get; set; } = string.Empty;

    /// <summary><c>shredder</c> or <c>mailgun</c>.</summary>
    public string Active { get; set; } = string.Empty;

    /// <summary>The sending domains this deployment holds a Mailgun key for.</summary>
    public List<string> MailgunDomains { get; set; } = [];

    /// <summary>Whether a webhook signing key is set, so Mailgun's delivery events are accepted.</summary>
    public bool ReceivesEvents { get; set; }

    /// <summary>The only recipients mail really reaches. Empty means everyone.</summary>
    public List<string> AllowedRecipients { get; set; } = [];

    /// <summary>
    /// The clients' tags whose mail reaches its recipient past <see cref="AllowedRecipients"/>,
    /// one message to a dispatch.
    /// </summary>
    public List<AlwaysDeliverRule> AlwaysDeliver { get; set; } = [];

    public bool WorkerEnabled { get; set; }

    public int RetainDays { get; set; }
}
