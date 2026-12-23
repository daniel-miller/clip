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

/// <summary>A broker that knows a few tickets.</summary>
internal sealed class FakeTicketRedeemer : ITicketRedeemer
{
    public Task<string?> RedeemAsync(string ticket, CancellationToken ct = default) =>
        Task.FromResult(ticket switch
        {
            "ticket-ana" => "ana@example.org",
            "ticket-ben" => "ben@example.org",
            "ticket-stranger" => "stranger@example.org",
            _ => null
        });
}

/// <summary>
/// Signing in and what an operator can read: the real endpoints and reader against a real
/// database, with the broker stood in for. Each test is a no-op on a machine without Postgres.
/// </summary>
public sealed class OperatorEndpointTests : IClassFixture<ClipApiFactory>, IClassFixture<DispatchDatabase>
{
    private const string Secret = "a-session-secret-of-at-least-32-characters";

    private readonly DispatchDatabase _database;
    private readonly TestClock _clock = new();
    private readonly FakeCourier _courier = new();
    private readonly WorkerSettings _worker = new() { BatchSize = 10, Concurrency = 2, ImmediateMax = 0 };
    private readonly OperatorSettings _operators = new()
    {
        Allowed = ["Ana@Example.org"],
        SessionSecret = Secret,
        HomeUrl = "/home",
        Broker =
        {
            BaseUrl = "https://idp.example.org", Company = "acme", Audience = "clip-test",
            ClientSecret = "broker-secret", ReturnUrl = "https://clip.example.org/api/auth/ticket"
        }
    };
    private readonly CourierSettings _couriers = new()
    {
        Active = "mailgun",
        AllowedRecipients = ["@example.org"],
        AlwaysDeliver =
        [
            new AlwaysDeliverRule { Client = "mailer", Tag = " password-reset " },
            new AlwaysDeliverRule { Client = "learning", Tag = "enrolment" }
        ],
        Mailgun =
        {
            WebhookSigningKey = MailgunWebhook.Key,
            Domains = [new MailgunDomainSettings { Domain = "mg.globex.example", ApiKey = "key-never-returned" }]
        }
    };
    private readonly WebApplicationFactory<Program>? _app;

