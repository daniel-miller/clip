using System.Text.Json;

using Dapper;

using Npgsql;

namespace Clip.Api.Operators;

// What an operator sees. Unlike a client's view, these are not limited to one client, and
// they name the client each dispatch belongs to.

public sealed class OperatorDispatch
{
    public Guid DispatchId { get; set; }

    public string ClientHandle { get; set; } = string.Empty;

    public string ClientName { get; set; } = string.Empty;

    public string? Label { get; set; }

    public string? Subject { get; set; }

    public string State { get; set; } = string.Empty;

    public string Domain { get; set; } = string.Empty;

    public string? FromName { get; set; }

    public string FromAddress { get; set; } = string.Empty;

    public string? ReplyTo { get; set; }

    public string? Tag { get; set; }

    public DateTime? SendAt { get; set; }

    public int DeliveryCount { get; set; }

    /// <summary>How many deliveries are in each status. A status nobody is in is absent.</summary>
    public Dictionary<string, int> Deliveries { get; set; } = [];

    public DateTime CreatedAt { get; set; }

    public DateTime? SealedAt { get; set; }

    public DateTime? CompletedAt { get; set; }

    public DateTime? HeldAt { get; set; }

    public string? HeldBy { get; set; }

    public DateTime? CancelledAt { get; set; }

    public string? CancelledBy { get; set; }

    /// <summary>When the message bodies were removed to save space. Null while they are kept.</summary>
    public DateTime? SweptAt { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public string StatusCounts { get; set; } = "{}";
}

public sealed class OperatorDispatchPage
{
    public List<OperatorDispatch> Items { get; set; } = [];

    /// <summary>How many dispatches match, across every page.</summary>
    public int Total { get; set; }

    /// <summary>The 1-based page these are.</summary>
    public int Page { get; set; }

    public int PageSize { get; set; }
}

public sealed class OperatorDelivery
{
    public Guid DeliveryId { get; set; }

    public long Number { get; set; }

    public string Address { get; set; } = string.Empty;

    public string? Name { get; set; }

    public string Status { get; set; } = string.Empty;

    public int Attempts { get; set; }

    public string? Courier { get; set; }

    public string? CourierMessageId { get; set; }

    /// <summary>
    /// Why the message was sent or shredded, one of the codes of
    /// <see cref="Mail.DeliveryReason"/>. Null where every message is sent, before the message
    /// is handed over, and for a delivery made before Clip recorded it.
    /// </summary>
    public string? Reason { get; set; }

    /// <summary>What the reason turned on, where there is something to name.</summary>
    public string? ReasonDetail { get; set; }

    /// <summary>
    /// The cc and bcc addresses left out of the message that was sent, because the deployment's
    /// allow-list does not hold them.
    /// </summary>
    public string[] RemovedCopies { get; set; } = [];

    public string? Error { get; set; }

    public DateTime? SentAt { get; set; }

    public DateTime? SettledAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}

public sealed class OperatorDeliveryPage
{
    public List<OperatorDelivery> Items { get; set; } = [];

    /// <summary>How many of the dispatch's deliveries match, across every page.</summary>
    public int Total { get; set; }

    /// <summary>The 1-based page these are.</summary>
    public int Page { get; set; }

    public int PageSize { get; set; }
}

public sealed class OperatorEvent
{
    public string Type { get; set; } = string.Empty;

    public string? Severity { get; set; }

    public string? Recipient { get; set; }

    public string? Reason { get; set; }

    public string? Code { get; set; }

    public DateTime OccurredAt { get; set; }

    public DateTime ReceivedAt { get; set; }
}

/// <summary>
/// One event a courier reported, with the mail it is about when Clip sent that mail.
/// </summary>
public sealed class OperatorCourierEvent
{
    public Guid EventId { get; set; }

    public string Courier { get; set; } = string.Empty;

    public string Type { get; set; } = string.Empty;

    public string? Severity { get; set; }

    public string? Recipient { get; set; }

    public string? Reason { get; set; }

    public string? Code { get; set; }

    public string? CourierMessageId { get; set; }

    /// <summary>The courier's identifier for the account the event came from.</summary>
    public string? Account { get; set; }

    /// <summary>What this deployment calls that account. Null when it has given it no name.</summary>
    public string? AccountName { get; set; }

    /// <summary>The sending domain the event is about.</summary>
    public string? Domain { get; set; }

    /// <summary>
    /// Which of the sender's queues the message came from: the value of the variable this
    /// deployment names in <c>Clip:Couriers:Mailgun:QueueVariable</c>. Null when the sender
    /// attached none.
    /// </summary>
    public string? Queue { get; set; }

    /// <summary>
    /// The courier's name for what the message was sent with: the id of an API key or an SMTP
    /// login. Never a secret.
    /// </summary>
    public string? Credential { get; set; }

    public DateTime OccurredAt { get; set; }

    public DateTime ReceivedAt { get; set; }

    /// <summary>The delivery the event is about. Null when it matched none.</summary>
    public Guid? DeliveryId { get; set; }

    public Guid? DispatchId { get; set; }

