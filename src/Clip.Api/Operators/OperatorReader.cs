using System.Text.Json;

using Dapper;

using Npgsql;

namespace Clip.Api.Operators;

// What an operator sees. Unlike an app's view, these are not limited to one app, and
// they name the app each mailout belongs to.

public sealed class OperatorMailout
{
    public Guid MailoutId { get; set; }

    public string AppHandle { get; set; } = string.Empty;

    public string AppName { get; set; } = string.Empty;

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

public sealed class OperatorMailoutPage
{
    public List<OperatorMailout> Items { get; set; } = [];

    /// <summary>How many mailouts match, across every page.</summary>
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

    /// <summary>How many of the mailout's deliveries match, across every page.</summary>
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

    public Guid? MailoutId { get; set; }

    /// <summary>The mailout's label, or its subject when it has no label.</summary>
    public string? MailoutLabel { get; set; }

    public string? AppHandle { get; set; }

    public string? AppName { get; set; }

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

    public Guid MailoutId { get; set; }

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

public sealed class OperatorApp
{
    public string Handle { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public bool IsEnabled { get; set; }

    public string[] Domains { get; set; } = [];

    /// <summary>Keys that have not been revoked.</summary>
    public int ActiveKeys { get; set; }

    public DateTime? LastUsedAt { get; set; }

    public int Mailouts { get; set; }
}

/// <summary>
/// The home page: what became of the mail submitted lately, and what is waiting right now.
/// </summary>
/// <remarks>
/// Two kinds of number. The window counts belong to the mailouts submitted in the last
/// <see cref="Days"/> days, whatever has happened to them since. The rest are true now, however
/// old the mailout they belong to.
/// </remarks>
public sealed class OperatorDashboard
{
    /// <summary>The moment the counts were taken.</summary>
    public DateTime AsOf { get; set; }

    /// <summary>How many days back the window reaches.</summary>
    public int Days { get; set; }

    /// <summary>Mailouts submitted in the window.</summary>
    public int Mailouts { get; set; }

    /// <summary>The messages in those mailouts: one per recipient.</summary>
    public int Messages { get; set; }

    /// <summary>
    /// How many of those messages are in each status. A status nobody is in is absent.
    /// </summary>
    public Dictionary<string, int> Deliveries { get; set; } = [];

    /// <summary>Mailouts an operator has paused, now.</summary>
    public int Held { get; set; }

    /// <summary>Mailouts an app opened and has not sealed, now. Nothing of them is sent.</summary>
    public int Open { get; set; }

    /// <summary>
    /// Messages of sealed, unpaused mailouts not yet handed to the courier, now. Messages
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

    /// <summary>The apps that submitted mail in the window, most recent first.</summary>
    public List<OperatorDashboardApp> Apps { get; set; } = [];
}

/// <summary>One app's share of the dashboard window.</summary>
public sealed class OperatorDashboardApp
{
    public string Handle { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public int Mailouts { get; set; }

    public int Messages { get; set; }

    /// <summary>How many of its messages are in each status. A status nobody is in is absent.</summary>
    public Dictionary<string, int> Deliveries { get; set; } = [];

    public DateTime LastSubmittedAt { get; set; }
}

/// <summary>Whose mail a delivery is, and the mailout it belongs to.</summary>
public sealed class DeliverySource
{
    public Guid DeliveryId { get; set; }

    public Guid MailoutId { get; set; }

    /// <summary>The app's handle as it is now.</summary>
    public string App { get; set; } = string.Empty;
}

public interface IOperatorReader
{
    /// <param name="state">Only mailouts in this state.</param>
    /// <param name="app">Only this app's, by its handle.</param>
    /// <param name="search">Text in the label, the subject or the mailout id.</param>
    /// <param name="page">1-based. A page past the last one comes back empty, with the total.</param>
    /// <param name="pageSize">How many to a page.</param>
    /// <param name="ct">Cancels the read.</param>
    Task<OperatorMailoutPage> ListMailoutsAsync(
        string? state, string? app, string? search, int page, int pageSize,
        CancellationToken ct = default);

    Task<OperatorMailout?> FindMailoutAsync(Guid mailoutId, CancellationToken ct = default);