    public OperatorEndpointTests(ClipApiFactory factory, DispatchDatabase database)
    {
        _database = database;
        if (database.DataSource is null) return;

        using (var clean = database.DataSource.CreateCommand(
            "update public.delivery set delivery_status = 'cancelled' where delivery_status in ('pending', 'sending')"))
            clean.ExecuteNonQuery();

        _app = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IClientKeyStore>(new FakeClientKeyStore(Signed(database.MailerId)));
            services.AddSingleton(database.DataSource);
            services.AddSingleton<TimeProvider>(_clock);
            services.AddSingleton<ICourierSource>(_courier);
            services.AddSingleton(_worker);
            services.AddSingleton(_operators);
            services.AddSingleton(_couriers);
            services.AddSingleton<ITicketRedeemer>(new FakeTicketRedeemer());
        }));
    }

    private bool NoDatabase => _database.DataSource is null;

    // ── Signing in ───────────────────────────────────────────────────────────

    [Fact]
    public async Task Signing_in_sends_the_browser_to_the_broker()
    {
        if (NoDatabase) return;
        var response = await Browser().GetAsync("auth/sign-in");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(
            "https://idp.example.org/saml/acme/login?return="
            + Uri.EscapeDataString("https://clip.example.org/api/auth/ticket"),
            response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task A_good_ticket_begins_a_session_and_lands_on_the_web_app()
    {
        if (NoDatabase) return;
        var browser = Browser();

        var response = await browser.GetAsync("auth/ticket?ticket=ticket-ana");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/home", response.Headers.Location!.OriginalString);

        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith(OperatorSession.CookieName + "=", cookie);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);

        var session = await browser.GetFromJsonAsync<SessionResponse>("auth/session");
        Assert.Equal("ana@example.org", session!.Email);
        Assert.True(session.IsOperator);
    }

    [Fact]
    public async Task A_bad_ticket_begins_nothing()
    {
        if (NoDatabase) return;
        var browser = Browser();

        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("auth/ticket?ticket=made-up")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.GetAsync("auth/ticket")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("auth/session")).StatusCode);
    }

    [Fact]
    public async Task Someone_who_is_not_an_operator_is_signed_in_and_refused()
    {
        if (NoDatabase) return;
        var browser = Browser();
        await browser.GetAsync("auth/ticket?ticket=ticket-stranger");

        var session = await browser.GetFromJsonAsync<SessionResponse>("auth/session");
        Assert.Equal("stranger@example.org", session!.Email);
        Assert.False(session.IsOperator);

        Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync("operator/dispatches")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync("operator/couriers")).StatusCode);
    }

    [Fact]
    public async Task Nobody_signed_in_is_unauthorized()
    {
        if (NoDatabase) return;

        Assert.Equal(HttpStatusCode.Unauthorized, (await Browser().GetAsync("operator/dispatches")).StatusCode);
    }

    [Fact]
    public async Task An_operator_removed_from_the_list_loses_access_at_once()
    {
        if (NoDatabase) return;
        var browser = await SignedIn();
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("operator/clients")).StatusCode);

        _operators.Allowed.Clear();

        Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync("operator/clients")).StatusCode);
    }

    [Fact]
    public async Task A_session_runs_out()
    {
        if (NoDatabase) return;
        var browser = await SignedIn();

        _clock.Advance(TimeSpan.FromHours(_operators.SessionHours));

        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("operator/clients")).StatusCode);
    }

    [Fact]
    public async Task Signing_out_ends_the_session()
    {
        if (NoDatabase) return;
        var browser = await SignedIn();

        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("auth/sign-out", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("auth/session")).StatusCode);
    }

    [Fact]
    public async Task The_two_kinds_of_caller_do_not_open_each_others_doors()
    {
        if (NoDatabase) return;

        // A client key reads no operator page.
        var machine = _app!.CreateClient();
        machine.DefaultRequestHeaders.Authorization = TestClients.Bearer();
        Assert.Equal(HttpStatusCode.Unauthorized, (await machine.GetAsync("operator/dispatches")).StatusCode);

        // An operator's session submits no mail.
        var browser = await SignedIn();
        var submitted = await browser.PostAsJsonAsync("dispatches", DispatchValidatorTests.Valid());
        Assert.Equal(HttpStatusCode.Unauthorized, submitted.StatusCode);
    }

    // ── Reading ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task An_operator_sees_a_clients_dispatch_and_its_deliveries()
    {
        if (NoDatabase) return;
        var dispatch = await Submit("seen", "Seen by an operator");
        await _app!.Services.GetRequiredService<DeliveryPump>().RunOnceAsync();
        var browser = await SignedIn();

        var page = await browser.GetFromJsonAsync<OperatorDispatchPage>("operator/dispatches?search=by%20an%20oper");
        var listed = Assert.Single(page!.Items);
        Assert.Equal(dispatch.DispatchId, listed.DispatchId);
        Assert.Equal("mailer", listed.ClientHandle);
        Assert.Equal("Seen by an operator", listed.Label);
        Assert.Equal(new Dictionary<string, int> { ["queued"] = 2 }, listed.Deliveries);

        // A person arriving from Mailer with a mailout id finds the dispatch by that id.
        var byId = await browser.GetFromJsonAsync<OperatorDispatchPage>(
            $"operator/dispatches?search={dispatch.DispatchId.ToString()[..13].ToUpperInvariant()}");
        Assert.Equal(dispatch.DispatchId, Assert.Single(byId!.Items).DispatchId);

        var one = await browser.GetFromJsonAsync<OperatorDispatch>($"operator/dispatches/{dispatch.DispatchId}");
        Assert.Equal(DispatchState.Completed, one!.State);

        var deliveries = await browser.GetFromJsonAsync<OperatorDeliveryPage>(
            $"operator/dispatches/{dispatch.DispatchId}/deliveries?address=person2");
        var delivery = Assert.Single(deliveries!.Items);
        Assert.Equal("person2@example.org", delivery.Address);
        Assert.Equal(DeliveryStatus.Queued, delivery.Status);

        // What the courier went on to report shows against the delivery.
        var reported = await _app.CreateClient().PostAsync(
            "couriers/mailgun/events",
            new StringContent(MailgunWebhook.Body(
                "failed", _clock.Now, delivery.DeliveryId, recipient: "person2@example.org",
                severity: "permanent", deliveryStatus: new { code = 550, message = "No such user" })));
        Assert.Equal(HttpStatusCode.OK, reported.StatusCode);

        var events = await browser.GetFromJsonAsync<List<OperatorEvent>>(
            $"operator/deliveries/{delivery.DeliveryId}/events");
        var seen = Assert.Single(events!);
        Assert.Equal("failed", seen.Type);
        Assert.Equal("550", seen.Code);
        Assert.Equal("No such user", seen.Reason);
    }

    [Fact]
    public async Task Dispatches_are_read_newest_first_a_numbered_page_at_a_time()
    {
        if (NoDatabase) return;
        foreach (var name in new[] { "page-a", "page-b", "page-c" })
            await Submit(name, "Paged " + name);
        var browser = await SignedIn();

        var first = await browser.GetFromJsonAsync<OperatorDispatchPage>(
            "operator/dispatches?search=Paged&pageSize=2");
        Assert.Equal(["Paged page-c", "Paged page-b"], first!.Items.Select(x => x.Label));
        Assert.Equal(3, first.Total);
        Assert.Equal(1, first.Page);
        Assert.Equal(2, first.PageSize);

        var second = await browser.GetFromJsonAsync<OperatorDispatchPage>(
            "operator/dispatches?search=Paged&pageSize=2&page=2");
        Assert.Equal(["Paged page-a"], second!.Items.Select(x => x.Label));
        Assert.Equal(3, second.Total);

        // Past the last page is empty, and still says how many there are.
        var past = await browser.GetFromJsonAsync<OperatorDispatchPage>(
            "operator/dispatches?search=Paged&pageSize=2&page=9");
        Assert.Empty(past!.Items);
        Assert.Equal(3, past.Total);

        var none = await browser.GetFromJsonAsync<OperatorDispatchPage>("operator/dispatches?search=Paged&state=held");
        Assert.Empty(none!.Items);
        Assert.Equal(0, none.Total);
    }

    [Fact]
    public async Task A_dispatch_s_deliveries_are_read_in_order_a_numbered_page_at_a_time()
    {
        if (NoDatabase) return;
        var dispatch = await Submit("deliveries-paged", "Deliveries by the page", recipients: 3);
        var browser = await SignedIn();
        var url = $"operator/dispatches/{dispatch.DispatchId}/deliveries";

        var first = await browser.GetFromJsonAsync<OperatorDeliveryPage>($"{url}?pageSize=2");
        Assert.Equal(["person1@example.org", "person2@example.org"], first!.Items.Select(x => x.Address));
        Assert.Equal(3, first.Total);
        Assert.Equal(1, first.Page);
        Assert.Equal(2, first.PageSize);

        var second = await browser.GetFromJsonAsync<OperatorDeliveryPage>($"{url}?pageSize=2&page=2");
        Assert.Equal(["person3@example.org"], second!.Items.Select(x => x.Address));
        Assert.Equal(3, second.Total);

        // Past the last page is empty, and still says how many there are.
        var past = await browser.GetFromJsonAsync<OperatorDeliveryPage>($"{url}?pageSize=2&page=9");
        Assert.Empty(past!.Items);
        Assert.Equal(3, past.Total);

        // The total is of what the filter keeps, not of the whole dispatch.
        var filtered = await browser.GetFromJsonAsync<OperatorDeliveryPage>($"{url}?address=person3");
        Assert.Equal("person3@example.org", Assert.Single(filtered!.Items).Address);
        Assert.Equal(1, filtered.Total);
    }

    [Fact]
    public async Task An_unknown_state_or_dispatch_is_refused()
    {
        if (NoDatabase) return;
        var browser = await SignedIn();

        Assert.Equal(HttpStatusCode.BadRequest, (await browser.GetAsync("operator/dispatches?state=lost")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync($"operator/dispatches/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await browser.GetAsync($"operator/dispatches/{Guid.NewGuid()}/deliveries")).StatusCode);
    }

    [Fact]
    public async Task The_couriers_page_names_what_is_set_and_returns_no_key()
    {
        if (NoDatabase) return;
        var browser = await SignedIn();

        var text = await browser.GetStringAsync("operator/couriers");
        Assert.DoesNotContain("key-never-returned", text);
        Assert.DoesNotContain(MailgunWebhook.Key, text);

        var couriers = await browser.GetFromJsonAsync<CouriersResponse>("operator/couriers");
        Assert.Equal("mailgun", couriers!.Active);
        Assert.Equal(["mg.globex.example"], couriers.MailgunDomains);
        Assert.True(couriers.ReceivesEvents);
        Assert.Equal(["@example.org"], couriers.AllowedRecipients);
        Assert.Equal(
            ["learning enrolment", "mailer password-reset"],
            couriers.AlwaysDeliver.Select(x => $"{x.Client} {x.Tag}"));
    }

    [Fact]
    public async Task An_operator_reads_the_message_a_delivery_carries()
    {
        if (NoDatabase) return;
        var dispatch = await Submit("worded", "Worded");
        var browser = await SignedIn();
        var deliveries = await browser.GetFromJsonAsync<OperatorDeliveryPage>(
            $"operator/dispatches/{dispatch.DispatchId}/deliveries");

        var message = await browser.GetFromJsonAsync<OperatorMessage>(
            $"operator/deliveries/{deliveries!.Items[0].DeliveryId}/message");

        var sent = DispatchValidatorTests.Valid();
        Assert.Equal("person1@example.org", message!.ToAddress);
        Assert.Equal(sent.Sender!.FromAddress, message.FromAddress);
        Assert.Equal(sent.Subject, message.Subject);
        Assert.Equal(sent.Html, message.Html);
        Assert.Null(message.SweptAt);

        Assert.Equal(
            HttpStatusCode.NotFound,
            (await browser.GetAsync($"operator/deliveries/{Guid.NewGuid()}/message")).StatusCode);
    }

    [Fact]
    public async Task Shredded_mail_is_listed_and_read_and_only_by_a_name_the_shredder_wrote()
    {
        if (NoDatabase) return;
        var folder = Path.Combine(Path.GetTempPath(), "clip-shredded-" + Guid.NewGuid().ToString("N"));
        _couriers.Shredder.Path = folder;

        try
        {
            var deliveryId = Guid.NewGuid();
            var courier = new ShredderCourier(
                _couriers.Shredder.ToOptions(),
                Microsoft.Extensions.Logging.Abstractions.NullLogger<ShredderCourier>.Instance);

            await courier.SendAsync(new CourierMessage
            {
                DeliveryId = deliveryId,
                Domain = "mg.globex.example",
                From = "Clip <clip@mg.globex.example>",
                To = "person1@example.org",
                Subject = "Shredded -- on purpose",
                Html = "<p>Never sent</p>"
            });

            // A file beside them that the shredder did not write is neither listed nor read.
            File.WriteAllText(Path.Combine(folder, "secrets.html"), "not mail");

            var browser = await SignedIn();

            var list = await browser.GetFromJsonAsync<ShreddedListResponse>("operator/shredded");
            Assert.True(list!.IsWriting);
            var item = Assert.Single(list.Items);
            Assert.Equal(deliveryId, item.DeliveryId);
            Assert.Equal("person1@example.org", item.To);
            Assert.Equal("Shredded - - on purpose", item.Subject);

            var file = await browser.GetFromJsonAsync<ShreddedFileResponse>($"operator/shredded/{item.Name}");
            Assert.Contains("<p>Never sent</p>", file!.Html);

            Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("operator/shredded/secrets.html")).StatusCode);
            Assert.Equal(
                HttpStatusCode.NotFound,
                (await browser.GetAsync("operator/shredded/..%2F..%2Fappsettings.json")).StatusCode);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task Shredded_mail_names_its_client_and_dispatch_where_Clip_has_the_delivery()
    {
        if (NoDatabase) return;
        var folder = Path.Combine(Path.GetTempPath(), "clip-shredded-" + Guid.NewGuid().ToString("N"));
        _couriers.Shredder.Path = folder;

        try
        {
            var dispatch = await Submit("shredded", "Shredded and found");
            var deliveryId = TestIds.Delivery("operator-shredded", 1);

            var courier = new ShredderCourier(
                _couriers.Shredder.ToOptions(),
                Microsoft.Extensions.Logging.Abstractions.NullLogger<ShredderCourier>.Instance);

            // One Clip has, one it no longer has, and a courier test, which is no delivery.
            foreach (var id in new[] { deliveryId, Guid.NewGuid(), Guid.Empty })
                await courier.SendAsync(new CourierMessage
                {
                    DeliveryId = id,
                    Domain = "mg.globex.example",
                    From = "Clip <clip@mg.globex.example>",
                    To = "person1@example.org",
                    Subject = "Shredded",
                    Html = "<p>Never sent</p>"
                });

            var browser = await SignedIn();
            var list = await browser.GetFromJsonAsync<ShreddedListResponse>("operator/shredded");

            Assert.Equal(3, list!.Items.Count);
            var found = Assert.Single(list.Items, x => x.DeliveryId == deliveryId);
            Assert.Equal(dispatch.DispatchId, found.DispatchId);
            Assert.False(string.IsNullOrEmpty(found.Client));
            Assert.All(
                list.Items.Where(x => x.DeliveryId != deliveryId),
                x =>
                {
                    Assert.Null(x.DispatchId);
                    Assert.Null(x.Client);
                });
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task Clients_are_listed_with_their_domains()
    {
        if (NoDatabase) return;
        var browser = await SignedIn();

        var clients = (await browser.GetFromJsonAsync<List<OperatorClient>>("operator/clients"))!;

        Assert.Equal(["learning", "mailer"], clients.Select(x => x.Handle));
        Assert.All(clients, x => Assert.True(x.IsEnabled));
    }

    [Fact]
    public async Task The_dashboard_counts_the_window_s_mail_and_what_is_waiting_now()
    {
        if (NoDatabase) return;
        var browser = await SignedIn();
        var before = (await browser.GetFromJsonAsync<OperatorDashboard>("operator/dashboard"))!;

        await Submit("dashboard", "Counted on the dashboard", recipients: 3);

        // Submitted and not yet sent: counted in the window, and waiting now.
        var waiting = (await browser.GetFromJsonAsync<OperatorDashboard>("operator/dashboard"))!;
        Assert.Equal(1, waiting.Days);
        Assert.Equal(before.Dispatches + 1, waiting.Dispatches);
        Assert.Equal(before.Messages + 3, waiting.Messages);
        Assert.Equal(before.Waiting + 3, waiting.Waiting);
        Assert.NotNull(waiting.OldestDueAt);

        await _app!.Services.GetRequiredService<DeliveryPump>().RunOnceAsync();

        // Sent: still counted in the window, by what became of it, and no longer waiting.
        var sent = (await browser.GetFromJsonAsync<OperatorDashboard>("operator/dashboard?days=7"))!;
        Assert.Equal(7, sent.Days);
        Assert.Equal(before.Waiting, sent.Waiting);
        Assert.NotNull(sent.LastSentAt);
        Assert.Equal(sent.Messages, sent.Deliveries.Values.Sum());

        var mailer = Assert.Single(sent.Clients, x => x.Handle == "mailer");
        Assert.True(mailer.Deliveries.GetValueOrDefault(DeliveryStatus.Queued) >= 3);

        Assert.Equal(HttpStatusCode.BadRequest, (await browser.GetAsync("operator/dashboard?days=0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.GetAsync("operator/dashboard?days=91")).StatusCode);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private static ClientKeyRecord Signed(Guid clientId)
    {
        var record = TestClients.Mailer();
        record.ClientId = clientId;
        return record;
    }

    /// <summary>A browser: it keeps cookies and does not follow a redirect by itself.</summary>
    private HttpClient Browser() =>
        _app!.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    private async Task<HttpClient> SignedIn()
    {
        var browser = Browser();
        var response = await browser.GetAsync("auth/ticket?ticket=ticket-ana");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return browser;
    }

    private async Task<DispatchResponse> Submit(string name, string label, int recipients = 2)
    {
        name = "operator-" + name;

        var request = DispatchValidatorTests.Valid(name);
        request.Label = label;
        request.Recipients =
        [
            .. Enumerable.Range(1, recipients).Select(n => new RecipientRequest
            {
                DeliveryId = TestIds.Delivery(name, n),
                To = $"person{n}@example.org"
            })
        ];

        var client = _app!.CreateClient();
        client.DefaultRequestHeaders.Authorization = TestClients.Bearer();

        var response = await client.PostAsJsonAsync("dispatches", request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DispatchResponse>())!;
    }
}