    /// <summary>The dispatch's label, or its subject when it has no label.</summary>
    public string? DispatchLabel { get; set; }

    public string? ClientHandle { get; set; }

    public string? ClientName { get; set; }

    /// <summary>
    /// What the courier sent, as JSON text. Only one event read on its own carries it, and not
    /// after the sweep has removed it.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(
        Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Payload { get; set; }
}

public sealed class OperatorCourierEventPage
{
    public List<OperatorCourierEvent> Items { get; set; } = [];

    /// <summary>How many events match, across every page.</summary>
    public int Total { get; set; }

    /// <summary>When Clip received the oldest event that matches. Null when none does.</summary>
    public DateTime? OldestAt { get; set; }

    /// <summary>The 1-based page these are.</summary>
    public int Page { get; set; }

    public int PageSize { get; set; }
}

/// <summary>One recipient's message, as it was or will be sent.</summary>
public sealed class OperatorMessage
{
    public Guid DeliveryId { get; set; }

    public Guid DispatchId { get; set; }

    public string Status { get; set; } = string.Empty;

    public string? FromName { get; set; }

    public string FromAddress { get; set; } = string.Empty;

    public string? ReplyTo { get; set; }

    public string? ToName { get; set; }

    public string ToAddress { get; set; } = string.Empty;

    public string[] Cc { get; set; } = [];

    public string[] Bcc { get; set; } = [];

    public string? Subject { get; set; }

    public string? Html { get; set; }

    public string? Text { get; set; }

    /// <summary>
    /// When the bodies were removed to save space. With this set, <c>Html</c> and <c>Text</c>
    /// are null because they are gone, not because the message had none.
    /// </summary>
    public DateTime? SweptAt { get; set; }
}

/// <summary>How a deployment's senders name their queues, and the queue asked for.</summary>
/// <param name="Variable">The sender's variable that holds the queue's name. Null shows none.</param>
/// <param name="Separator">What divides the name into its two parts.</param>
/// <param name="First">Only mail whose queue's first part is this.</param>
/// <param name="Rest">Only mail whose queue's second part is this.</param>
public sealed record EventQueue(
    string? Variable, string Separator = "-", string? First = null, string? Rest = null)
{
    /// <summary>
    /// A queue's name in its two parts, by the rule the events' SQL follows: the first is what
    /// comes before the first separator, and the second is the rest. Null for no name.
    /// </summary>
    /// <remarks>
    /// Shredded mail is files, not rows, so it is split here. The two must agree, or one queue
    /// would be offered under different values on the two pages.
    /// </remarks>
    public EventQueueName? Split(string? name)
    {
        if (string.IsNullOrEmpty(name))
            return null;

        var separator = string.IsNullOrEmpty(Separator) ? "-" : Separator;
        var at = name.IndexOf(separator, StringComparison.Ordinal);

        if (at < 0)
            return new EventQueueName { First = name };

        var rest = name[(at + separator.Length)..];

        return new EventQueueName { First = name[..at], Rest = rest.Length == 0 ? null : rest };
    }

    /// <summary>Whether a queue's name is one asked for. Every name is, when none is asked for.</summary>
    public bool Matches(string? name)
    {
        var first = First?.Trim();
        var rest = Rest?.Trim();

        if (string.IsNullOrEmpty(first) && string.IsNullOrEmpty(rest))
            return true;

        return Split(name) is { } parts
            && (string.IsNullOrEmpty(first) || parts.First == first)
            && (string.IsNullOrEmpty(rest) || parts.Rest == rest);
    }
}

/// <summary>A queue's name in its two parts. The second is null for a name with only one.</summary>
public sealed class EventQueueName
{
    public string First { get; set; } = string.Empty;

    public string? Rest { get; set; }
}

public sealed class OperatorClient
{
    public string Handle { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public bool IsEnabled { get; set; }

    public string[] Domains { get; set; } = [];

    /// <summary>
    /// The domains among them whose mail not sent through Clip the client's managers see.
    /// </summary>
    public string[] OutsideMailDomains { get; set; } = [];

    /// <summary>Keys that have not been revoked.</summary>
    public int ActiveKeys { get; set; }

    public DateTime? LastUsedAt { get; set; }

    public int Dispatches { get; set; }
}

/// <summary>
/// The home page: what became of the mail submitted lately, and what is waiting right now.
/// </summary>
/// <remarks>
/// Two kinds of number. The window counts belong to the dispatches submitted in the last
/// <see cref="Days"/> days, whatever has happened to them since. The rest are true now, however
/// old the dispatch they belong to.
/// </remarks>
public sealed class OperatorDashboard
{
    /// <summary>The moment the counts were taken.</summary>
    public DateTime AsOf { get; set; }

    /// <summary>How many days back the window reaches.</summary>
    public int Days { get; set; }

    /// <summary>Dispatches submitted in the window.</summary>
    public int Dispatches { get; set; }

    /// <summary>The messages in those dispatches: one per recipient.</summary>
    public int Messages { get; set; }

    /// <summary>
    /// How many of those messages are in each status. A status nobody is in is absent.
    /// </summary>
    public Dictionary<string, int> Deliveries { get; set; } = [];

