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
/// Two companies signing in, and what a manager is kept to: the real endpoints and reader
/// against a real database, with the brokers stood in for. Each test is a no-op on a machine
/// without Postgres.
/// </summary>
/// <remarks>
/// Ana is an operator, listed under acme. Ben manages the mailer client, listed under globex.
/// </remarks>
public sealed class ManagerAccessTests : IClassFixture<ClipApiFactory>, IClassFixture<DispatchDatabase>
{
    private const string LearningPrefix = "9f8e7d6c5b4a";

    private static readonly string LearningKey = $"clip_local_{LearningPrefix}_{TestClients.Secret}";

    private readonly DispatchDatabase _database;
    private readonly OperatorSettings _operators = OperatorSessionTests.TwoCompanies();
    private readonly CourierSettings _couriers = new();
    private readonly FakeTicketRedeemer _broker = new();
    private readonly WebApplicationFactory<Program>? _app;

    public ManagerAccessTests(ClipApiFactory factory, DispatchDatabase database)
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
            services.AddSingleton<ITicketRedeemer>(_broker);
        }));
    }

    private bool NoDatabase => _database.DataSource is null;

    // ── Signing in with one of two companies ─────────────────────────────────

    [Fact]
    public async Task The_sign_in_page_is_told_the_companies_by_name_and_nothing_else()
    {
        if (NoDatabase) return;

        var companies = await Browser().GetFromJsonAsync<List<SignInCompany>>("auth/companies");

        Assert.Equal(["acme", "globex"], companies!.Select(x => x.Handle));
        Assert.Equal(["acme", "Globex Mail"], companies!.Select(x => x.Name));
    }

    [Fact]
    public async Task Signing_in_goes_to_the_broker_of_the_company_chosen()
    {
        if (NoDatabase) return;
        var browser = Browser();

        var response = await browser.GetAsync("auth/sign-in?company=globex");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(
            "https://sso.example.org/saml/globex/login?return="
            + Uri.EscapeDataString("https://clip.example.org/api/auth/ticket/globex"),
            response.Headers.Location!.OriginalString);

        // With two to choose from, none is assumed.
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.GetAsync("auth/sign-in")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.GetAsync("auth/sign-in?company=nowhere")).StatusCode);
    }

    [Fact]
    public async Task Each_host_offers_the_company_whose_people_come_back_to_it()
    {
        if (NoDatabase) return;
        _operators.Companies["globex"].Broker.ReturnUrl = "https://clip.example.com/api/auth/ticket";
        var browser = Browser();

        Assert.Equal(["acme"], (await CompaniesAt(browser, "clip.example.org")).Select(x => x.Handle));
        Assert.Equal(["globex"], (await CompaniesAt(browser, "clip.example.com")).Select(x => x.Handle));

        // A page with one company sends none, and that one is meant.
        var request = new HttpRequestMessage(HttpMethod.Get, "auth/sign-in");
        request.Headers.Host = "clip.example.com";
        var response = await browser.SendAsync(request);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith(
            "https://sso.example.org/saml/globex/login?", response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task A_ticket_is_redeemed_with_the_broker_of_the_company_in_its_path()
    {
        if (NoDatabase) return;
        var browser = Browser();

        Assert.Equal(HttpStatusCode.Redirect, (await browser.GetAsync("auth/ticket/globex?ticket=ticket-ben")).StatusCode);
        Assert.Equal(["globex"], _broker.Asked);

        var session = await browser.GetFromJsonAsync<SessionResponse>("auth/session");
        Assert.Equal("ben@example.org", session!.Email);
        Assert.Equal("globex", session.Company);
        Assert.Equal("manager", session.Role);
        Assert.Equal(["mailer"], session.Clients);
        Assert.False(session.IsOperator);

        // No company is configured the older way here, and none is called nowhere.
        Assert.Equal(HttpStatusCode.NotFound, (await Browser().GetAsync("auth/ticket?ticket=ticket-ben")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Browser().GetAsync("auth/ticket/nowhere?ticket=ticket-ben")).StatusCode);
    }

    [Fact]
    public async Task One_companys_identity_provider_cannot_vouch_for_anothers_operator()
    {
        if (NoDatabase) return;

        // Ana is an operator under acme. Globex's provider says it has signed her in.
        var browser = await SignedIn("globex", "ticket-ana");

        var session = await browser.GetFromJsonAsync<SessionResponse>("auth/session");
        Assert.Equal("ana@example.org", session!.Email);
        Assert.Equal("none", session.Role);

        Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync("operator/dispatches")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync("operator/clients")).StatusCode);
    }

    // ── What a manager is kept to ────────────────────────────────────────────

    [Fact]
    public async Task A_manager_lists_only_the_dispatches_of_the_clients_they_manage()
    {
        if (NoDatabase) return;
        var mine = await Submit(TestClients.Key, "listed", "Mailer mailout");
        var theirs = await Submit(LearningKey, "listed", "Learning notice");

        var ben = await SignedIn("globex", "ticket-ben");

        var page = await ben.GetFromJsonAsync<OperatorDispatchPage>("operator/dispatches?pageSize=200");
        Assert.Contains(page!.Items, x => x.DispatchId == mine.DispatchId);
        Assert.DoesNotContain(page.Items, x => x.DispatchId == theirs.DispatchId);
        Assert.All(page.Items, x => Assert.Equal("mailer", x.ClientHandle));

        // Asking for the other client by name finds nothing, not everything.
        var asked = await ben.GetFromJsonAsync<OperatorDispatchPage>("operator/dispatches?client=learning");
        Assert.Empty(asked!.Items);

        // The total is counted within the same limits, so it gives away nothing about the rest.
        Assert.Equal(0, asked.Total);
        Assert.Equal(page.Items.Count, page.Total);

        var ana = await SignedIn("acme", "ticket-ana");
        var all = await ana.GetFromJsonAsync<OperatorDispatchPage>("operator/dispatches?pageSize=200");
        Assert.Contains(all!.Items, x => x.DispatchId == mine.DispatchId);
        Assert.Contains(all.Items, x => x.DispatchId == theirs.DispatchId);
    }

    [Fact]
    public async Task A_manager_s_dashboard_counts_only_the_mail_of_the_clients_they_manage()
    {
        if (NoDatabase) return;
        await Submit(TestClients.Key, "dashboard", "Mailer mailout");
        await Submit(LearningKey, "dashboard", "Learning notice");

        var ben = await SignedIn("globex", "ticket-ben");
        var managed = await ben.GetFromJsonAsync<OperatorDashboard>("operator/dashboard");

        var client = Assert.Single(managed!.Clients);
        Assert.Equal("mailer", client.Handle);

        // Every total is the managed client's alone, so none of them gives away the other's mail.
        Assert.Equal(client.Dispatches, managed.Dispatches);
        Assert.Equal(client.Messages, managed.Messages);

        var ana = await SignedIn("acme", "ticket-ana");
        var all = await ana.GetFromJsonAsync<OperatorDashboard>("operator/dashboard");
        Assert.Contains(all!.Clients, x => x.Handle == "learning");
        Assert.True(all.Dispatches > managed.Dispatches);
    }

    [Fact]
    public async Task Another_clients_dispatch_does_not_exist_as_far_as_a_manager_can_tell()
    {
        if (NoDatabase) return;
        var theirs = await Submit(LearningKey, "hidden", "Learning notice");
        var delivery = await FirstDelivery(theirs.DispatchId);

        var ben = await SignedIn("globex", "ticket-ben");
        var dispatch = $"operator/dispatches/{theirs.DispatchId}";

        Assert.Equal(HttpStatusCode.NotFound, (await ben.GetAsync(dispatch)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ben.GetAsync($"{dispatch}/deliveries")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ben.GetAsync($"operator/deliveries/{delivery}/message")).StatusCode);
        Assert.Empty((await ben.GetFromJsonAsync<List<OperatorEvent>>($"operator/deliveries/{delivery}/events"))!);

        foreach (var action in new[] { "hold", "release", "cancel", "retry" })
            Assert.Equal(HttpStatusCode.NotFound, (await Act(ben, $"{dispatch}/{action}")).StatusCode);

        foreach (var action in new[] { "cancel", "retry" })
            Assert.Equal(
                HttpStatusCode.NotFound, (await Act(ben, $"operator/deliveries/{delivery}/{action}")).StatusCode);

        // And nothing was changed by the asking.
        var ana = await SignedIn("acme", "ticket-ana");
        var still = await ana.GetFromJsonAsync<OperatorDispatch>(dispatch);
        Assert.Equal(DispatchState.Ready, still!.State);
        Assert.Equal(new Dictionary<string, int> { ["pending"] = 2 }, still.Deliveries);
    }

    [Fact]
    public async Task A_manager_reads_holds_releases_and_cancels_their_own_clients_dispatch()
    {
        if (NoDatabase) return;
        var mine = await Submit(TestClients.Key, "acted", "Mailer mailout");
        var delivery = await FirstDelivery(mine.DispatchId);

        var ben = await SignedIn("globex", "ticket-ben");
        var dispatch = $"operator/dispatches/{mine.DispatchId}";

        Assert.Equal("Mailer mailout", (await ben.GetFromJsonAsync<OperatorDispatch>(dispatch))!.Label);
        Assert.Equal(2, (await ben.GetFromJsonAsync<OperatorDeliveryPage>($"{dispatch}/deliveries"))!.Items.Count);
        Assert.Equal(HttpStatusCode.OK, (await ben.GetAsync($"operator/deliveries/{delivery}/message")).StatusCode);

        Assert.Equal(DispatchState.Held, (await Changed(ben, $"{dispatch}/hold")).State);
        Assert.Equal(DispatchState.Ready, (await Changed(ben, $"{dispatch}/release")).State);

        Assert.Equal(HttpStatusCode.OK, (await Act(ben, $"operator/deliveries/{delivery}/cancel")).StatusCode);

        var cancelled = await Changed(ben, $"{dispatch}/cancel");
        Assert.Equal(DispatchState.Cancelled, cancelled.State);
        Assert.Equal(new Dictionary<string, int> { ["cancelled"] = 2 }, cancelled.Deliveries);
    }

    [Fact]
    public async Task A_manager_sees_their_own_client_and_none_of_the_setup()
    {
        if (NoDatabase) return;
        var ben = await SignedIn("globex", "ticket-ben");

        var clients = await ben.GetFromJsonAsync<List<OperatorClient>>("operator/clients");
        Assert.Equal("mailer", Assert.Single(clients!).Handle);

        Assert.Equal(HttpStatusCode.Forbidden, (await ben.GetAsync("operator/couriers")).StatusCode);

        var ana = await SignedIn("acme", "ticket-ana");
        Assert.True((await ana.GetFromJsonAsync<List<OperatorClient>>("operator/clients"))!.Count >= 2);
        Assert.Equal(HttpStatusCode.OK, (await ana.GetAsync("operator/couriers")).StatusCode);
    }

    // ── Editing a client ─────────────────────────────────────────────────────

    [Fact]
    public async Task A_manager_renames_their_own_client_and_takes_a_domain_away()
    {
        if (NoDatabase) return;
        var handle = await Scratch("mg.example.org", "mail.example.org");
        var ben = await SignedIn("globex", "ticket-ben");
        var path = $"operator/clients/{handle}";

        var response = await Put(ben, path, new { name = "  Renamed  ", domains = new[] { "MG.example.org" } });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var edited = (await response.Content.ReadFromJsonAsync<OperatorClient>())!;
        Assert.Equal("Renamed", edited.Name);
        Assert.Equal(handle, edited.Handle);
        Assert.Equal(["mg.example.org"], edited.Domains);

        // The handle and a new domain are an operator's to give, and asking changes nothing.
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await Put(ben, path, new { name = "Renamed", handle = $"{handle}-2", domains = new[] { "mg.example.org" } })).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await Put(ben, path, new { name = "Again", domains = new[] { "mg.example.org", "other.example.org" } })).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await Put(ben, path, new { name = " ", domains = new[] { "mg.example.org" } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(ben, path, new { name = "No domains said" })).StatusCode);

        var still = Assert.Single((await ben.GetFromJsonAsync<List<OperatorClient>>("operator/clients"))!, x => x.Handle == handle);
        Assert.Equal("Renamed", still.Name);
        Assert.Equal(["mg.example.org"], still.Domains);
    }

    [Fact]
    public async Task A_manager_cannot_edit_a_client_they_do_not_manage()
    {
        if (NoDatabase) return;
        var ben = await SignedIn("globex", "ticket-ben");

        var response = await Put(ben, "operator/clients/learning", new { name = "Mine now", domains = Array.Empty<string>() });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        var ana = await SignedIn("acme", "ticket-ana");
        var learning = Assert.Single((await ana.GetFromJsonAsync<List<OperatorClient>>("operator/clients"))!, x => x.Handle == "learning");
        Assert.Equal("Learning", learning.Name);
    }

    [Fact]
    public async Task An_operator_changes_a_clients_handle_and_gives_it_domains()
    {
        if (NoDatabase) return;
        var handle = await Scratch("mg.example.org");
        var renamed = $"{handle}-renamed";
        var ana = await SignedIn("acme", "ticket-ana");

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
        var ana = await SignedIn("acme", "ticket-ana");

        var response = await ana.PutAsJsonAsync("operator/clients/learning", new { name = "Forged", domains = Array.Empty<string>() });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ── Always-delivered tags ────────────────────────────────────────────────

    [Fact]
    public async Task A_manager_adds_a_tag_to_their_own_client_and_takes_a_default_away()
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
        var ben = await SignedIn("globex", "ticket-ben");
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

        // An operator sees the same, and the courier's rules are the ones now in force.
        var ana = await SignedIn("acme", "ticket-ana");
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
    public async Task A_manager_cannot_change_the_tags_of_a_client_they_do_not_manage()
    {
        if (NoDatabase) return;
        var ben = await SignedIn("globex", "ticket-ben");
        var path = "operator/clients/learning/always-deliver";

        Assert.Equal(HttpStatusCode.NotFound, (await ben.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Put(ben, path, new { tags = new[] { "anything" } })).StatusCode);

        var ana = await SignedIn("acme", "ticket-ana");
        Assert.Empty((await ana.GetFromJsonAsync<ClientAlwaysDeliverResponse>(path))!.Tags);
    }

    [Fact]
    public async Task A_tag_that_cannot_be_one_is_refused_and_so_is_a_change_from_elsewhere()
    {
        if (NoDatabase) return;
        var handle = await Scratch();
        var ben = await SignedIn("globex", "ticket-ben");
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

    // ── The workstation's own sign-in ────────────────────────────────────────

    [Fact]
    public async Task The_dev_sign_in_becomes_a_manager_and_an_operator_again_without_a_restart()
    {
        if (NoDatabase) return;
        _operators.DevOperator = "dev@localhost";

        var dev = Browser();
        Assert.Equal(HttpStatusCode.Redirect, (await dev.GetAsync("auth/sign-in")).StatusCode);
        Assert.True((await dev.GetFromJsonAsync<SessionResponse>("auth/session"))!.IsOperator);

        var view = await dev.GetFromJsonAsync<DevViewResponse>("auth/dev-view");
        Assert.Contains("mailer", view!.Clients);
        Assert.Contains("learning", view.Clients);
        Assert.Empty(view.ManagerOf);

        Assert.Equal(HttpStatusCode.NoContent, (await Put(dev, "auth/dev-view", new { managerOf = new[] { "Mailer" } })).StatusCode);

        var session = await dev.GetFromJsonAsync<SessionResponse>("auth/session");
        Assert.Equal("manager", session!.Role);
        Assert.Equal(["mailer"], session.Clients);
        Assert.Equal("mailer", Assert.Single((await dev.GetFromJsonAsync<List<OperatorClient>>("operator/clients"))!).Handle);

        // As a manager it still sees every client to choose from, and can go back.
        Assert.Contains("learning", (await dev.GetFromJsonAsync<DevViewResponse>("auth/dev-view"))!.Clients);
        Assert.Equal(HttpStatusCode.NoContent, (await Put(dev, "auth/dev-view", new { managerOf = Array.Empty<string>() })).StatusCode);
        Assert.True((await dev.GetFromJsonAsync<SessionResponse>("auth/session"))!.IsOperator);
    }

    [Fact]
    public async Task Nobody_who_signed_in_for_real_can_change_what_they_see()
    {
        if (NoDatabase) return;
        var ana = await SignedIn("acme", "ticket-ana");
        var ben = await SignedIn("globex", "ticket-ben");

        // With no dev sign-in configured, and with one that is somebody else.
        foreach (var devOperator in new[] { "", "dev@localhost", "ben@example.org" })
        {
            _operators.DevOperator = devOperator;

            foreach (var browser in new[] { ana, ben })
            {
                Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("auth/dev-view")).StatusCode);
                Assert.Equal(
                    HttpStatusCode.NotFound,
                    (await Put(browser, "auth/dev-view", new { managerOf = new[] { "learning" } })).StatusCode);
            }
        }

        Assert.Empty(_operators.DevManagerOf);
        Assert.Equal(["mailer"], (await ben.GetFromJsonAsync<SessionResponse>("auth/session"))!.Clients);
    }

    [Fact]
    public async Task A_manager_sees_the_shredded_mail_of_their_own_clients_and_no_other()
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

        var ben = await SignedIn("globex", "ticket-ben");

        var listed = await ben.GetFromJsonAsync<ShreddedListResponse>("operator/shredded");
        Assert.True(listed!.IsWriting);
        Assert.Equal(mine, Assert.Single(listed.Items).Name);

        Assert.Equal(HttpStatusCode.OK, (await ben.GetAsync($"operator/shredded/{mine}")).StatusCode);

        foreach (var name in new[] { theirs, test, orphan, "anything.html" })
            Assert.Equal(HttpStatusCode.NotFound, (await ben.GetAsync($"operator/shredded/{name}")).StatusCode);

        var ana = await SignedIn("acme", "ticket-ana");
        var all = await ana.GetFromJsonAsync<ShreddedListResponse>("operator/shredded");
        Assert.Equal(
            new[] { mine, theirs, test, orphan }.Order(),
            all!.Items.Select(x => x.Name).Order());
        Assert.Equal(HttpStatusCode.OK, (await ana.GetAsync($"operator/shredded/{theirs}")).StatusCode);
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

        var ana = await SignedIn("acme", "ticket-ana");
        var ben = await SignedIn("globex", "ticket-ben");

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

        // A manager is offered only the values among their own, and given only their own.
        var offered = (await ben.GetFromJsonAsync<List<EventQueuePart>>("operator/shredded/queues"))!;
        Assert.Equal(["dev"], offered[0].Values);
        Assert.Equal(["q1-east"], offered[1].Values);
        Assert.Equal([mine], await ShreddedNames(ben, "queue1=dev"));
        Assert.Empty(await ShreddedNames(ben, "queue1=prod"));
    }

    [Fact]
    public async Task A_manager_taken_off_the_list_loses_access_at_once()
    {
        if (NoDatabase) return;
        var ben = await SignedIn("globex", "ticket-ben");
        Assert.Equal(HttpStatusCode.OK, (await ben.GetAsync("operator/dispatches")).StatusCode);

        _operators.Companies["globex"].Managers["mailer"].Remove("ben@example.org");

        Assert.Equal(HttpStatusCode.Forbidden, (await ben.GetAsync("operator/dispatches")).StatusCode);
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
        var stray = Reported(null, "delivered", $"stranger-{mark}@example.org", account: "acct-other");

        _couriers.Mailgun.Accounts["acct-main"] = "Main account";

        var ana = await SignedIn("acme", "ticket-ana");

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

        // Where it came from, with the name the deployment gives the account. One with no name
        // is known by its id alone.
        Assert.Equal("acct-main", first.Account);
        Assert.Equal("Main account", first.AccountName);
        Assert.Equal("mg.example.org", first.Domain);

        var unmatched = all.Items.Single(x => x.EventId == stray);
        Assert.Null(unmatched.DeliveryId);
        Assert.Null(unmatched.ClientHandle);
        Assert.Equal("acct-other", unmatched.Account);
        Assert.Null(unmatched.AccountName);

        Assert.Equal([stray], (await Events(ana, $"search={mark}&account=acct-other")).Items.Select(x => x.EventId));
        Assert.Equal(2, (await Events(ana, $"search={mark}&account=acct-main")).Total);

        var accounts = (await ana.GetFromJsonAsync<List<EventAccount>>("operator/events/accounts"))!;
        Assert.Equal("Main account", accounts.Single(x => x.Account == "acct-main").Name);
        Assert.Null(accounts.Single(x => x.Account == "acct-other").Name);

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

        var ana = await SignedIn("acme", "ticket-ana");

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

        var ana = await SignedIn("acme", "ticket-ana");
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

        // A manager is told only the values among the events they may see: none of these.
        var ben = await SignedIn("globex", "ticket-ben");
        var theirs = (await ben.GetFromJsonAsync<List<EventQueuePart>>("operator/events/queues"))!;
        Assert.DoesNotContain($"p{mark}", theirs[1].Values);
    }

    [Fact]
    public async Task A_manager_sees_the_events_of_their_own_clients_mail_and_no_other()
    {
        if (NoDatabase) return;
        var mark = Guid.NewGuid().ToString("N");
        var mine = Reported(
            await FirstDelivery((await Submit(TestClients.Key, "events", "Mailer mailout")).DispatchId),
            "delivered", $"mine-{mark}@example.org");
        var theirs = Reported(
            await FirstDelivery((await Submit(LearningKey, "events", "Learning notice")).DispatchId),
            "delivered", $"theirs-{mark}@example.org");
        var stray = Reported(null, "delivered", $"stranger-{mark}@example.org", account: $"acct-{mark}");

        var ben = await SignedIn("globex", "ticket-ben");

        var page = await Events(ben, $"search={mark}");
        Assert.Equal([mine], page.Items.Select(x => x.EventId));
        Assert.Equal(1, page.Total);

        // Asking for what is not theirs finds nothing, and counts nothing.
        Assert.Equal(0, (await Events(ben, $"search={mark}&matched=false")).Total);
        Assert.Equal(0, (await Events(ben, $"search={mark}&client=learning")).Total);

        Assert.Equal(HttpStatusCode.OK, (await ben.GetAsync($"operator/events/{mine}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ben.GetAsync($"operator/events/{theirs}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ben.GetAsync($"operator/events/{stray}")).StatusCode);

        // An account that sent nothing of theirs is not named to them.
        var accounts = await ben.GetFromJsonAsync<List<EventAccount>>("operator/events/accounts");
        Assert.Contains(accounts!, x => x.Account == "acct-main");
        Assert.DoesNotContain(accounts!, x => x.Account == $"acct-{mark}");

        // Nobody reads them without signing in.
        Assert.Equal(HttpStatusCode.Unauthorized, (await Browser().GetAsync("operator/events")).StatusCode);
    }

    [Fact]
    public async Task A_manager_sees_a_domains_other_mail_once_an_operator_opens_it()
    {
        if (NoDatabase) return;
        var mark = Guid.NewGuid().ToString("N");
        var open = $"open-{mark}.example.org";
        var shut = $"shut-{mark}.example.org";
        var handle = await Scratch(open, shut);

        // Mail the two domains sent without Clip, and another client's own mail on the first.
        var outside = Reported(null, "delivered", $"a-{mark}@example.org", domain: open);
        var elsewhere = Reported(null, "delivered", $"b-{mark}@example.org", domain: shut);
        var theirs = Reported(
            await FirstDelivery((await Submit(LearningKey, "events", "Learning notice")).DispatchId),
            "delivered", $"c-{mark}@example.org", domain: open);

        var ben = await SignedIn("globex", "ticket-ben");
        var ana = await SignedIn("acme", "ticket-ana");
        var path = $"operator/clients/{handle}";
        var domains = new[] { open, shut };

        // Being let to send from a domain is not being let to read its other mail.
        Assert.Equal(0, (await Events(ben, $"search={mark}")).Total);

        // Opening it is an operator's to do.
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await Put(ben, path, new { name = "Scratch", domains, outsideMailDomains = new[] { open } })).StatusCode);
        Assert.Equal(0, (await Events(ben, $"search={mark}")).Total);

        // A domain the client does not have cannot be opened, and is dropped.
        var response = await Put(
            ana, path, new { name = "Scratch", domains, outsideMailDomains = new[] { open, "never.example.org" } });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal([open], (await response.Content.ReadFromJsonAsync<OperatorClient>())!.OutsideMailDomains);

        var page = await Events(ben, $"search={mark}");
        Assert.Equal([outside], page.Items.Select(x => x.EventId));
        Assert.Equal(1, page.Total);
        Assert.Equal(1, (await Events(ben, $"search={mark}&matched=false")).Total);

        // The domain left shut stays shut, and another client's delivery stays that client's.
        Assert.Equal(HttpStatusCode.OK, (await ben.GetAsync($"operator/events/{outside}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ben.GetAsync($"operator/events/{elsewhere}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ben.GetAsync($"operator/events/{theirs}")).StatusCode);

        // An edit that says nothing of it leaves it as it is, a manager's included.
        var renamed = await Put(ben, path, new { name = "Renamed", domains });
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        Assert.Equal([open], (await renamed.Content.ReadFromJsonAsync<OperatorClient>())!.OutsideMailDomains);

        // Shut again, the mail is gone from the manager's list.
        var closed = await Put(ana, path, new { name = "Renamed", domains, outsideMailDomains = Array.Empty<string>() });
        Assert.Empty((await closed.Content.ReadFromJsonAsync<OperatorClient>())!.OutsideMailDomains);
        Assert.Equal(0, (await Events(ben, $"search={mark}")).Total);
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
        string account = "acct-main", string domain = "mg.example.org", string? queue = null,
        string? credential = null)
    {
        using var command = _database.DataSource!.CreateCommand("""
            insert into public.delivery_event (
                delivery_id, delivery_event_courier, delivery_event_type, delivery_event_severity,
                delivery_event_recipient, delivery_event_reason, delivery_event_occurred_at,
                delivery_event_token, delivery_event_payload, delivery_event_account,
                delivery_event_domain, delivery_event_variables, delivery_event_credential)
            values ($1, 'mailgun', $2, $3, $4, $5, $6, $7, jsonb_build_object('recipient', $4), $8, $9,
                case when $10::text is null then null else jsonb_build_object('queue-name', $10::text) end, $11)
            returning delivery_event_id;
            """);

        command.Parameters.AddWithValue(deliveryId is null ? DBNull.Value : deliveryId.Value);
        command.Parameters.AddWithValue(type);
        command.Parameters.AddWithValue(severity is null ? DBNull.Value : severity);
        command.Parameters.AddWithValue(recipient);
        command.Parameters.AddWithValue(reason is null ? DBNull.Value : reason);
        command.Parameters.AddWithValue(DateTime.UtcNow.AddSeconds(++_reported));
        command.Parameters.AddWithValue(Guid.NewGuid().ToString("N"));
        command.Parameters.AddWithValue(account);
        command.Parameters.AddWithValue(domain);
        command.Parameters.AddWithValue(queue is null ? DBNull.Value : queue);
        command.Parameters.AddWithValue(credential is null ? DBNull.Value : credential);

        return (Guid)command.ExecuteScalar()!;
    }

    /// <summary>A browser: it keeps cookies and does not follow a redirect by itself.</summary>
    private HttpClient Browser() =>
        _app!.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    private static async Task<List<SignInCompany>> CompaniesAt(HttpClient browser, string host)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "auth/companies");
        request.Headers.Host = host;
        var response = await browser.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<List<SignInCompany>>())!;
    }

    private async Task<HttpClient> SignedIn(string company, string ticket)
    {
        var browser = Browser();
        var response = await browser.GetAsync($"auth/ticket/{company}?ticket={ticket}");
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

    /// <summary>
    /// A client of the test's own, which Ben manages, so that editing it disturbs no other test.
    /// </summary>
    private async Task<string> Scratch(params string[] domains)
    {
        var handle = $"scratch-{Guid.NewGuid():N}";
        var admin = new ClientAdmin(_database.Database!.ConnectionString);
        admin.AddClient(handle, "Scratch");

        foreach (var domain in domains)
            admin.AddDomain(handle, domain);

        _operators.Companies["globex"].Managers[handle] = ["ben@example.org"];
        return handle;
    }

    private static async Task<OperatorDispatch> Changed(HttpClient browser, string path)
    {
        var response = await Act(browser, path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<OperatorDispatch>())!;
    }

    private async Task<Guid> FirstDelivery(Guid dispatchId)
    {
        var ana = await SignedIn("acme", "ticket-ana");
        var page = await ana.GetFromJsonAsync<OperatorDeliveryPage>($"operator/dispatches/{dispatchId}/deliveries");
        return page!.Items[0].DeliveryId;
    }

    private async Task<DispatchResponse> Submit(string key, string name, string label)
    {
        // Each call is a new dispatch, so the name gets a part of its own.
        name = $"manager-{name}-{Guid.NewGuid():N}";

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