    /// <summary>One page of a mailout's deliveries, or null when there is no such mailout.</summary>
    /// <param name="mailoutId">The mailout.</param>
    /// <param name="status">Only deliveries in this status.</param>
    /// <param name="address">Text in the recipient's address.</param>
    /// <param name="page">1-based. A page past the last one comes back empty, with the total.</param>
    /// <param name="pageSize">How many to a page.</param>
    /// <param name="ct">Cancels the read.</param>
    Task<OperatorDeliveryPage?> ListDeliveriesAsync(
        Guid mailoutId, string? status, string? address, int page, int pageSize,
        CancellationToken ct = default);

    /// <summary>What the courier reported about one delivery, newest first.</summary>
    Task<IReadOnlyList<OperatorEvent>> ListEventsAsync(Guid deliveryId, CancellationToken ct = default);

    /// <summary>One page of what the couriers reported, newest first.</summary>
    /// <param name="type">Only events of this type.</param>
    /// <param name="app">Only events about this app's mail, by its handle.</param>
    /// <param name="search">Text in the recipient, the courier's message id, the domain or the reason.</param>
    /// <param name="matched">True for events about mail Clip sent, false for the rest, null for both.</param>
    /// <param name="page">1-based. A page past the last one comes back empty, with the total.</param>
    /// <param name="pageSize">How many to a page.</param>
    /// <param name="ct">Cancels the read.</param>
    Task<OperatorCourierEventPage> ListCourierEventsAsync(
        string? type, string? app, string? search, bool? matched, int page,
        int pageSize, EventQueue? queue = null,
        CancellationToken ct = default);

    /// <summary>
    /// The queue names among the events, each as its two parts. Empty when the
    /// deployment names no queue variable.
    /// </summary>
    Task<IReadOnlyList<EventQueueName>> ListEventQueuesAsync(
        EventQueue queue, CancellationToken ct = default);

    /// <summary>One event with what the courier sent, or null when there is none to show.</summary>
    Task<OperatorCourierEvent?> FindCourierEventAsync(
        Guid eventId, EventQueue? queue = null,
        CancellationToken ct = default);

    /// <summary>Every app, by handle.</summary>
    Task<IReadOnlyList<OperatorApp>> ListAppsAsync(CancellationToken ct = default);

    /// <summary>The message one delivery carries, or null when there is no such delivery.</summary>
    Task<OperatorMessage?> FindMessageAsync(Guid deliveryId, CancellationToken ct = default);

    /// <summary>The app and mailout of each delivery Clip still has a record of.</summary>
    Task<IReadOnlyList<DeliverySource>> FindSourcesAsync(
        IReadOnlyCollection<Guid> deliveryIds, CancellationToken ct = default);

    /// <param name="days">How many days back the window reaches.</param>
    /// <param name="now">The moment the counts are taken at.</param>
    /// <param name="ct">Cancels the read.</param>
    Task<OperatorDashboard> ReadDashboardAsync(
        int days, DateTime now, CancellationToken ct = default);
}

public sealed class OperatorReader(NpgsqlDataSource dataSource) : IOperatorReader
{
    private const string MailoutColumns = """
        select
            m.mailout_id              as MailoutId,
            a.app_handle            as AppHandle,
            a.app_name              as AppName,
            m.mailout_label           as Label,
            m.mailout_subject         as Subject,
            m.mailout_state           as State,
            m.mailout_domain          as Domain,
            m.mailout_from_name       as FromName,
            m.mailout_from_address    as FromAddress,
            m.mailout_reply_to        as ReplyTo,
            m.mailout_tag             as Tag,
            m.mailout_send_at         as SendAt,
            m.mailout_delivery_count  as DeliveryCount,
            m.mailout_created_at      as CreatedAt,
            m.mailout_sealed_at       as SealedAt,
            m.mailout_completed_at    as CompletedAt,
            m.mailout_held_at         as HeldAt,
            m.mailout_held_by         as HeldBy,
            m.mailout_cancelled_at    as CancelledAt,
            m.mailout_cancelled_by    as CancelledBy,
            m.mailout_swept_at        as SweptAt,
            (
                select coalesce(jsonb_object_agg(s.delivery_status, s.total), '{}')::text
                from (
                    select delivery_status, count(*) as total
                    from public.delivery
                    where mailout_id = m.mailout_id
                    group by delivery_status
                ) s
            )                          as StatusCounts
        from public.mailout m
        join public.app a on a.app_id = m.app_id
        """;