    /// <summary>Dispatches an operator or manager has paused, now.</summary>
    public int Held { get; set; }

    /// <summary>Dispatches a client opened and has not sealed, now. Nothing of them is sent.</summary>
    public int Open { get; set; }

    /// <summary>
    /// Messages of sealed, unpaused dispatches not yet handed to the courier, now. Messages
    /// scheduled for later count too.
    /// </summary>
    public int Waiting { get; set; }

    /// <summary>
    /// When the longest-waiting message that is already due became due, or null when nothing due
    /// is waiting. A healthy worker keeps this within seconds of now.
    /// </summary>
    public DateTime? OldestDueAt { get; set; }

    /// <summary>When a message was last handed to the courier, however long ago.</summary>
    public DateTime? LastSentAt { get; set; }

    /// <summary>The clients that submitted mail in the window, most recent first.</summary>
    public List<OperatorDashboardClient> Clients { get; set; } = [];
}

/// <summary>One client's share of the dashboard window.</summary>
public sealed class OperatorDashboardClient
{
    public string Handle { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public int Dispatches { get; set; }

    public int Messages { get; set; }

    /// <summary>How many of its messages are in each status. A status nobody is in is absent.</summary>
    public Dictionary<string, int> Deliveries { get; set; } = [];

    public DateTime LastSubmittedAt { get; set; }
}

public interface IOperatorReader
{
    /// <param name="state">Only dispatches in this state.</param>
    /// <param name="client">Only this client's, by its handle.</param>
    /// <param name="search">Text in the label, the subject or the dispatch id.</param>
    /// <param name="page">1-based. A page past the last one comes back empty, with the total.</param>
    /// <param name="pageSize">How many to a page.</param>
    /// <param name="within">
    /// The handles of the only clients to look in, for a manager. Null looks in all of them. The
    /// total is counted within them too.
    /// </param>
    /// <param name="ct">Cancels the read.</param>
    Task<OperatorDispatchPage> ListDispatchesAsync(
        string? state, string? client, string? search, int page, int pageSize,
        IReadOnlyList<string>? within = null, CancellationToken ct = default);

    /// <summary>The handle of the client a dispatch belongs to, or null when there is none.</summary>
    Task<string?> ClientOfDispatchAsync(Guid dispatchId, CancellationToken ct = default);

    /// <summary>The handle of the client a delivery belongs to, or null when there is none.</summary>
    Task<string?> ClientOfDeliveryAsync(Guid deliveryId, CancellationToken ct = default);

    /// <summary>Which of these deliveries belong to the clients named.</summary>
    Task<IReadOnlySet<Guid>> DeliveriesWithinAsync(
        IReadOnlyCollection<Guid> deliveryIds, IReadOnlyList<string> within, CancellationToken ct = default);

    Task<OperatorDispatch?> FindDispatchAsync(Guid dispatchId, CancellationToken ct = default);

    /// <summary>One page of a dispatch's deliveries, or null when there is no such dispatch.</summary>
    /// <param name="dispatchId">The dispatch.</param>
    /// <param name="status">Only deliveries in this status.</param>
    /// <param name="address">Text in the recipient's address.</param>
    /// <param name="page">1-based. A page past the last one comes back empty, with the total.</param>
    /// <param name="pageSize">How many to a page.</param>
    /// <param name="ct">Cancels the read.</param>
    Task<OperatorDeliveryPage?> ListDeliveriesAsync(
        Guid dispatchId, string? status, string? address, int page, int pageSize,
        CancellationToken ct = default);

    /// <summary>What the courier reported about one delivery, newest first.</summary>
    Task<IReadOnlyList<OperatorEvent>> ListEventsAsync(Guid deliveryId, CancellationToken ct = default);

    /// <summary>One page of what the couriers reported, newest first.</summary>
    /// <param name="type">Only events of this type.</param>
    /// <param name="client">Only events about this client's mail, by its handle.</param>
    /// <param name="account">Only events from this account, by the courier's identifier.</param>
    /// <param name="search">Text in the recipient, the courier's message id, the domain or the reason.</param>
    /// <param name="matched">True for events about mail Clip sent, false for the rest, null for both.</param>
    /// <param name="page">1-based. A page past the last one comes back empty, with the total.</param>
    /// <param name="pageSize">How many to a page.</param>
    /// <param name="within">
    /// The handles of the only clients whose events to list. An event that matched no delivery
    /// belongs to no client, so it is listed only when this is null.
    /// </param>
    /// <param name="ct">Cancels the read.</param>
    Task<OperatorCourierEventPage> ListCourierEventsAsync(
        string? type, string? client, string? account, string? search, bool? matched, int page,
        int pageSize, IReadOnlyList<string>? within = null, EventQueue? queue = null,
        CancellationToken ct = default);

    /// <summary>
    /// The queue names among the events a person may see, each as its two parts. Empty when the
    /// deployment names no queue variable.
    /// </summary>
    Task<IReadOnlyList<EventQueueName>> ListEventQueuesAsync(
        IReadOnlyList<string>? within, EventQueue queue, CancellationToken ct = default);

