using System.Text.RegularExpressions;

using Clip.Api.Clients;
using Clip.Api.Delivering;
using Clip.Api.Dispatches;
using Clip.Api.Internals;
using Clip.Api.Mail;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Clip.Api.Operators;

/// <summary>
/// What a signed-in person can look at and do: dispatches and their deliveries, holding,
/// releasing, cancelling and retrying mail, and editing a client.
/// </summary>
/// <remarks>
/// Everything here is an operator's, across every client. A dispatch, a delivery or a client that
/// does not exist answers 404.
/// </remarks>
[ApiController]
[Authorize(Policy = OperatorAuthenticationHandler.Policy)]
public sealed partial class OperatorController(
    IOperatorReader reader,
    IOperatorActions actions,
    IClientEditor editor,
    IDeliveryQueue queue,
    WorkerSignal signal,
    ShreddedMail shredded,
    CourierSettings couriers,
    ActiveCourier active,
    AlwaysDeliverRules always,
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

    private const int MaxClientName = 100;
    private const int MaxClientHandle = 100;
    private const int MaxDomain = 253;
    private const int MaxTag = 128;

    // The same shapes the database checks, so a refusal comes with a reason and not a 500.
    [GeneratedRegex("^[a-z][a-z0-9-]*$")]
    private static partial Regex HandleShape();

    [GeneratedRegex(@"^[a-z0-9]([a-z0-9-]*[a-z0-9])?(\.[a-z0-9]([a-z0-9-]*[a-z0-9])?)+$")]
    private static partial Regex DomainShape();

    /// <summary>Dispatches, newest first.</summary>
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
            cancellationToken));
    }

    /// <summary>The size asked for, or the default when none or nonsense is asked; never past 200.</summary>
    private static int PageSize(int asked) => asked < 1 ? DefaultPageSize : Math.Min(asked, MaxTake);

    [HttpGet("operator/dispatches/{dispatchId:guid}")]
    [ProducesResponseType(typeof(OperatorDispatch), StatusCodes.Status200OK)]
    public async Task<IActionResult> Dispatch(Guid dispatchId, CancellationToken cancellationToken)
    {
        var dispatch = await reader.FindDispatchAsync(dispatchId, cancellationToken);

        return dispatch is null ? NoSuchDispatch() : Ok(dispatch);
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

        var deliveries = await reader.ListDeliveriesAsync(
            dispatchId, status, address, Math.Max(1, page), PageSize(pageSize), cancellationToken);

        return deliveries is null ? NoSuchDispatch() : Ok(deliveries);
    }

    /// <summary>What the courier reported about one delivery, newest first.</summary>
    [HttpGet("operator/deliveries/{deliveryId:guid}/events")]
    [ProducesResponseType(typeof(IReadOnlyList<OperatorEvent>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Events(Guid deliveryId, CancellationToken cancellationToken) =>
        Ok(await reader.ListEventsAsync(deliveryId, cancellationToken));

    /// <summary>
    /// What the couriers reported, newest first. An event about mail Clip never sent matched no
    /// delivery, so it names no client.
    /// </summary>
    /// <param name="type">Only events of this type, such as delivered or failed.</param>
    /// <param name="client">Only events about this client's mail, by its handle.</param>
    /// <param name="search">Text in the recipient, the courier's message id, the domain or the reason.</param>
    /// <param name="matched">True for events about mail Clip sent, false for the rest.</param>
    /// <param name="queue1">Only events whose queue's first part is this, such as an environment.</param>
    /// <param name="queue2">Only events whose queue's second part is this.</param>
    /// <param name="page">1-based. Below 1 is read as the first page.</param>
    /// <param name="pageSize">How many to a page, up to 200.</param>
    [HttpGet("operator/events")]
    [ProducesResponseType(typeof(OperatorCourierEventPage), StatusCodes.Status200OK)]
    public async Task<IActionResult> CourierEvents(
        [FromQuery] string? type, [FromQuery] string? client, [FromQuery] string? search,
        [FromQuery] bool? matched, [FromQuery] string? queue1, [FromQuery] string? queue2,
        [FromQuery] int page = 1, [FromQuery] int pageSize = DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var found = await reader.ListCourierEventsAsync(
            type,
            client,
            search,
            matched,
            Math.Max(1, page),
            PageSize(pageSize),
            Queue() with { First = queue1, Rest = queue2 },
            cancellationToken);

        return Ok(found);
    }

    /// <summary>
    /// The parts of the queue names among the events, each with the name this deployment gives
    /// it in <c>Clip:Couriers:Mailgun:QueueParts</c> and the values seen, for the page to offer
    /// as filters. Empty when the deployment names no parts.
    /// </summary>
    [HttpGet("operator/events/queues")]
    [ProducesResponseType(typeof(IReadOnlyList<EventQueuePart>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CourierEventQueues(CancellationToken cancellationToken)
    {
        var labels = QueueLabels();

        if (labels.Count == 0)
            return Ok(Array.Empty<EventQueuePart>());

        var names = await reader.ListEventQueuesAsync(Queue(), cancellationToken);

        return Ok(QueueParts(labels, names));
    }

    /// <summary>How this deployment's senders name their queues.</summary>
    private EventQueue Queue() => new(couriers.Mailgun.QueueVariable, couriers.Mailgun.QueueSeparator);

    /// <summary>
    /// What this deployment calls the parts of a queue's name, in order. Empty when it names
    /// none, and never more than the two a name is split into.
    /// </summary>
    private List<string> QueueLabels() =>
    [
        .. couriers.Mailgun.QueueParts
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Take(2)
    ];

    /// <summary>Each part that is named, with the values seen in it.</summary>
    private static List<EventQueuePart> QueueParts(
        List<string> labels, IEnumerable<EventQueueName> names)
    {
        var seen = names.ToList();

        var parts = new List<EventQueuePart>
        {
            new() { Label = labels[0], Values = Distinct(seen.Select(x => x.First)) }
        };

        if (labels.Count > 1)
            parts.Add(new EventQueuePart { Label = labels[1], Values = Distinct(seen.Select(x => x.Rest)) });

        return parts;

        static List<string> Distinct(IEnumerable<string?> values) =>
            [.. values.Where(x => !string.IsNullOrEmpty(x)).Select(x => x!).Distinct().Order(StringComparer.Ordinal)];
    }

    /// <summary>One event, with what the courier sent while that is still kept.</summary>
    [HttpGet("operator/events/{eventId:guid}")]
    [ProducesResponseType(typeof(OperatorCourierEvent), StatusCodes.Status200OK)]
    public async Task<IActionResult> CourierEvent(Guid eventId, CancellationToken cancellationToken)
    {
        var found = await reader.FindCourierEventAsync(eventId, Queue(), cancellationToken);

        if (found is null)
            return Problem(title: "No such event", statusCode: StatusCodes.Status404NotFound);

        return Ok(found);
    }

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
        var message = await reader.FindMessageAsync(deliveryId, cancellationToken);

        return message is null ? NoSuchDelivery() : Ok(message);
    }

    /// <summary>The newest messages the shredder kept, newest first, courier tests included.</summary>
    /// <param name="queue1">Only messages whose queue's first part is this, such as an environment.</param>
    /// <param name="queue2">Only messages whose queue's second part is this.</param>
    /// <param name="take">How many, up to 500.</param>
    [HttpGet("operator/shredded")]
    [ProducesResponseType(typeof(ShreddedListResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<ShreddedListResponse>> Shredded(
        [FromQuery] string? queue1, [FromQuery] string? queue2, [FromQuery] int take = 100,
        CancellationToken cancellationToken = default)
    {
        take = Math.Clamp(take, 1, 500);
        var queue = Queue() with { First = queue1, Rest = queue2 };

        // The newest files, unless only some queues are asked for. Then the newest that qualify
        // can be further back.
        var picking = !string.IsNullOrWhiteSpace(queue1) || !string.IsNullOrWhiteSpace(queue2);

        var items = picking
            ? shredded.Recent(MaxShreddedSearched).Where(x => queue.Matches(x.Queue)).Take(take)
            : shredded.Recent(take);

        var messages = items.ToList();

        // Looked up now and not kept in the file, so mail shredded before this was asked has them
        // too, and a client renamed since is given its current handle. A courier test is no
        // delivery, and a delivery can be removed before its file: both go without.
        var sources = (await reader.FindSourcesAsync(
                [.. messages.Select(x => x.DeliveryId).OfType<Guid>().Where(x => x != Guid.Empty).Distinct()],
                cancellationToken))
            .ToDictionary(x => x.DeliveryId);

        return Ok(new ShreddedListResponse
        {
            IsWriting = shredded.IsWriting,
            Keep = couriers.Shredder.Keep,
            Items =
            [
                .. messages.Select(x =>
                    x.DeliveryId is { } id && sources.TryGetValue(id, out var source)
                        ? x with { Client = source.Client, DispatchId = source.DispatchId }
                        : x)
            ]
        });
    }

    /// <summary>
    /// The parts of the queue names among the shredded mail, for the page to offer as filters,
    /// as <c>operator/events/queues</c> gives them for events. Empty when the deployment names
    /// no parts.
    /// </summary>
    [HttpGet("operator/shredded/queues")]
    [ProducesResponseType(typeof(IReadOnlyList<EventQueuePart>), StatusCodes.Status200OK)]
    public IActionResult ShreddedQueues()
    {
        var labels = QueueLabels();

        if (labels.Count == 0)
            return Ok(Array.Empty<EventQueuePart>());

        var queue = Queue();

        return Ok(QueueParts(
            labels,
            shredded.Recent(MaxShreddedSearched).Select(x => queue.Split(x.Queue)).OfType<EventQueueName>()));
    }

    /// <summary>
    /// How many of the newest shredded files are looked through for the queues asked for. The shredder keeps 500 unless told to keep more, or all of them.
    /// </summary>
    private const int MaxShreddedSearched = 2000;

    /// <summary>One shredded message, as the file the shredder wrote.</summary>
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
        Ok(await reader.ListClientsAsync(cancellationToken));

    /// <summary>
    /// Changes a client's name, handle and sending domains. The body states all three as they
    /// are to be; a handle left out stays as it is.
    /// </summary>
    [FromTheWebApp]
    [HttpPut("operator/clients/{handle}")]
    [ProducesResponseType(typeof(OperatorClient), StatusCodes.Status200OK)]
    public async Task<IActionResult> EditClient(
        string handle, [FromBody] EditClientRequest request, CancellationToken cancellationToken)
    {
        var client = (await reader.ListClientsAsync(cancellationToken))
            .FirstOrDefault(x => x.Handle == handle);

        if (client is null)
            return NoSuchClient();

        var name = request.Name?.Trim() ?? string.Empty;

        if (name.Length is 0 or > MaxClientName || name.Any(char.IsControl))
            return Invalid(
                "The app needs a name.", $"Give it a name of at most {MaxClientName} characters.");

        var newHandle = string.IsNullOrWhiteSpace(request.Handle) ? client.Handle : request.Handle.Trim();

        if (newHandle.Length > MaxClientHandle || !HandleShape().IsMatch(newHandle))
            return Invalid(
                "That handle cannot be used.",
                "A handle starts with a lowercase letter and holds lowercase letters, digits and "
                + $"hyphens, at most {MaxClientHandle} characters.");

        if (request.Domains is null)
            return Invalid(
                "The sending domains are missing.", "Send every domain the app is to keep.");

        var domains = request.Domains
            .Select(x => (x ?? string.Empty).Trim().ToLowerInvariant())
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();

        var added = domains.Except(client.Domains).ToList();
        var removed = client.Domains.Except(domains).ToList();

        // Only what is new is checked: a domain the client already has is not refused now.
        var malformed = added.FirstOrDefault(x => x.Length > MaxDomain || !DomainShape().IsMatch(x));

        if (malformed is not null)
            return Invalid(
                "That is not a sending domain.",
                $"'{malformed}' is not a domain name such as mg.example.org.");

        var outcome = await editor.EditAsync(
            client.Handle,
            new ClientEdit(newHandle, name, domains),
            cancellationToken);

        if (outcome == ClientEditOutcome.NotFound)
            return NoSuchClient();

        if (outcome == ClientEditOutcome.HandleTaken)
            return Refused("That handle is taken.", $"Another app is already called '{newHandle}'.");

        logger.LogInformation(
            "Operator {Operator} edited client {Client}: name {OldName} to {Name}, handle to {Handle}, "
            + "domains added [{Added}], removed [{Removed}]",
            Email(), client.Handle, client.Name, name, newHandle,
            string.Join(", ", added), string.Join(", ", removed));

        var edited = (await reader.ListClientsAsync(cancellationToken))
            .FirstOrDefault(x => x.Handle == newHandle);

        return edited is null ? NoSuchClient() : Ok(edited);
    }

    /// <summary>
    /// The tags of a client's mail that reach their recipient past the allow-list, one message to
    /// a dispatch: configuration's, each default taken away, and each tag added.
    /// </summary>
    [HttpGet("operator/clients/{handle}/always-deliver")]
    [ProducesResponseType(typeof(ClientAlwaysDeliverResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> AlwaysDeliver(string handle, CancellationToken cancellationToken)
    {
        var client = (await reader.ListClientsAsync(cancellationToken))
            .FirstOrDefault(x => x.Handle == handle);

        return client is null ? NoSuchClient() : Ok(await DescribeAlwaysDeliver(client.Handle, cancellationToken));
    }

    /// <summary>
    /// Makes these the tags of a client's mail that reach their recipient past the allow-list,
    /// from the worker's next pass. The body names every tag that is to apply: a default left
    /// out is taken away, and the defaults alone go back to configuration's rules.
    /// </summary>
    /// <remarks>
    /// Adding a tag lets mail reach people the allow-list keeps it from, so
    /// every change is logged as a warning.
    /// </remarks>
    [FromTheWebApp]
    [HttpPut("operator/clients/{handle}/always-deliver")]
    [ProducesResponseType(typeof(ClientAlwaysDeliverResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> SetAlwaysDeliver(
        string handle, [FromBody] SetAlwaysDeliverRequest request, CancellationToken cancellationToken)
    {
        var client = (await reader.ListClientsAsync(cancellationToken))
            .FirstOrDefault(x => x.Handle == handle);

        if (client is null)
            return NoSuchClient();

        if (request.Tags is null)
            return Invalid("The tags are missing.", "Send every tag that is to be always delivered.");

        var tags = request.Tags
            .Select(x => (x ?? string.Empty).Trim())
            .DistinctBy(x => x.ToLowerInvariant())
            .ToList();

        var malformed = tags.FirstOrDefault(x => x.Length is 0 or > MaxTag || x.Any(char.IsControl));

        if (malformed is not null)
            return Invalid(
                "That tag cannot be used.",
                $"A tag is the one the app puts on its dispatch, on one line, at most {MaxTag} characters.");

        var before = (await always.InForceAsync(client.Handle, cancellationToken)).Select(x => x.Tag).ToList();

        if (!await always.SetAsync(client.Handle, tags, By(), Now(), cancellationToken))
            return NoSuchClient();

        var after = await DescribeAlwaysDeliver(client.Handle, cancellationToken);
        var now = after.Tags.Where(x => !x.IsRemoved).Select(x => x.Tag).ToList();
        var added = now.Except(before, StringComparer.OrdinalIgnoreCase).ToList();
        var removed = before.Except(now, StringComparer.OrdinalIgnoreCase).ToList();

        if (added.Count > 0 || removed.Count > 0)
            logger.LogWarning(
                "Operator {Operator} changed the always-delivered tags of client {Client}: added [{Added}], "
                + "removed [{Removed}]; mail reaches {Reach}",
                Email(), client.Handle,
                string.Join(", ", added), string.Join(", ", removed), after.MailReaches);

        return Ok(after);
    }

    private async Task<ClientAlwaysDeliverResponse> DescribeAlwaysDeliver(
        string handle, CancellationToken cancellationToken) => new()
    {
        MailReaches = couriers.Reach((await active.ReadAsync(cancellationToken)).Active),
        Tags = [.. await always.ForClientAsync(handle, cancellationToken)]
    };

    /// <summary>
    /// The home page: what became of the mail submitted in the last few days, and what is
    /// waiting now.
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

        return Ok(await reader.ReadDashboardAsync(days, Now(), cancellationToken));
    }

    /// <summary>
    /// How this deployment sends mail. Names and switches only: no key is ever returned.
    /// </summary>
    [HttpGet("operator/couriers")]
    [ProducesResponseType(typeof(CouriersResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<CouriersResponse>> Couriers(CancellationToken cancellationToken)
    {
        var choice = await active.ReadAsync(cancellationToken);

        return Ok(new CouriersResponse
        {
            Environment = release.Environment,
            Active = choice.Active,
            Configured = choice.Configured,
            MailgunDomains = [.. couriers.Mailgun.Domains.Select(x => x.Domain.Trim()).Order()],
            ReceivesEvents = !string.IsNullOrWhiteSpace(couriers.Mailgun.WebhookSigningKey),
            AllowedRecipients = [.. couriers.AllowedRecipients],
            AlwaysDeliver = [.. await always.InForceAsync(ct: cancellationToken)],
            WorkerEnabled = worker.Enabled,
            RetainDays = worker.RetainDays
        });
    }

    /// <summary>
    /// Which courier carries the mail, whether an operator chose it, and the couriers that may
    /// be chosen here.
    /// </summary>
    [HttpGet("operator/couriers/active")]
    [ProducesResponseType(typeof(ActiveCourierResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<ActiveCourierResponse>> ReadCourierChoice(CancellationToken cancellationToken) =>
        Ok(await DescribeActiveCourier(cancellationToken));

    /// <summary>
    /// Puts a courier in place of configuration's, from the worker's next pass. Only one that
    /// reaches no more people than configuration's courier is taken: the shredder anywhere,
    /// Mailgun only where configuration already sends with it.
    /// </summary>
    [FromTheWebApp]
    [HttpPut("operator/couriers/active")]
    [ProducesResponseType(typeof(ActiveCourierResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> ChooseCourier(
        [FromBody] ChooseCourierRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Courier))
            return Invalid("No courier", $"Name one of: {string.Join(", ", Mail.Couriers.Names)}.");

        var before = (await active.ReadAsync(cancellationToken)).Active;
        var outcome = await active.ChooseAsync(request.Courier, By(), Now(), cancellationToken);

        if (outcome == CourierChoiceOutcome.Unknown)
            return Invalid(
                "Unknown courier", $"Name one of: {string.Join(", ", Mail.Couriers.Names)}.");

        if (outcome == CourierChoiceOutcome.Wider)
            return Problem(
                title: "That courier would reach more people than configuration's.",
                detail: $"Configuration names {couriers.ConfiguredName()}. A courier that sends "
                    + "more mail than it does is chosen in configuration, and comes into force at "
                    + "the next restart.",
                statusCode: StatusCodes.Status422UnprocessableEntity);

        var after = await DescribeActiveCourier(cancellationToken);

        if (after.Active != before)
            logger.LogWarning(
                "Operator {Operator} switched the active courier from {Before} to {After}; "
                + "configuration names {Configured}",
                Email(), before, after.Active, after.Configured);

        return Ok(after);
    }

    /// <summary>
    /// Goes back to the courier configuration names, from the worker's next pass.
    /// </summary>
    [FromTheWebApp]
    [HttpDelete("operator/couriers/active")]
    [ProducesResponseType(typeof(ActiveCourierResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<ActiveCourierResponse>> ResetCourier(CancellationToken cancellationToken)
    {
        var before = (await active.ReadAsync(cancellationToken)).Active;

        await active.ResetAsync(cancellationToken);

        var after = await DescribeActiveCourier(cancellationToken);

        if (after.Active != before)
            logger.LogWarning(
                "Operator {Operator} switched the active courier from {Before} back to "
                + "configuration's {After}",
                Email(), before, after.Active);

        return Ok(after);
    }

    private async Task<ActiveCourierResponse> DescribeActiveCourier(CancellationToken cancellationToken)
    {
        var choice = await active.ReadAsync(cancellationToken);

        return new ActiveCourierResponse
        {
            Active = choice.Active,
            Configured = choice.Configured,
            ChangedBy = choice.Override?.ChangedBy,
            ChangedAt = choice.Override?.ChangedAt,
            Choices = [.. active.Choices()]
        };
    }

    /// <summary>Pauses a dispatch: nothing more of it is sent until it is released.</summary>
    [FromTheWebApp]
    [HttpPost("operator/dispatches/{dispatchId:guid}/hold")]
    [ProducesResponseType(typeof(OperatorDispatch), StatusCodes.Status200OK)]
    public async Task<IActionResult> Hold(Guid dispatchId, CancellationToken cancellationToken) =>
        await Changed(
            dispatchId, "held", await actions.HoldAsync(dispatchId, By(), Now(), cancellationToken));

    /// <summary>Lets a held dispatch carry on.</summary>
    [FromTheWebApp]
    [HttpPost("operator/dispatches/{dispatchId:guid}/release")]
    [ProducesResponseType(typeof(OperatorDispatch), StatusCodes.Status200OK)]
    public async Task<IActionResult> Release(Guid dispatchId, CancellationToken cancellationToken)
    {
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
        await Changed(
            dispatchId, "cancelled", await actions.CancelAsync(dispatchId, By(), Now(), cancellationToken));

    /// <summary>
    /// Sends again every delivery of a dispatch that failed or was rejected before the
    /// courier took it. Mail the courier accepted and later bounced is not included.
    /// </summary>
    [FromTheWebApp]
    [HttpPost("operator/dispatches/{dispatchId:guid}/retry")]
    [ProducesResponseType(typeof(RetryResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Retry(Guid dispatchId, CancellationToken cancellationToken)
    {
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

    /// <summary>Who is making a change, as it is written beside the change.</summary>
    private string By()
    {
        var by = $"operator/{Email()}";
        return by.Length <= 254 ? by : by[..254];
    }

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    private ObjectResult Invalid(string title, string detail) => Problem(
        title: title,
        detail: detail,
        statusCode: StatusCodes.Status400BadRequest);

    private ObjectResult NoSuchClient() => Problem(
        title: "No such app",
        statusCode: StatusCodes.Status404NotFound);

    private ObjectResult NoSuchDispatch() => Problem(
        title: "No such dispatch",
        statusCode: StatusCodes.Status404NotFound);

    private ObjectResult NoSuchDelivery() => Problem(
        title: "No such delivery",
        statusCode: StatusCodes.Status404NotFound);
}

/// <summary>One part of a queue's name, as a filter: what to call it and the values to offer.</summary>
public sealed class EventQueuePart
{
    public string Label { get; set; } = string.Empty;

    public List<string> Values { get; set; } = [];
}

public sealed class EditClientRequest
{
    public string? Name { get; set; }

    /// <summary>The handle the client is to have. Left out, it keeps the one it has.</summary>
    public string? Handle { get; set; }

    /// <summary>Every sending domain the client is to have. One left out is taken away.</summary>
    public List<string?>? Domains { get; set; }
}

/// <summary>A client's always-delivered tags, and whether they matter here.</summary>
public sealed class ClientAlwaysDeliverResponse
{
    /// <summary>
    /// Who this environment's mail reaches: <c>nobody</c>, <c>allowed</c> or <c>everyone</c>.
    /// The tags only change anything while it is <c>allowed</c>.
    /// </summary>
    public string MailReaches { get; set; } = string.Empty;

    /// <summary>Every tag that applies, and each default taken away, by tag.</summary>
    public List<AlwaysDeliverTag> Tags { get; set; } = [];
}

public sealed class SetAlwaysDeliverRequest
{
    /// <summary>Every tag that is to be always delivered. A default left out is taken away.</summary>
    public List<string?>? Tags { get; set; }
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

    /// <summary>
    /// <c>shredder</c> or <c>mailgun</c>: the courier in force, which an operator may have
    /// chosen in place of <see cref="Configured"/>.
    /// </summary>
    public string Active { get; set; } = string.Empty;

    /// <summary>The courier configuration names.</summary>
    public string Configured { get; set; } = string.Empty;

    /// <summary>The sending domains this deployment holds a Mailgun key for.</summary>
    public List<string> MailgunDomains { get; set; } = [];

    /// <summary>Whether a webhook signing key is set, so Mailgun's delivery events are accepted.</summary>
    public bool ReceivesEvents { get; set; }

    /// <summary>The only recipients mail really reaches. Empty means everyone.</summary>
    public List<string> AllowedRecipients { get; set; } = [];

    /// <summary>
    /// The clients' tags whose mail reaches its recipient past <see cref="AllowedRecipients"/>,
    /// one message to a dispatch: configuration's, as operators changed them.
    /// </summary>
    public List<AlwaysDeliverTag> AlwaysDeliver { get; set; } = [];

    public bool WorkerEnabled { get; set; }

    public int RetainDays { get; set; }
}

/// <summary>Which courier carries the mail, and whether an operator chose it.</summary>
public sealed class ActiveCourierResponse
{
    /// <summary>The courier in force.</summary>
    public string Active { get; set; } = string.Empty;

    /// <summary>The courier configuration names, which is in force when nobody chose another.</summary>
    public string Configured { get; set; } = string.Empty;

    /// <summary>Who chose <see cref="Active"/>, as <c>operator/address</c>. Null when nobody did.</summary>
    public string? ChangedBy { get; set; }

    /// <summary>When it was chosen. Null when nobody chose it.</summary>
    public DateTime? ChangedAt { get; set; }

    /// <summary>
    /// The couriers that may be chosen here, configuration's first: those that reach no more
    /// people than it does.
    /// </summary>
    public List<string> Choices { get; set; } = [];
}

public sealed class ChooseCourierRequest
{
    /// <summary><c>shredder</c> or <c>mailgun</c>. Configuration's own goes back to it.</summary>
    public string? Courier { get; set; }
}
