using System.Net;
using System.Net.Http.Json;

using Clip.Api.Clients;
using Clip.Api.Delivering;
using Clip.Api.Dispatches;
using Clip.Api.Mail;
using Clip.Api.Operators;
using Clip.Cli.Clients;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Clip.Api.Tests;

/// <summary>
/// What being on the list of operators opens, across two clients, and what being off it does
/// not: the real endpoints and reader against a real database, with the broker stood in for.
/// Each test is a no-op on a machine without Postgres.
/// </summary>
/// <remarks>Ana and Ben are both operators. The stranger signs in and is on no list.</remarks>
public sealed class OperatorAccessTests : IClassFixture<ClipApiFactory>, IClassFixture<DispatchDatabase>
{
    private const string LearningPrefix = "9f8e7d6c5b4a";

    private static readonly string LearningKey = $"clip_local_{LearningPrefix}_{TestClients.Secret}";

    private readonly DispatchDatabase _database;
    private readonly OperatorSettings _operators = OperatorSessionTests.OneCompany();
    private readonly CourierSettings _couriers = new();
    private readonly WebApplicationFactory<Program>? _app;

    public OperatorAccessTests(ClipApiFactory factory, DispatchDatabase database)
    {
        _database = database;
        if (database.DataSource is null) return;

        var mailer = TestClients.Mailer();
        mailer.ClientId = database.MailerId;

        var learning = TestClients.Mailer();
        learning.ClientId = database.LearningId;
        learning.Prefix = LearningPrefix;
        learning.ClientHandle = "learning";
        learning.ClientName = "Learning";

        _app = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IClientKeyStore>(new FakeClientKeyStore(mailer, learning));
            services.AddSingleton(database.DataSource);
            services.AddSingleton<TimeProvider>(new TestClock());
            services.AddSingleton<ICourierSource>(new FakeCourier());
            services.AddSingleton(new WorkerSettings { BatchSize = 10, Concurrency = 2, ImmediateMax = 0 });
            services.AddSingleton(_operators);
            services.AddSingleton(_couriers);
            services.AddSingleton<ITicketRedeemer>(new FakeTicketRedeemer());
        }));
    }

    private bool NoDatabase => _database.DataSource is null;

    // ── On the list, or not ──────────────────────────────────────────────────

    [Fact]
    public async Task Everyone_on_the_list_sees_every_clients_mail_and_the_setup()
    {
        if (NoDatabase) return;
        var mailer = await Submit(TestClients.Key, "listed", "Mailer mailout");
        var learning = await Submit(LearningKey, "listed", "Learning notice");

        foreach (var ticket in new[] { "ticket-ana", "ticket-ben" })
        {
            var browser = await SignedIn(ticket);

            var session = (await browser.GetFromJsonAsync<SessionResponse>("auth/session"))!;
            Assert.True(session.IsOperator);
            Assert.Equal("acme", session.Company);

            var page = (await browser.GetFromJsonAsync<OperatorDispatchPage>("operator/dispatches?pageSize=200"))!;
            Assert.Contains(page.Items, x => x.DispatchId == mailer.DispatchId);
            Assert.Contains(page.Items, x => x.DispatchId == learning.DispatchId);

            var only = (await browser.GetFromJsonAsync<OperatorDispatchPage>(
                "operator/dispatches?client=learning&pageSize=200"))!;
            Assert.Contains(only.Items, x => x.DispatchId == learning.DispatchId);
            Assert.All(only.Items, x => Assert.Equal("learning", x.ClientHandle));

            var dashboard = (await browser.GetFromJsonAsync<OperatorDashboard>("operator/dashboard"))!;
            Assert.Contains(dashboard.Clients, x => x.Handle == "mailer");
            Assert.Contains(dashboard.Clients, x => x.Handle == "learning");
            Assert.Equal(dashboard.Clients.Sum(x => x.Dispatches), dashboard.Dispatches);
            Assert.Equal(dashboard.Clients.Sum(x => x.Messages), dashboard.Messages);

            var clients = (await browser.GetFromJsonAsync<List<OperatorClient>>("operator/clients"))!;
            Assert.Contains(clients, x => x.Handle == "mailer");
            Assert.Contains(clients, x => x.Handle == "learning");

            foreach (var path in Pages(mailer.DispatchId, await FirstDelivery(mailer.DispatchId)))
                Assert.Equal((path, HttpStatusCode.OK), (path, (await browser.GetAsync(path)).StatusCode));
        }
    }

    [Fact]
    public async Task Someone_who_is_not_on_the_list_reads_and_changes_nothing()
    {
        if (NoDatabase) return;
        var dispatch = await Submit(TestClients.Key, "hidden", "Mailer mailout");
        var delivery = await FirstDelivery(dispatch.DispatchId);
        var stranger = await SignedIn("ticket-stranger");

        // Told who they are, and that they have no access.
        var session = (await stranger.GetFromJsonAsync<SessionResponse>("auth/session"))!;
        Assert.Equal("stranger@example.org", session.Email);
        Assert.False(session.IsOperator);

        foreach (var path in Pages(dispatch.DispatchId, delivery))
            Assert.Equal((path, HttpStatusCode.Forbidden), (path, (await stranger.GetAsync(path)).StatusCode));

        string[] actions =
        [
            .. new[] { "hold", "release", "cancel", "retry" }.Select(x => $"operator/dispatches/{dispatch.DispatchId}/{x}"),
            .. new[] { "cancel", "retry" }.Select(x => $"operator/deliveries/{delivery}/{x}")
        ];

        foreach (var path in actions)
            Assert.Equal((path, HttpStatusCode.Forbidden), (path, (await Act(stranger, path)).StatusCode));

        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await Put(stranger, "operator/clients/learning", new { name = "Mine", domains = Array.Empty<string>() })).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await Put(stranger, "operator/clients/learning/always-deliver", new { tags = new[] { "any" } })).StatusCode);

        // And nothing was changed by the asking.
        var ana = await SignedIn("ticket-ana");
        var still = (await ana.GetFromJsonAsync<OperatorDispatch>($"operator/dispatches/{dispatch.DispatchId}"))!;
        Assert.Equal(DispatchState.Ready, still.State);
        Assert.Equal(new Dictionary<string, int> { ["pending"] = 2 }, still.Deliveries);
        Assert.Equal("Learning", (await Client(ana, "learning")).Name);
    }

    [Fact]
    public async Task A_session_another_company_vouched_for_opens_nothing()
    {
        if (NoDatabase) return;

        // Correctly signed, for an address on the list, by a company this deployment has not got.
        var browser = _app!.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var token = OperatorSession.Create(
            "globex", "ana@example.org", new TestClock().GetUtcNow().AddHours(3), _operators.SessionSecret);
        browser.DefaultRequestHeaders.Add("Cookie", $"{OperatorSession.CookieName}={token}");

        var session = (await browser.GetFromJsonAsync<SessionResponse>("auth/session"))!;
        Assert.Equal("ana@example.org", session.Email);
        Assert.False(session.IsOperator);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync("operator/dispatches")).StatusCode);
    }

    [Fact]
    public async Task A_workstations_own_sign_in_is_an_operator()
    {
        if (NoDatabase) return;
        _operators.DevOperator = "dev@localhost";

        var dev = Browser();
        Assert.Equal(HttpStatusCode.Redirect, (await dev.GetAsync("auth/sign-in")).StatusCode);

        var session = (await dev.GetFromJsonAsync<SessionResponse>("auth/session"))!;
        Assert.Equal("dev@localhost", session.Email);
        Assert.Empty(session.Company);
        Assert.True(session.IsOperator);
        Assert.Equal(HttpStatusCode.OK, (await dev.GetAsync("operator/clients")).StatusCode);
    }

    [Fact]
    public async Task Without_a_broker_nobody_signs_in()
    {
        if (NoDatabase) return;
        _operators.Broker = new BrokerSettings();

        Assert.Equal(HttpStatusCode.NotFound, (await Browser().GetAsync("auth/sign-in")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Browser().GetAsync("auth/ticket?ticket=ticket-ana")).StatusCode);
    }

    // ── Editing a client ─────────────────────────────────────────────────────

    [Fact]
    public async Task An_operator_renames_a_client_and_takes_a_domain_away()
    {
        if (NoDatabase) return;
        var handle = await Scratch("mg.example.org", "mail.example.org");
        var ben = await SignedIn("ticket-ben");
        var path = $"operator/clients/{handle}";

        var response = await Put(ben, path, new { name = "  Renamed  ", domains = new[] { "MG.example.org" } });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var edited = (await response.Content.ReadFromJsonAsync<OperatorClient>())!;
        Assert.Equal("Renamed", edited.Name);
        Assert.Equal(handle, edited.Handle);
        Assert.Equal(["mg.example.org"], edited.Domains);

        Assert.Equal(HttpStatusCode.BadRequest, (await Put(ben, path, new { name = " ", domains = new[] { "mg.example.org" } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(ben, path, new { name = "No domains said" })).StatusCode);

        var still = Assert.Single((await ben.GetFromJsonAsync<List<OperatorClient>>("operator/clients"))!, x => x.Handle == handle);
        Assert.Equal("Renamed", still.Name);
        Assert.Equal(["mg.example.org"], still.Domains);
    }

    [Fact]
    public async Task An_operator_changes_a_clients_handle_and_gives_it_domains()
    {
        if (NoDatabase) return;
        var handle = await Scratch("mg.example.org");
        var renamed = $"{handle}-renamed";
        var ana = await SignedIn("ticket-ana");

        var response = await Put(
            ana, $"operator/clients/{handle}",
            new { name = "Scratch", handle = renamed, domains = new[] { "mg.example.org", "New.Example.org" } });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var edited = (await response.Content.ReadFromJsonAsync<OperatorClient>())!;
        Assert.Equal(renamed, edited.Handle);
        Assert.Equal(["mg.example.org", "new.example.org"], edited.Domains);

        // The old handle is nobody's now.
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await Put(ana, $"operator/clients/{handle}", new { name = "Gone", domains = Array.Empty<string>() })).StatusCode);

        // A handle another client has, one that is not a handle, and a domain that is not one.
        var path = $"operator/clients/{renamed}";
        var domains = new[] { "mg.example.org", "new.example.org" };
        Assert.Equal(HttpStatusCode.Conflict, (await Put(ana, path, new { name = "Scratch", handle = "mailer", domains })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(ana, path, new { name = "Scratch", handle = "Not A Handle", domains })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(ana, path, new { name = "Scratch", domains = new[] { "not a domain" } })).StatusCode);

        var still = Assert.Single((await ana.GetFromJsonAsync<List<OperatorClient>>("operator/clients"))!, x => x.Handle == renamed);
        Assert.Equal(["mg.example.org", "new.example.org"], still.Domains);
    }

    [Fact]
    public async Task An_edit_that_did_not_come_from_the_web_app_is_refused()
    {
        if (NoDatabase) return;
        var ana = await SignedIn("ticket-ana");

        var response = await ana.PutAsJsonAsync("operator/clients/learning", new { name = "Forged", domains = Array.Empty<string>() });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ── Always-delivered tags ────────────────────────────────────────────────

    [Fact]
    public async Task An_operator_adds_a_tag_to_a_client_and_takes_a_default_away()
    {
        if (NoDatabase) return;
        var handle = await Scratch();
        _couriers.Active = "mailgun";
        _couriers.AllowedRecipients = ["@example.org"];
        _couriers.AlwaysDeliver =
        [
            new AlwaysDeliverRule { Client = handle, Tag = "password-reset" },
            new AlwaysDeliverRule { Client = handle, Tag = "email-change" }
        ];
        var ben = await SignedIn("ticket-ben");
        var path = $"operator/clients/{handle}/always-deliver";

        var defaults = (await ben.GetFromJsonAsync<ClientAlwaysDeliverResponse>(path))!;
        Assert.Equal(MailReach.Allowed, defaults.MailReaches);
        Assert.Equal(["email-change", "password-reset"], defaults.Tags.Select(x => x.Tag));
        Assert.All(defaults.Tags, x => Assert.True(x.IsConfigured && !x.IsRemoved && x.ChangedBy is null));

        var response = await Put(ben, path, new { tags = new[] { " password-reset ", "magic-link" } });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var changed = (await response.Content.ReadFromJsonAsync<ClientAlwaysDeliverResponse>())!;
        Assert.Equal(
            ["email-change removed", "magic-link added", "password-reset default"],
            changed.Tags.Select(x => $"{x.Tag} {(x.IsRemoved ? "removed" : x.IsConfigured ? "default" : "added")}"));
        Assert.All(
            changed.Tags.Where(x => x.ChangedBy is not null),
            x => Assert.Equal("operator/ben@example.org", x.ChangedBy));

        // Another operator sees the same, and the courier's rules are the ones now in force.
        var ana = await SignedIn("ticket-ana");
        var couriers = (await ana.GetFromJsonAsync<CouriersResponse>("operator/couriers"))!;
        Assert.Equal(
            ["magic-link", "password-reset"],
            couriers.AlwaysDeliver.Where(x => x.Client == handle).Select(x => x.Tag));

        // The defaults alone go back to configuration's rules, and leave nothing behind.
        var back = await Put(ana, path, new { tags = new[] { "email-change", "password-reset" } });
        Assert.Equal(HttpStatusCode.OK, back.StatusCode);
        var restored = (await back.Content.ReadFromJsonAsync<ClientAlwaysDeliverResponse>())!;
        Assert.All(restored.Tags, x => Assert.True(x.IsConfigured && !x.IsRemoved && x.ChangedBy is null));
    }

    [Fact]
    public async Task A_tag_that_cannot_be_one_is_refused_and_so_is_a_change_from_elsewhere()
    {
        if (NoDatabase) return;
        var handle = await Scratch();
        var ben = await SignedIn("ticket-ben");
        var path = $"operator/clients/{handle}/always-deliver";

        Assert.Equal(HttpStatusCode.BadRequest, (await Put(ben, path, new { tags = new[] { " " } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(ben, path, new { tags = new[] { new string('t', 129) } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(ben, path, new { tags = new[] { "two\nlines" } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(ben, path, new { })).StatusCode);

        // Without the web app's header the change is refused, whoever is signed in.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await ben.PutAsJsonAsync(path, new { tags = new[] { "magic-link" } })).StatusCode);

        Assert.Empty((await ben.GetFromJsonAsync<ClientAlwaysDeliverResponse>(path))!.Tags);
    }

    // ── Shredded mail ────────────────────────────────────────────────────────

    [Fact]
    public async Task An_operator_sees_every_shredded_message_whoevers_it_is()
    {
        if (NoDatabase) return;
        using var folder = new TemporaryFolder();
        Directory.CreateDirectory(folder.Path);
        _couriers.Shredder.Path = folder.Path;

        var mine = Shred(folder, await FirstDelivery((await Submit(TestClients.Key, "shredded", "Mailer mailout")).DispatchId));
        var theirs = Shred(folder, await FirstDelivery((await Submit(LearningKey, "shredded", "Learning notice")).DispatchId));

        // A courier test is no delivery, and a file can outlive the delivery it was.
        var test = Shred(folder, Guid.Empty);
        var orphan = Shred(folder, Guid.NewGuid());

        var ana = await SignedIn("ticket-ana");
        var all = await ana.GetFromJsonAsync<ShreddedListResponse>("operator/shredded");
        Assert.True(all!.IsWriting);
        Assert.Equal(
            new[] { mine, theirs, test, orphan }.Order(),
            all.Items.Select(x => x.Name).Order());

        foreach (var name in new[] { mine, theirs, test, orphan })
            Assert.Equal(HttpStatusCode.OK, (await ana.GetAsync($"operator/shredded/{name}")).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await ana.GetAsync("operator/shredded/anything.html")).StatusCode);
    }

    [Fact]
    public async Task Shredded_mail_is_picked_out_by_the_parts_of_its_queues_name()
    {
        if (NoDatabase) return;
        using var folder = new TemporaryFolder();
        _couriers.Shredder.Path = folder.Path;
        _couriers.Mailgun.QueueVariable = "queue-name";

        var mine = await Shred(folder, await FirstDelivery((await Submit(TestClients.Key, "shredded", "Mailer mailout")).DispatchId), "dev-q1-east");
        var theirs = await Shred(folder, await FirstDelivery((await Submit(LearningKey, "shredded", "Learning notice")).DispatchId), "prod-p1");
        var test = await Shred(folder, Guid.Empty, "dev-p1");

        var ana = await SignedIn("ticket-ana");

        // Until the deployment names the parts, no filter is offered.
        Assert.Empty((await ana.GetFromJsonAsync<List<EventQueuePart>>("operator/shredded/queues"))!);

        _couriers.Mailgun.QueueParts = ["Environment", "Partition"];

        var parts = (await ana.GetFromJsonAsync<List<EventQueuePart>>("operator/shredded/queues"))!;
        Assert.Equal(["Environment", "Partition"], parts.Select(x => x.Label));
        Assert.Equal(["dev", "prod"], parts[0].Values);

        // The second part is everything after the first separator, as it is for an event.
        Assert.Equal(["p1", "q1-east"], parts[1].Values);

        Assert.Equal(new[] { mine, test }.Order(), await ShreddedNames(ana, "queue1=dev"));
        Assert.Equal([test], await ShreddedNames(ana, "queue1=dev&queue2=p1"));
        Assert.Equal(new[] { theirs, test }.Order(), await ShreddedNames(ana, "queue2=p1"));
        Assert.Empty(await ShreddedNames(ana, "queue1=staging"));
    }

    // ── What the couriers reported ───────────────────────────────────────────

    [Fact]
    public async Task An_operator_searches_every_event_and_reads_what_the_courier_sent()
    {
        if (NoDatabase) return;
        var mark = Guid.NewGuid().ToString("N");
        var dispatch = await Submit(TestClients.Key, "events", "Mailer mailout");
        var delivery = await FirstDelivery(dispatch.DispatchId);

        var opened = Reported(delivery, "opened", $"reader-{mark}@example.org");
        var bounced = Reported(delivery, "failed", $"reader-{mark}@example.org", "permanent", "No such user");
        var stray = Reported(null, "delivered", $"stranger-{mark}@example.org");

        var ana = await SignedIn("ticket-ana");

        var all = await Events(ana, $"search={mark}");
        Assert.Equal(3, all.Total);
        Assert.Equal([stray, bounced, opened], all.Items.Select(x => x.EventId));

        // How far back the list goes: when Clip received the oldest that matches, on any page.
        Assert.Equal(all.Items.Min(x => x.ReceivedAt), all.OldestAt);
        Assert.Equal(all.OldestAt, (await Events(ana, $"search={mark}&pageSize=1")).OldestAt);
        Assert.Null((await Events(ana, $"search=nothing-{mark}")).OldestAt);

        // The mail an event is about comes with it, so the page can link to the dispatch.
        var first = all.Items.Single(x => x.EventId == opened);
        Assert.Equal(delivery, first.DeliveryId);
        Assert.Equal(dispatch.DispatchId, first.DispatchId);
        Assert.Equal("Mailer mailout", first.DispatchLabel);
        Assert.Equal("mailer", first.ClientHandle);
        Assert.Null(first.Payload);

        Assert.Equal("mg.example.org", first.Domain);

        var unmatched = all.Items.Single(x => x.EventId == stray);
        Assert.Null(unmatched.DeliveryId);
        Assert.Null(unmatched.ClientHandle);

        Assert.Equal([bounced], (await Events(ana, $"search={mark}&type=failed")).Items.Select(x => x.EventId));
        Assert.Equal([stray], (await Events(ana, $"search={mark}&matched=false")).Items.Select(x => x.EventId));
        Assert.Equal(2, (await Events(ana, $"search={mark}&matched=true")).Total);
        Assert.Equal(2, (await Events(ana, $"search={mark}&client=mailer")).Total);
        Assert.Equal([bounced], (await Events(ana, $"search=such%20user&client=mailer&type=failed")).Items
            .Where(x => x.Recipient == $"reader-{mark}@example.org").Select(x => x.EventId));

        // A page at a time, with the total of every page.
        var paged = await Events(ana, $"search={mark}&pageSize=2&page=2");
        Assert.Equal(3, paged.Total);
        Assert.Equal([opened], paged.Items.Select(x => x.EventId));

        var one = await ana.GetFromJsonAsync<OperatorCourierEvent>($"operator/events/{stray}");
        Assert.Equal("delivered", one!.Type);
        Assert.Contains("\"recipient\"", one.Payload);

        Assert.Equal(HttpStatusCode.NotFound, (await ana.GetAsync($"operator/events/{Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task An_event_says_which_of_the_senders_queues_its_mail_came_from()
    {
        if (NoDatabase) return;
        var mark = Guid.NewGuid().ToString("N");
        var queued = Reported(null, "delivered", $"a-{mark}@example.org", queue: $"prod-{mark}", credential: "key-1");
        var plain = Reported(null, "delivered", $"b-{mark}@example.org", credential: $"robot-{mark}@mg.example.org");

        var ana = await SignedIn("ticket-ana");

        // Until the deployment names the variable, no event has a queue, and none is searched.
        _couriers.Mailgun.QueueVariable = string.Empty;
        Assert.Null((await Events(ana, $"search=a-{mark}")).Items.Single().Queue);
        Assert.Equal(0, (await Events(ana, $"search=prod-{mark}")).Total);

        _couriers.Mailgun.QueueVariable = "queue-name";

        var all = await Events(ana, $"search={mark}");
        Assert.Equal($"prod-{mark}", all.Items.Single(x => x.EventId == queued).Queue);
        Assert.Equal("key-1", all.Items.Single(x => x.EventId == queued).Credential);
        Assert.Null(all.Items.Single(x => x.EventId == plain).Queue);

        // Both are searched, so one environment's mail, or one login's, can be picked out.
        Assert.Equal([queued], (await Events(ana, $"search=prod-{mark}")).Items.Select(x => x.EventId));
        Assert.Equal([plain], (await Events(ana, $"search=robot-{mark}")).Items.Select(x => x.EventId));

        var one = await ana.GetFromJsonAsync<OperatorCourierEvent>($"operator/events/{queued}");
        Assert.Equal($"prod-{mark}", one!.Queue);
    }

    [Fact]
    public async Task Events_are_picked_out_by_the_parts_of_their_queues_name()
    {
        if (NoDatabase) return;
        var mark = Guid.NewGuid().ToString("N");
        var live = Reported(null, "delivered", $"a-{mark}@example.org", queue: $"prod-p{mark}");
        var trial = Reported(null, "delivered", $"b-{mark}@example.org", queue: $"dev-p{mark}");
        var other = Reported(null, "delivered", $"c-{mark}@example.org", queue: $"dev-q{mark}-east");
        Reported(null, "delivered", $"d-{mark}@example.org");

        var ana = await SignedIn("ticket-ana");
        _couriers.Mailgun.QueueVariable = "queue-name";

        // Until the deployment names the parts, no filter is offered.
        _couriers.Mailgun.QueueParts = [];
        Assert.Empty((await ana.GetFromJsonAsync<List<EventQueuePart>>("operator/events/queues"))!);

        _couriers.Mailgun.QueueParts = ["Environment", "Partition"];

        var parts = (await ana.GetFromJsonAsync<List<EventQueuePart>>("operator/events/queues"))!;
        Assert.Equal(["Environment", "Partition"], parts.Select(x => x.Label));
        Assert.Contains("prod", parts[0].Values);
        Assert.Contains("dev", parts[0].Values);
        Assert.Contains($"p{mark}", parts[1].Values);

        // The second part is everything after the first separator.
        Assert.Contains($"q{mark}-east", parts[1].Values);

        Assert.Equal([other, trial], (await Events(ana, $"search={mark}&queue1=dev")).Items.Select(x => x.EventId));
        Assert.Equal([trial, live], (await Events(ana, $"search={mark}&queue2=p{mark}")).Items.Select(x => x.EventId));
        Assert.Equal([trial], (await Events(ana, $"queue1=dev&queue2=p{mark}")).Items.Select(x => x.EventId));
        Assert.Equal(0, (await Events(ana, $"search={mark}&queue1=staging")).Total);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private static async Task<OperatorCourierEventPage> Events(HttpClient browser, string query) =>
        (await browser.GetFromJsonAsync<OperatorCourierEventPage>($"operator/events?{query}"))!;

    private int _reported;

    /// <summary>
    /// An event as the courier's webhook stores one. Each is a second later than the last, so
    /// the order they are listed in is the order they were made in.
    /// </summary>
    private Guid Reported(
        Guid? deliveryId, string type, string recipient, string? severity = null, string? reason = null,
        string domain = "mg.example.org", string? queue = null,
        string? credential = null)
    {
        using var command = _database.DataSource!.CreateCommand("""
            insert into public.delivery_event (
                delivery_id, delivery_event_courier, delivery_event_type, delivery_event_severity,
                delivery_event_recipient, delivery_event_reason, delivery_event_occurred_at,
                delivery_event_token, delivery_event_payload, delivery_event_domain,
                delivery_event_variables, delivery_event_credential)
            values ($1, 'mailgun', $2, $3, $4, $5, $6, $7, jsonb_build_object('recipient', $4), $8,
                case when $9::text is null then null else jsonb_build_object('queue-name', $9::text) end, $10)
            returning delivery_event_id;
            """);

        command.Parameters.AddWithValue(deliveryId is null ? DBNull.Value : deliveryId.Value);
        command.Parameters.AddWithValue(type);
        command.Parameters.AddWithValue(severity is null ? DBNull.Value : severity);
        command.Parameters.AddWithValue(recipient);
        command.Parameters.AddWithValue(reason is null ? DBNull.Value : reason);
        command.Parameters.AddWithValue(DateTime.UtcNow.AddSeconds(++_reported));
        command.Parameters.AddWithValue(Guid.NewGuid().ToString("N"));
        command.Parameters.AddWithValue(domain);
        command.Parameters.AddWithValue(queue is null ? DBNull.Value : queue);
        command.Parameters.AddWithValue(credential is null ? DBNull.Value : credential);

        return (Guid)command.ExecuteScalar()!;
    }

    /// <summary>A browser: it keeps cookies and does not follow a redirect by itself.</summary>
    private HttpClient Browser() =>
        _app!.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    /// <summary>Every address a page of the web app reads that answers for a dispatch just made.</summary>
    private static string[] Pages(Guid dispatchId, Guid deliveryId) =>
    [
        "operator/dashboard",
        "operator/dispatches",
        $"operator/dispatches/{dispatchId}",
        $"operator/dispatches/{dispatchId}/deliveries",
        $"operator/deliveries/{deliveryId}/message",
        $"operator/deliveries/{deliveryId}/events",
        "operator/events",
        "operator/events/queues",
        "operator/shredded",
        "operator/shredded/queues",
        "operator/clients",
        "operator/clients/learning/keys",
        "operator/clients/learning/always-deliver",
        "operator/couriers",
        "operator/couriers/active",
        "diagnostic/about",
        "diagnostic/settings"
    ];

    private static async Task<OperatorClient> Client(HttpClient browser, string handle) =>
        Assert.Single((await browser.GetFromJsonAsync<List<OperatorClient>>("operator/clients"))!, x => x.Handle == handle);

    private async Task<HttpClient> SignedIn(string ticket)
    {
        var browser = Browser();
        var response = await browser.GetAsync($"auth/ticket?ticket={ticket}");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return browser;
    }

    private static Task<HttpResponseMessage> Act(HttpClient browser, string path)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Add(FromTheWebAppAttribute.Header, "1");
        return browser.SendAsync(request);
    }

    /// <summary>A file named as the shredder names one, for the delivery given.</summary>
    private static string Shred(TemporaryFolder folder, Guid deliveryId)
    {
        var name = $"{deliveryId:N}-{Guid.NewGuid():N}.html";
        File.WriteAllText(Path.Combine(folder.Path, name), "<p>Shredded.</p>");
        return name;
    }

    /// <summary>A message shredded as the shredder does it, from one of the sender's queues.</summary>
    private static async Task<string> Shred(TemporaryFolder folder, Guid deliveryId, string queue)
    {
        var before = folder.Files();
        var courier = new ShredderCourier(
            new ShredderOptions { Path = folder.Path, Keep = 0 },
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ShredderCourier>.Instance);

        await courier.SendAsync(new CourierMessage
        {
            DeliveryId = deliveryId,
            Domain = "mg.globex.example",
            From = "Clip <clip@mg.globex.example>",
            To = "person1@example.org",
            Subject = $"From {queue}",
            Html = "<p>Shredded.</p>",
            Variables = new Dictionary<string, string> { ["queue-name"] = queue }
        });

        return Path.GetFileName(Assert.Single(folder.Files().Except(before)));
    }

    /// <summary>The names of the shredded messages listed for a query, in order.</summary>
    private static async Task<string[]> ShreddedNames(HttpClient browser, string query) =>
    [
        .. (await browser.GetFromJsonAsync<ShreddedListResponse>($"operator/shredded?{query}"))!
            .Items.Select(x => x.Name).Order()
    ];

    private static Task<HttpResponseMessage> Put(HttpClient browser, string path, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, path) { Content = JsonContent.Create(body) };
        request.Headers.Add(FromTheWebAppAttribute.Header, "1");
        return browser.SendAsync(request);
    }

    /// <summary>A client of the test's own, so that editing it disturbs no other test.</summary>
    private async Task<string> Scratch(params string[] domains)
    {
        var handle = $"scratch-{Guid.NewGuid():N}";
        var admin = new ClientAdmin(_database.Database!.ConnectionString);
        admin.AddClient(handle, "Scratch");

        foreach (var domain in domains)
            admin.AddDomain(handle, domain);

        return handle;
    }

    private async Task<Guid> FirstDelivery(Guid dispatchId)
    {
        var ana = await SignedIn("ticket-ana");
        var page = await ana.GetFromJsonAsync<OperatorDeliveryPage>($"operator/dispatches/{dispatchId}/deliveries");
        return page!.Items[0].DeliveryId;
    }

    private async Task<DispatchResponse> Submit(string key, string name, string label)
    {
        // Each call is a new dispatch, so the name gets a part of its own.
        name = $"access-{name}-{Guid.NewGuid():N}";

        var request = DispatchValidatorTests.Valid(name);
        request.Label = label;
        request.Recipients =
        [
            new RecipientRequest { DeliveryId = TestIds.Delivery(name, 1), To = "person1@example.org" },
            new RecipientRequest { DeliveryId = TestIds.Delivery(name, 2), To = "person2@example.org" }
        ];

        var client = _app!.CreateClient();
        client.DefaultRequestHeaders.Authorization = TestClients.Bearer(key);

        var response = await client.PostAsJsonAsync("dispatches", request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DispatchResponse>())!;
    }
}