    /// <summary>The accounts the listed events came from, by the courier's identifier.</summary>
    /// <param name="within">The handles of the only clients whose events to read. Null reads all.</param>
    /// <param name="ct">Cancels the read.</param>
    Task<IReadOnlyList<string>> ListEventAccountsAsync(
        IReadOnlyList<string>? within = null, CancellationToken ct = default);

    /// <summary>One event with what the courier sent, or null when there is none to show.</summary>
    Task<OperatorCourierEvent?> FindCourierEventAsync(
        Guid eventId, IReadOnlyList<string>? within = null, EventQueue? queue = null,
        CancellationToken ct = default);

    /// <param name="within">The handles of the only clients to list. Null lists all.</param>
    /// <param name="ct">Cancels the read.</param>
    Task<IReadOnlyList<OperatorClient>> ListClientsAsync(
        IReadOnlyList<string>? within = null, CancellationToken ct = default);

    /// <summary>The message one delivery carries, or null when there is no such delivery.</summary>
    Task<OperatorMessage?> FindMessageAsync(Guid deliveryId, CancellationToken ct = default);

    /// <param name="days">How many days back the window reaches.</param>
    /// <param name="now">The moment the counts are taken at.</param>
    /// <param name="within">The handles of the only clients to count. Null counts all.</param>
    /// <param name="ct">Cancels the read.</param>
    Task<OperatorDashboard> ReadDashboardAsync(
        int days, DateTime now, IReadOnlyList<string>? within = null, CancellationToken ct = default);
}

public sealed class OperatorReader(NpgsqlDataSource dataSource) : IOperatorReader
{
    private const string DispatchColumns = """
        select
            d.dispatch_id              as DispatchId,
            c.client_handle            as ClientHandle,
            c.client_name              as ClientName,
            d.dispatch_label           as Label,
            d.dispatch_subject         as Subject,
            d.dispatch_state           as State,
            d.dispatch_domain          as Domain,
            d.dispatch_from_name       as FromName,
            d.dispatch_from_address    as FromAddress,
            d.dispatch_reply_to        as ReplyTo,
            d.dispatch_tag             as Tag,
            d.dispatch_send_at         as SendAt,
            d.dispatch_delivery_count  as DeliveryCount,
            d.dispatch_created_at      as CreatedAt,
            d.dispatch_sealed_at       as SealedAt,
            d.dispatch_completed_at    as CompletedAt,
            d.dispatch_held_at         as HeldAt,
            d.dispatch_held_by         as HeldBy,
            d.dispatch_cancelled_at    as CancelledAt,
            d.dispatch_cancelled_by    as CancelledBy,
            d.dispatch_swept_at        as SweptAt,
            (
                select coalesce(jsonb_object_agg(s.delivery_status, s.total), '{}')::text
                from (
                    select delivery_status, count(*) as total
                    from public.delivery
                    where dispatch_id = d.dispatch_id
                    group by delivery_status
                ) s
            )                          as StatusCounts
        from public.dispatch d
        join public.client c on c.client_id = d.client_id
        """;

    // The search reads the label, the subject and the dispatch id. A client names each dispatch
    // with its own id, so a person arriving from the calling app with its id finds the dispatch.
    private const string DispatchFilter = """

        where (@state::text is null or d.dispatch_state = @state)
          and (@client::text is null or c.client_handle = @client)
          and (@within::text[] is null or c.client_handle = any(@within))
          and (@search::text is null
               or d.dispatch_label ilike @search
               or d.dispatch_subject ilike @search
               or d.dispatch_id::text ilike @search)
        """;

    // Newest first, a numbered page at a time. The id breaks ties between dispatches created in
    // the same instant, so the order is total and no row falls between two pages.
    private const string ListDispatchesSql = DispatchColumns + DispatchFilter + """

        order by d.dispatch_created_at desc, d.dispatch_id desc
        limit @take offset @skip;
        """;

    // A query of its own rather than a window count on the page: a window count would make the
    // list work out every matching dispatch's delivery tally, not only the page's.
    private const string CountDispatchesSql = """
        select count(*)::int
        from public.dispatch d
        join public.client c on c.client_id = d.client_id
        """ + DispatchFilter + ";";

    private const string FindDispatchSql = DispatchColumns + """

        where d.dispatch_id = @dispatchId;
        """;

    // In the order the client submitted them, a numbered page at a time. The number is unique, so
    // the order is total and no row falls between two pages.
    private const string ListDeliveriesSql = """
        select
            delivery_id                  as DeliveryId,
            delivery_number              as Number,
            delivery_address             as Address,
            delivery_name                as Name,
            delivery_status              as Status,
            delivery_attempt_count       as Attempts,
            delivery_courier             as Courier,
            delivery_courier_message_id  as CourierMessageId,
            delivery_reason              as Reason,
            delivery_reason_detail       as ReasonDetail,
            delivery_removed_copies      as RemovedCopies,
            delivery_error               as Error,
            delivery_sent_at             as SentAt,
            delivery_settled_at          as SettledAt,
            delivery_updated_at          as UpdatedAt
        from public.delivery
        """ + DeliveryFilter + """

        order by delivery_number
        limit @take offset @skip;
        """;