    // The search reads the label, the subject and the mailout id. An app names each mailout
    // with its own id, so a person arriving from the calling app with its id finds the mailout.
    private const string MailoutFilter = """

        where (@state::text is null or m.mailout_state = @state)
          and (@app::text is null or a.app_handle = @app)
          and (@search::text is null
               or m.mailout_label ilike @search
               or m.mailout_subject ilike @search
               or m.mailout_id::text ilike @search)
        """;

    // Newest first, a numbered page at a time. The id breaks ties between mailouts created in
    // the same instant, so the order is total and no row falls between two pages.
    private const string ListMailoutsSql = MailoutColumns + MailoutFilter + """

        order by m.mailout_created_at desc, m.mailout_id desc
        limit @take offset @skip;
        """;

    // A query of its own rather than a window count on the page: a window count would make the
    // list work out every matching mailout's delivery tally, not only the page's.
    private const string CountMailoutsSql = """
        select count(*)::int
        from public.mailout m
        join public.app a on a.app_id = m.app_id
        """ + MailoutFilter + ";";

    private const string FindMailoutSql = MailoutColumns + """

        where m.mailout_id = @mailoutId;
        """;

    // In the order the app submitted them, a numbered page at a time. The number is unique, so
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

        where mailout_id = @mailoutId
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

    // A delivery carries its own wording only when it differs from the mailout's.
    private const string FindSourcesSql = """
        select
            v.delivery_id   as DeliveryId,
            v.mailout_id   as MailoutId,
            a.app_handle as App
        from public.delivery v
        join public.mailout m on m.mailout_id = v.mailout_id
        join public.app a on a.app_id = m.app_id
        where v.delivery_id = any(@deliveryIds);
        """;

    private const string FindMessageSql = """
        select
            v.delivery_id                                   as DeliveryId,
            m.mailout_id                                   as MailoutId,
            v.delivery_status                               as Status,
            m.mailout_from_name                            as FromName,
            m.mailout_from_address                         as FromAddress,
            m.mailout_reply_to                             as ReplyTo,
            v.delivery_name                                 as ToName,
            v.delivery_address                              as ToAddress,
            v.delivery_cc                                   as Cc,
            v.delivery_bcc                                  as Bcc,
            coalesce(v.delivery_subject, m.mailout_subject) as Subject,
            coalesce(v.delivery_html, m.mailout_html)       as Html,
            coalesce(v.delivery_text, m.mailout_text)       as Text,
            m.mailout_swept_at                             as SweptAt
        from public.delivery v
        join public.mailout m on m.mailout_id = v.mailout_id
        where v.delivery_id = @deliveryId;
        """;

    private const string ListAppsSql = """
        select
            a.app_handle      as Handle,
            a.app_name        as Name,
            a.app_is_enabled  as IsEnabled,
            array(
                select app_domain_name from public.app_domain
                where app_id = a.app_id
                order by app_domain_name
            )                    as Domains,
            (
                select count(*)::int from public.app_key
                where app_id = a.app_id and app_key_revoked_at is null
            )                    as ActiveKeys,
            (
                select max(app_key_last_used_at) from public.app_key
                where app_id = a.app_id
            )                    as LastUsedAt,
            (
                select count(*)::int from public.mailout
                where app_id = a.app_id
            )                    as Mailouts
        from public.app a
        order by a.app_handle;
        """;

