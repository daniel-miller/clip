using System.Net;
using System.Net.Http.Json;

using Clip.Api.Clients;
using Clip.Api.Delivering;
using Clip.Api.Dispatches;
using Clip.Api.Mail;
using Clip.Api.Operators;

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
            services.AddSingleton(new CourierSettings());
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
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.GetAsync("operator/shredded")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.GetAsync("operator/shredded/anything.html")).StatusCode);

        var ana = await SignedIn("acme", "ticket-ana");
        Assert.True((await ana.GetFromJsonAsync<List<OperatorClient>>("operator/clients"))!.Count >= 2);
        Assert.Equal(HttpStatusCode.OK, (await ana.GetAsync("operator/couriers")).StatusCode);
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

    // ── Helpers ──────────────────────────────────────────────────────────────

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