    private const string DeliveryFilter = """

        where dispatch_id = @dispatchId
          and (@status::text is null or delivery_status = @status)
          and (@address::text is null or delivery_address ilike @address)
        """;

    private const string CountDeliveriesSql = """
        select count(*)::int
        from public.delivery
        """ + DeliveryFilter + ";";

    private const string ListEventsSql = """
        select
            delivery_event_type         as Type,
            delivery_event_severity     as Severity,
            delivery_event_recipient    as Recipient,
            delivery_event_reason       as Reason,
            delivery_event_code         as Code,
            delivery_event_occurred_at  as OccurredAt,
            delivery_event_received_at  as ReceivedAt
        from public.delivery_event
        where delivery_id = @deliveryId
        order by delivery_event_occurred_at desc, delivery_event_received_at desc
        limit 200;
        """;

    // A delivery carries its own wording only when it differs from the dispatch's.
    private const string FindMessageSql = """
        select
            v.delivery_id                                   as DeliveryId,
            d.dispatch_id                                   as DispatchId,
            v.delivery_status                               as Status,
            d.dispatch_from_name                            as FromName,
            d.dispatch_from_address                         as FromAddress,
            d.dispatch_reply_to                             as ReplyTo,
            v.delivery_name                                 as ToName,
            v.delivery_address                              as ToAddress,
            v.delivery_cc                                   as Cc,
            v.delivery_bcc                                  as Bcc,
            coalesce(v.delivery_subject, d.dispatch_subject) as Subject,
            coalesce(v.delivery_html, d.dispatch_html)       as Html,
            coalesce(v.delivery_text, d.dispatch_text)       as Text,
            d.dispatch_swept_at                             as SweptAt
        from public.delivery v
        join public.dispatch d on d.dispatch_id = v.dispatch_id
        where v.delivery_id = @deliveryId;
        """;

    private const string ListClientsSql = """
        select
            c.client_handle      as Handle,
            c.client_name        as Name,
            c.client_is_enabled  as IsEnabled,
            array(
                select client_domain_name from public.client_domain
                where client_id = c.client_id
                order by client_domain_name
            )                    as Domains,
            array(
                select client_domain_name from public.client_domain
                where client_id = c.client_id and client_domain_shows_outside_mail
                order by client_domain_name
            )                    as OutsideMailDomains,
            (
                select count(*)::int from public.client_key
                where client_id = c.client_id and client_key_revoked_at is null
            )                    as ActiveKeys,
            (
                select max(client_key_last_used_at) from public.client_key
                where client_id = c.client_id
            )                    as LastUsedAt,
            (
                select count(*)::int from public.dispatch
                where client_id = c.client_id
            )                    as Dispatches
        from public.client c
        where (@within::text[] is null or c.client_handle = any(@within))
        order by c.client_handle;
        """;

    private const string ClientOfDispatchSql = """
        select c.client_handle
        from public.dispatch d
        join public.client c on c.client_id = d.client_id
        where d.dispatch_id = @dispatchId;
        """;

    private const string DeliveriesWithinSql = """
        select v.delivery_id
        from public.delivery v
        join public.dispatch d on d.dispatch_id = v.dispatch_id
        join public.client c on c.client_id = d.client_id
        where v.delivery_id = any(@deliveryIds)
          and c.client_handle = any(@within);
        """;

    private const string ClientOfDeliverySql = """
        select c.client_handle
        from public.delivery v
        join public.dispatch d on d.dispatch_id = v.dispatch_id
        join public.client c on c.client_id = d.client_id
        where v.delivery_id = @deliveryId;
        """;

    // The clients the dashboard counts: every one for an operator, only their own for a manager.
    // Each dashboard statement starts from this list, so a manager's counts never include mail
    // that another client sent.
    private const string SeenClients = """
        with seen as (
            select client_id, client_handle, client_name
            from public.client
            where @within::text[] is null or client_handle = any(@within)
        )

        """;

    // Three statements, read in one snapshot. The first is true now, whatever the window. The
    // other two count the dispatches submitted in the window and their messages, by client.
    private const string DashboardSql = SeenClients + """
        select
            (
                select count(*)::int
                from public.dispatch d
                join seen c on c.client_id = d.client_id
                where d.dispatch_state = 'held'
            ) as Held,
            (
                select count(*)::int
                from public.dispatch d
                join seen c on c.client_id = d.client_id
                where d.dispatch_state = 'open'
            ) as Open,
            (
                select count(*)::int
                from public.delivery v
                join public.dispatch d on d.dispatch_id = v.dispatch_id
                join seen c on c.client_id = d.client_id
                where d.dispatch_state = 'ready'
                  and v.delivery_status in ('pending', 'sending')
            ) as Waiting,
            (
                select min(v.delivery_next_attempt_at)
                from public.delivery v
                join public.dispatch d on d.dispatch_id = v.dispatch_id
                join seen c on c.client_id = d.client_id
                where d.dispatch_state = 'ready'
                  and v.delivery_status = 'pending'
                  and v.delivery_next_attempt_at <= @now
            ) as OldestDueAt,
            (
                select max(v.delivery_sent_at)
                from public.delivery v
                join public.dispatch d on d.dispatch_id = v.dispatch_id
                join seen c on c.client_id = d.client_id
            ) as LastSentAt;

        """ + SeenClients + """
        select
            c.client_handle               as Handle,
            c.client_name                 as Name,
            count(*)::int                 as Dispatches,
            max(d.dispatch_created_at)    as LastSubmittedAt
        from public.dispatch d
        join seen c on c.client_id = d.client_id
        where d.dispatch_created_at >= @since
        group by c.client_handle, c.client_name
        order by max(d.dispatch_created_at) desc, c.client_handle;

        """ + SeenClients + """
        select
            c.client_handle      as Handle,
            v.delivery_status    as Status,
            count(*)::int        as Total
        from public.delivery v
        join public.dispatch d on d.dispatch_id = v.dispatch_id
        join seen c on c.client_id = d.client_id
        where d.dispatch_created_at >= @since
        group by c.client_handle, v.delivery_status;
        """;