    // Three statements, read in one snapshot. The first is true now, whatever the window. The
    // other two count the mailouts submitted in the window and their messages, by app.
    private const string DashboardSql = """
        select
            (
                select count(*)::int
                from public.mailout m
                where m.mailout_state = 'held'
            ) as Held,
            (
                select count(*)::int
                from public.mailout m
                where m.mailout_state = 'open'
            ) as Open,
            (
                select count(*)::int
                from public.delivery v
                join public.mailout m on m.mailout_id = v.mailout_id
                where m.mailout_state = 'ready'
                  and v.delivery_status in ('pending', 'sending')
            ) as Waiting,
            (
                select min(v.delivery_next_attempt_at)
                from public.delivery v
                join public.mailout m on m.mailout_id = v.mailout_id
                where m.mailout_state = 'ready'
                  and v.delivery_status = 'pending'
                  and v.delivery_next_attempt_at <= @now
            ) as OldestDueAt,
            (
                select max(v.delivery_sent_at)
                from public.delivery v
                join public.mailout m on m.mailout_id = v.mailout_id
            ) as LastSentAt;

        select
            a.app_handle               as Handle,
            a.app_name                 as Name,
            count(*)::int                 as Mailouts,
            max(m.mailout_created_at)    as LastSubmittedAt
        from public.mailout m
        join public.app a on a.app_id = m.app_id
        where m.mailout_created_at >= @since
        group by a.app_handle, a.app_name
        order by max(m.mailout_created_at) desc, a.app_handle;

        select
            a.app_handle      as Handle,
            v.delivery_status    as Status,
            count(*)::int        as Total
        from public.delivery v
        join public.mailout m on m.mailout_id = v.mailout_id
        join public.app a on a.app_id = m.app_id
        where m.mailout_created_at >= @since
        group by a.app_handle, v.delivery_status;
        """;

    public async Task<OperatorMailoutPage> ListMailoutsAsync(
        string? state, string? app, string? search, int page, int pageSize,
        CancellationToken ct = default)
    {
        var filter = new
        {
            state = Blank(state),
            app = Blank(app),
            search = Contains(search)
        };

        await using var connection = await dataSource.OpenConnectionAsync(ct);

        var total = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            CountMailoutsSql, filter, cancellationToken: ct));

        var rows = await connection.QueryAsync<OperatorMailout>(new CommandDefinition(
            ListMailoutsSql,
            new
            {
                filter.state,
                filter.app,
                filter.search,
                skip = (page - 1) * pageSize,
                take = pageSize
            },
            cancellationToken: ct));

        return new OperatorMailoutPage
        {
            Items = [.. rows.Select(Counted)],
            Total = total,
            Page = page,
            PageSize = pageSize
        };
    }

    public async Task<OperatorMailout?> FindMailoutAsync(Guid mailoutId, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        var row = await connection.QuerySingleOrDefaultAsync<OperatorMailout>(new CommandDefinition(
            FindMailoutSql, new { mailoutId }, cancellationToken: ct));

        return row is null ? null : Counted(row);
    }

    public async Task<OperatorDeliveryPage?> ListDeliveriesAsync(
        Guid mailoutId, string? status, string? address, int page, int pageSize,
        CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        var exists = await connection.ExecuteScalarAsync<bool>(new CommandDefinition(
            "select exists (select 1 from public.mailout where mailout_id = @mailoutId);",
            new { mailoutId }, cancellationToken: ct));

        if (!exists)
            return null;

        var filter = new { mailoutId, status = Blank(status), address = Contains(address) };

        var total = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            CountDeliveriesSql, filter, cancellationToken: ct));

