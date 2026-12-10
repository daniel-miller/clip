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
    /// True when the message reached a recipient who is not on the deployment's allow-list,
    /// because <c>Clip:Couriers:AlwaysDeliver</c> names its client and tag.
    /// </summary>
    public bool PastAllowList { get; set; }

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

public sealed class OperatorClient
{
    public string Handle { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public bool IsEnabled { get; set; }

    public string[] Domains { get; set; } = [];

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
            delivery_past_allow_list     as PastAllowList,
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
            event_type         as Type,
            event_severity     as Severity,
            event_recipient    as Recipient,
            event_reason       as Reason,
            event_code         as Code,
            event_occurred_at  as OccurredAt,
            event_received_at  as ReceivedAt
        from public.delivery_event
        where delivery_id = @deliveryId
        order by event_occurred_at desc, event_received_at desc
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