    public async Task<OperatorDispatchPage> ListDispatchesAsync(
        string? state, string? client, string? search, int page, int pageSize,
        IReadOnlyList<string>? within = null, CancellationToken ct = default)
    {
        var filter = new
        {
            state = Blank(state),
            client = Blank(client),
            within = within?.ToArray(),
            search = Contains(search)
        };

        await using var connection = await dataSource.OpenConnectionAsync(ct);

        var total = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            CountDispatchesSql, filter, cancellationToken: ct));

        var rows = await connection.QueryAsync<OperatorDispatch>(new CommandDefinition(
            ListDispatchesSql,
            new
            {
                filter.state,
                filter.client,
                filter.within,
                filter.search,
                skip = (page - 1) * pageSize,
                take = pageSize
            },
            cancellationToken: ct));

        return new OperatorDispatchPage
        {
            Items = [.. rows.Select(Counted)],
            Total = total,
            Page = page,
            PageSize = pageSize
        };
    }

    public async Task<OperatorDispatch?> FindDispatchAsync(Guid dispatchId, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        var row = await connection.QuerySingleOrDefaultAsync<OperatorDispatch>(new CommandDefinition(
            FindDispatchSql, new { dispatchId }, cancellationToken: ct));

        return row is null ? null : Counted(row);
    }

    public async Task<OperatorDeliveryPage?> ListDeliveriesAsync(
        Guid dispatchId, string? status, string? address, int page, int pageSize,
        CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        var exists = await connection.ExecuteScalarAsync<bool>(new CommandDefinition(
            "select exists (select 1 from public.dispatch where dispatch_id = @dispatchId);",
            new { dispatchId }, cancellationToken: ct));

        if (!exists)
            return null;

        var filter = new { dispatchId, status = Blank(status), address = Contains(address) };

        var total = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            CountDeliveriesSql, filter, cancellationToken: ct));

        var rows = await connection.QueryAsync<OperatorDelivery>(new CommandDefinition(
            ListDeliveriesSql,
            new
            {
                filter.dispatchId,
                filter.status,
                filter.address,
                skip = (page - 1) * pageSize,
                take = pageSize
            },
            cancellationToken: ct));