        var rows = await connection.QueryAsync<OperatorDelivery>(new CommandDefinition(
            ListDeliveriesSql,
            new
            {
                filter.mailoutId,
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
            e.delivery_event_domain              as Domain,
            nullif(e.delivery_event_variables ->> @queueVariable::text, '') as Queue,
            e.delivery_event_credential          as Credential,
            e.delivery_event_occurred_at         as OccurredAt,
            e.delivery_event_received_at         as ReceivedAt,
            e.delivery_id                        as DeliveryId,
            m.mailout_id                        as MailoutId,
            coalesce(m.mailout_label, m.mailout_subject) as MailoutLabel,
            a.app_handle                      as AppHandle,
            a.app_name                        as AppName
        """;

    // An event that matched no delivery has no mailout and no app, so the joins are outer
    // ones, and naming an app leaves those events out.
    private const string CourierEventSource = """

        from public.delivery_event e
        left join public.delivery v on v.delivery_id = e.delivery_id
        left join public.mailout m on m.mailout_id = v.mailout_id
        left join public.app a on a.app_id = m.app_id
        """;

    // A queue's name in its two parts: what comes before the separator, and the rest. A name
    // with no separator in it is all first part.
    private const string QueueName = "(e.delivery_event_variables ->> @queueVariable::text)";

    private const string QueueFirst = "split_part(" + QueueName + ", @separator, 1)";

    private const string QueueRest =
        "substr(" + QueueName + ", length(" + QueueFirst + ") + length(@separator) + 1)";

    private const string CourierEventFilter = """

        where (@type::text is null or e.delivery_event_type = @type)
          and (@app::text is null or a.app_handle = @app)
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

        where e.delivery_event_id = @eventId;
        """;

    public async Task<OperatorCourierEventPage> ListCourierEventsAsync(
        string? type, string? app, string? search, bool? matched, int page,
        int pageSize, EventQueue? queue = null,
        CancellationToken ct = default)
    {
        var filter = new
        {
            queueVariable = Blank(queue?.Variable),
            separator = Separator(queue),
            queueFirst = Blank(queue?.First),
            queueRest = Blank(queue?.Rest),
            type = Blank(type)?.ToLowerInvariant(),
            app = Blank(app),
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
                filter.app,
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

    public async Task<OperatorCourierEvent?> FindCourierEventAsync(
        Guid eventId, EventQueue? queue = null,
        CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        return await connection.QuerySingleOrDefaultAsync<OperatorCourierEvent>(new CommandDefinition(
            FindCourierEventSql,
            new { eventId, queueVariable = Blank(queue?.Variable) },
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
        order by 1, 2;
        """;

    public async Task<IReadOnlyList<EventQueueName>> ListEventQueuesAsync(
        EventQueue queue, CancellationToken ct = default)
    {
        if (Blank(queue.Variable) is not { } variable) return [];

        await using var connection = await dataSource.OpenConnectionAsync(ct);

        return (await connection.QueryAsync<EventQueueName>(new CommandDefinition(
            ListEventQueuesSql,
            new { queueVariable = variable, separator = Separator(queue) },
            cancellationToken: ct))).AsList();
    }

    public async Task<IReadOnlyList<OperatorApp>> ListAppsAsync(CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        return (await connection.QueryAsync<OperatorApp>(new CommandDefinition(
            ListAppsSql, cancellationToken: ct))).AsList();
    }

    public async Task<OperatorMessage?> FindMessageAsync(Guid deliveryId, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        return await connection.QuerySingleOrDefaultAsync<OperatorMessage>(new CommandDefinition(
            FindMessageSql, new { deliveryId }, cancellationToken: ct));
    }

    public async Task<IReadOnlyList<DeliverySource>> FindSourcesAsync(
        IReadOnlyCollection<Guid> deliveryIds, CancellationToken ct = default)
    {
        if (deliveryIds.Count == 0)
            return [];

        await using var connection = await dataSource.OpenConnectionAsync(ct);

        return (await connection.QueryAsync<DeliverySource>(new CommandDefinition(
            FindSourcesSql, new { deliveryIds = deliveryIds.ToArray() }, cancellationToken: ct))).AsList();
    }

    public async Task<OperatorDashboard> ReadDashboardAsync(
        int days, DateTime now, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        // One snapshot for all three statements. Without it, a mailout submitted between the
        // second and the third would have messages counted for an app the second never listed.
        await using var transaction = await connection.BeginTransactionAsync(
            System.Data.IsolationLevel.RepeatableRead, ct);

        await using var grid = await connection.QueryMultipleAsync(new CommandDefinition(
            DashboardSql,
            new { now, since = now.AddDays(-days) },
            transaction,
            cancellationToken: ct));

        var dashboard = await grid.ReadSingleAsync<OperatorDashboard>();
        var apps = (await grid.ReadAsync<OperatorDashboardApp>()).AsList();
        var statuses = await grid.ReadAsync<DashboardStatusRow>();

        var byHandle = apps.ToDictionary(x => x.Handle);

        foreach (var row in statuses)
        {
            var app = byHandle[row.Handle];

            app.Deliveries[row.Status] = row.Total;
            app.Messages += row.Total;

            dashboard.Deliveries[row.Status] =
                dashboard.Deliveries.GetValueOrDefault(row.Status) + row.Total;
            dashboard.Messages += row.Total;
        }

        dashboard.AsOf = now;
        dashboard.Days = days;
        dashboard.Mailouts = apps.Sum(x => x.Mailouts);
        dashboard.Apps = apps;

        return dashboard;
    }

    private sealed class DashboardStatusRow
    {
        public string Handle { get; set; } = string.Empty;

        public string Status { get; set; } = string.Empty;

        public int Total { get; set; }
    }

    private static OperatorMailout Counted(OperatorMailout row)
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