        return new OperatorDeliveryPage
        {
            Items = [.. rows],
            Total = total,
            Page = page,
            PageSize = pageSize
        };
    }

    public async Task<IReadOnlyList<OperatorEvent>> ListEventsAsync(
        Guid deliveryId, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        return (await connection.QueryAsync<OperatorEvent>(new CommandDefinition(
            ListEventsSql, new { deliveryId }, cancellationToken: ct))).AsList();
    }

    private const string CourierEventColumns = """
        select
            e.delivery_event_id                  as EventId,
            e.delivery_event_courier             as Courier,
            e.delivery_event_type                as Type,
            e.delivery_event_severity            as Severity,
            e.delivery_event_recipient           as Recipient,
            e.delivery_event_reason              as Reason,
            e.delivery_event_code                as Code,
            e.delivery_event_courier_message_id  as CourierMessageId,
            e.delivery_event_account             as Account,
            e.delivery_event_domain              as Domain,
            nullif(e.delivery_event_variables ->> @queueVariable::text, '') as Queue,
            e.delivery_event_credential          as Credential,
            e.delivery_event_occurred_at         as OccurredAt,
            e.delivery_event_received_at         as ReceivedAt,
            e.delivery_id                        as DeliveryId,
            d.dispatch_id                        as DispatchId,
            coalesce(d.dispatch_label, d.dispatch_subject) as DispatchLabel,
            c.client_handle                      as ClientHandle,
            c.client_name                        as ClientName
        """;

    // An event that matched no delivery has no dispatch and no client, so the joins are outer
    // ones, and naming a client leaves those events out.
    private const string CourierEventSource = """

        from public.delivery_event e
        left join public.delivery v on v.delivery_id = e.delivery_id
        left join public.dispatch d on d.dispatch_id = v.dispatch_id
        left join public.client c on c.client_id = d.client_id
        """;

    // What a manager sees: events about their clients' own deliveries, and events that matched
    // no delivery on a domain an operator opened to one of their clients. An event that matched
    // another client's delivery stays that client's, whatever the domain.
    private const string CourierEventWithin = """
        (@within::text[] is null
         or c.client_handle = any(@within)
         or (e.delivery_id is null and exists (
                select 1
                from public.client_domain od
                join public.client oc on oc.client_id = od.client_id
                where od.client_domain_name = e.delivery_event_domain
                  and od.client_domain_shows_outside_mail
                  and oc.client_handle = any(@within))))
        """;

    // A queue's name in its two parts: what comes before the separator, and the rest. A name
    // with no separator in it is all first part.
    private const string QueueName = "(e.delivery_event_variables ->> @queueVariable::text)";

    private const string QueueFirst = "split_part(" + QueueName + ", @separator, 1)";

    private const string QueueRest =
        "substr(" + QueueName + ", length(" + QueueFirst + ") + length(@separator) + 1)";

    private const string CourierEventFilter = """

        where (@type::text is null or e.delivery_event_type = @type)
          and (@client::text is null or c.client_handle = @client)
          and
        """ + CourierEventWithin + """

          and (@account::text is null or e.delivery_event_account = @account)
          and (@matched::boolean is null or (e.delivery_id is not null) = @matched)
          and (@queueFirst::text is null or
        """ + " " + QueueFirst + """
         = @queueFirst)
          and (@queueRest::text is null or
        """ + " " + QueueRest + """
         = @queueRest)
          and (@search::text is null
               or e.delivery_event_recipient ilike @search
               or e.delivery_event_courier_message_id ilike @search
               or e.delivery_event_domain ilike @search
               or e.delivery_event_variables ->> @queueVariable::text ilike @search
               or e.delivery_event_credential ilike @search
               or e.delivery_event_reason ilike @search)
        """;

    // Newest first by when it happened, which is the order a person reads a message's story in.
    // The id breaks ties, so the order is total and no row falls between two pages.
    private const string ListCourierEventsSql = CourierEventColumns + CourierEventSource + CourierEventFilter + """

        order by e.delivery_event_occurred_at desc, e.delivery_event_id desc
        limit @take offset @skip;
        """;

    // The count and the oldest time come from the one pass, so the page can say how far back
    // the list goes at no cost beyond the count. The oldest is by when Clip received it, not
    // when the courier says it happened: a test from Mailgun's console is a sample event dated
    // 2018, and only Clip's own clock says how far back its record goes.
    private const string CountCourierEventsSql =
        "select count(*)::int as Total, min(e.delivery_event_received_at) as OldestAt" +
        CourierEventSource + CourierEventFilter + ";";

    private const string FindCourierEventSql = CourierEventColumns + """
        ,
            e.delivery_event_payload::text       as Payload
        """ + CourierEventSource + """

        where e.delivery_event_id = @eventId
          and
        """ + CourierEventWithin + ";";

    public async Task<OperatorCourierEventPage> ListCourierEventsAsync(
        string? type, string? client, string? account, string? search, bool? matched, int page,
        int pageSize, IReadOnlyList<string>? within = null, EventQueue? queue = null,
        CancellationToken ct = default)
    {
        var filter = new
        {
            queueVariable = Blank(queue?.Variable),
            separator = Separator(queue),
            queueFirst = Blank(queue?.First),
            queueRest = Blank(queue?.Rest),
            type = Blank(type)?.ToLowerInvariant(),
            client = Blank(client),
            account = Blank(account),
            within = within?.ToArray(),
            matched,
            search = Contains(search)
        };

        await using var connection = await dataSource.OpenConnectionAsync(ct);

        var counted = await connection.QuerySingleAsync<(int Total, DateTime? OldestAt)>(
            new CommandDefinition(CountCourierEventsSql, filter, cancellationToken: ct));

        var rows = await connection.QueryAsync<OperatorCourierEvent>(new CommandDefinition(
            ListCourierEventsSql,
            new
            {
                filter.queueVariable,
                filter.separator,
                filter.queueFirst,
                filter.queueRest,
                filter.type,
                filter.client,
                filter.account,
                filter.within,
                filter.matched,
                filter.search,
                skip = (page - 1) * pageSize,
                take = pageSize
            },
            cancellationToken: ct));

        return new OperatorCourierEventPage
        {
            Items = [.. rows],
            Total = counted.Total,
            OldestAt = counted.OldestAt,
            Page = page,
            PageSize = pageSize
        };
    }

    private const string ListEventAccountsSql = """
        select distinct e.delivery_event_account
        """ + CourierEventSource + """

        where e.delivery_event_account is not null
          and
        """ + CourierEventWithin + """

        order by 1;
        """;

    public async Task<IReadOnlyList<string>> ListEventAccountsAsync(
        IReadOnlyList<string>? within = null, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        return (await connection.QueryAsync<string>(new CommandDefinition(
            ListEventAccountsSql, new { within = within?.ToArray() }, cancellationToken: ct))).AsList();
    }

    public async Task<OperatorCourierEvent?> FindCourierEventAsync(
        Guid eventId, IReadOnlyList<string>? within = null, EventQueue? queue = null,
        CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        return await connection.QuerySingleOrDefaultAsync<OperatorCourierEvent>(new CommandDefinition(
            FindCourierEventSql,
            new { eventId, within = within?.ToArray(), queueVariable = Blank(queue?.Variable) },
            cancellationToken: ct));
    }

    private const string ListEventQueuesSql = """
        select distinct
        """ + " " + QueueFirst + " as First, nullif(" + QueueRest + """
        , '') as Rest
        """ + CourierEventSource + """

        where nullif(
        """ + QueueName + """
        , '') is not null
          and
        """ + CourierEventWithin + """

        order by 1, 2;
        """;

    public async Task<IReadOnlyList<EventQueueName>> ListEventQueuesAsync(
        IReadOnlyList<string>? within, EventQueue queue, CancellationToken ct = default)
    {
        if (Blank(queue.Variable) is not { } variable) return [];

        await using var connection = await dataSource.OpenConnectionAsync(ct);

        return (await connection.QueryAsync<EventQueueName>(new CommandDefinition(
            ListEventQueuesSql,
            new { within = within?.ToArray(), queueVariable = variable, separator = Separator(queue) },
            cancellationToken: ct))).AsList();
    }

    public async Task<IReadOnlyList<OperatorClient>> ListClientsAsync(
        IReadOnlyList<string>? within = null, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        return (await connection.QueryAsync<OperatorClient>(new CommandDefinition(
            ListClientsSql, new { within = within?.ToArray() }, cancellationToken: ct))).AsList();
    }

    public async Task<string?> ClientOfDispatchAsync(Guid dispatchId, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        return await connection.ExecuteScalarAsync<string?>(new CommandDefinition(
            ClientOfDispatchSql, new { dispatchId }, cancellationToken: ct));
    }

    public async Task<IReadOnlySet<Guid>> DeliveriesWithinAsync(
        IReadOnlyCollection<Guid> deliveryIds, IReadOnlyList<string> within, CancellationToken ct = default)
    {
        if (deliveryIds.Count == 0 || within.Count == 0)
            return new HashSet<Guid>();

        await using var connection = await dataSource.OpenConnectionAsync(ct);

        return (await connection.QueryAsync<Guid>(new CommandDefinition(
            DeliveriesWithinSql,
            new { deliveryIds = deliveryIds.ToArray(), within = within.ToArray() },
            cancellationToken: ct))).ToHashSet();
    }

    public async Task<string?> ClientOfDeliveryAsync(Guid deliveryId, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        return await connection.ExecuteScalarAsync<string?>(new CommandDefinition(
            ClientOfDeliverySql, new { deliveryId }, cancellationToken: ct));
    }

    public async Task<OperatorMessage?> FindMessageAsync(Guid deliveryId, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        return await connection.QuerySingleOrDefaultAsync<OperatorMessage>(new CommandDefinition(
            FindMessageSql, new { deliveryId }, cancellationToken: ct));
    }

    public async Task<OperatorDashboard> ReadDashboardAsync(
        int days, DateTime now, IReadOnlyList<string>? within = null, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        // One snapshot for all three statements. Without it, a dispatch submitted between the
        // second and the third would have messages counted for a client the second never listed.
        await using var transaction = await connection.BeginTransactionAsync(
            System.Data.IsolationLevel.RepeatableRead, ct);

        await using var grid = await connection.QueryMultipleAsync(new CommandDefinition(
            DashboardSql,
            new { within = within?.ToArray(), now, since = now.AddDays(-days) },
            transaction,
            cancellationToken: ct));

        var dashboard = await grid.ReadSingleAsync<OperatorDashboard>();
        var clients = (await grid.ReadAsync<OperatorDashboardClient>()).AsList();
        var statuses = await grid.ReadAsync<DashboardStatusRow>();

        var byHandle = clients.ToDictionary(x => x.Handle);

        foreach (var row in statuses)
        {
            var client = byHandle[row.Handle];

            client.Deliveries[row.Status] = row.Total;
            client.Messages += row.Total;

            dashboard.Deliveries[row.Status] =
                dashboard.Deliveries.GetValueOrDefault(row.Status) + row.Total;
            dashboard.Messages += row.Total;
        }

        dashboard.AsOf = now;
        dashboard.Days = days;
        dashboard.Dispatches = clients.Sum(x => x.Dispatches);
        dashboard.Clients = clients;

        return dashboard;
    }

    private sealed class DashboardStatusRow
    {
        public string Handle { get; set; } = string.Empty;

        public string Status { get; set; } = string.Empty;

        public int Total { get; set; }
    }

    private static OperatorDispatch Counted(OperatorDispatch row)
    {
        row.Deliveries = JsonSerializer.Deserialize<Dictionary<string, int>>(row.StatusCounts) ?? [];
        return row;
    }

    private static string Separator(EventQueue? queue) =>
        string.IsNullOrEmpty(queue?.Separator) ? "-" : queue.Separator;

    private static string? Blank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    // The wildcard characters a person types are matched as themselves.
    private static string? Contains(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var escaped = value.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
        return $"%{escaped}%";
    }
}
