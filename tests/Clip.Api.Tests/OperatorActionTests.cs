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
/// What an operator can change: hold, release, cancel and retry, through the real endpoints
/// against a real database. Each test is a no-op on a machine without Postgres.
/// </summary>
public sealed class OperatorActionTests : IClassFixture<ClipApiFactory>, IClassFixture<DispatchDatabase>
{
    private readonly DispatchDatabase _database;
    private readonly TestClock _clock = new();
    private readonly FakeCourier _courier = new();
    private readonly WorkerSettings _worker = new() { BatchSize = 10, Concurrency = 2, ImmediateMax = 0 };
    private readonly OperatorSettings _operators = new()
    {
        Allowed = ["ana@example.org"],
        SessionSecret = "a-session-secret-of-at-least-32-characters",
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
        Mailgun =
        {
            WebhookSigningKey = MailgunWebhook.Key,
            Domains = [new MailgunDomainSettings { Domain = "mg.globex.example", ApiKey = "key" }]
        }
    };
    private readonly WebApplicationFactory<Program>? _app;

    public OperatorActionTests(ClipApiFactory factory, DispatchDatabase database)
    {
        _database = database;
        if (database.DataSource is null) return;

        using (var clean = database.DataSource.CreateCommand(
            "update public.delivery set delivery_status = 'cancelled' where delivery_status in ('pending', 'sending')"))
            clean.ExecuteNonQuery();

        var mailer = TestClients.Mailer();
        mailer.ClientId = database.MailerId;

        _app = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IClientKeyStore>(new FakeClientKeyStore(mailer));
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

    // ── Who may ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task Only_an_operator_using_the_web_app_changes_anything()
    {
        if (NoDatabase) return;
        var dispatch = await Submit("guarded");
        var path = $"operator/dispatches/{dispatch.DispatchId}/cancel";

        // Nobody signed in.
        Assert.Equal(HttpStatusCode.Unauthorized, (await Browser().PostAsync(path, null)).StatusCode);

        // A client's key.
        var machine = _app!.CreateClient();
        machine.DefaultRequestHeaders.Authorization = TestClients.Bearer();
        machine.DefaultRequestHeaders.Add(FromTheWebAppAttribute.Header, "1");
        Assert.Equal(HttpStatusCode.Unauthorized, (await machine.PostAsync(path, null)).StatusCode);

        // Signed in, and not an operator.
        var stranger = Browser();
        await stranger.GetAsync("auth/ticket?ticket=ticket-stranger");
        stranger.DefaultRequestHeaders.Add(FromTheWebAppAttribute.Header, "1");
        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.PostAsync(path, null)).StatusCode);

        // An operator's cookie on a request some other page made.
        var forged = Browser();
        await forged.GetAsync("auth/ticket?ticket=ticket-ana");
        Assert.Equal(HttpStatusCode.BadRequest, (await forged.PostAsync(path, null)).StatusCode);

        var untouched = await (await SignedIn()).GetFromJsonAsync<OperatorDispatch>(
            $"operator/dispatches/{dispatch.DispatchId}");
        Assert.Equal(DispatchState.Ready, untouched!.State);
    }

    // ── Hold and release ─────────────────────────────────────────────────────

    [Fact]
    public async Task A_held_dispatch_sends_nothing_until_it_is_released()
    {
        if (NoDatabase) return;
        var dispatch = await Submit("held");
        var browser = await SignedIn();

        var held = await Post<OperatorDispatch>(browser, $"operator/dispatches/{dispatch.DispatchId}/hold");
        Assert.Equal(DispatchState.Held, held.State);
        Assert.Equal("operator/ana@example.org", held.HeldBy);

        await Pump().RunOnceAsync();
        Assert.Empty(_courier.Sent);

        // Asked twice, the second changes nothing and is not an error.
        var again = await browser.PostAsync($"operator/dispatches/{dispatch.DispatchId}/hold", null);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);

        var released = await Post<OperatorDispatch>(browser, $"operator/dispatches/{dispatch.DispatchId}/release");
        Assert.Equal(DispatchState.Ready, released.State);

        await Pump().RunOnceAsync();
        Assert.Equal(2, _courier.Sent.Count);
    }

    [Fact]
    public async Task A_dispatch_that_is_not_held_cannot_be_released()
    {
        if (NoDatabase) return;
        var dispatch = await Submit("not-held");
        await Pump().RunOnceAsync();
        var browser = await SignedIn();

        var response = await browser.PostAsync($"operator/dispatches/{dispatch.DispatchId}/release", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("completed", await response.Content.ReadAsStringAsync());

        Assert.Equal(
            HttpStatusCode.NotFound,
            (await browser.PostAsync($"operator/dispatches/{Guid.NewGuid()}/release", null)).StatusCode);
    }

    // ── Cancel ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task Cancelling_a_dispatch_stops_everything_still_waiting()
    {
        if (NoDatabase) return;
        var dispatch = await Submit("cancelled");
        var browser = await SignedIn();

        var cancelled = await Post<OperatorDispatch>(browser, $"operator/dispatches/{dispatch.DispatchId}/cancel");

        Assert.Equal(DispatchState.Cancelled, cancelled.State);
        Assert.Equal("operator/ana@example.org", cancelled.CancelledBy);
        Assert.Equal(new Dictionary<string, int> { ["cancelled"] = 2 }, cancelled.Deliveries);

        await Pump().RunOnceAsync();
        Assert.Empty(_courier.Sent);

        // A cancelled dispatch stays cancelled.
        Assert.Equal(
            HttpStatusCode.OK,
            (await browser.PostAsync($"operator/dispatches/{dispatch.DispatchId}/cancel", null)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Conflict,
            (await browser.PostAsync($"operator/dispatches/{dispatch.DispatchId}/hold", null)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Conflict,
            (await browser.PostAsync($"operator/dispatches/{dispatch.DispatchId}/retry", null)).StatusCode);
    }

    [Fact]
    public async Task One_recipient_is_cancelled_and_the_rest_are_sent()
    {
        if (NoDatabase) return;
        var dispatch = await Submit("one-cancelled");
        var browser = await SignedIn();
        var deliveries = await Deliveries(browser, dispatch.DispatchId);

        var cancelled = await Post<OperatorDelivery>(
            browser, $"operator/deliveries/{deliveries[0].DeliveryId}/cancel");
        Assert.Equal(DeliveryStatus.Cancelled, cancelled.Status);

        await Pump().RunOnceAsync();
        Assert.Equal("person2@example.org", Assert.Single(_courier.Sent).To);

        // Too late for the one that went.
        var late = await browser.PostAsync($"operator/deliveries/{deliveries[1].DeliveryId}/cancel", null);
        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
        Assert.Contains("queued", await late.Content.ReadAsStringAsync());

        Assert.Equal(
            HttpStatusCode.NotFound,
            (await browser.PostAsync($"operator/deliveries/{Guid.NewGuid()}/cancel", null)).StatusCode);
    }

    [Fact]
    public async Task Cancelling_the_last_waiting_recipient_completes_the_dispatch()
    {
        if (NoDatabase) return;
        var dispatch = await Submit("last-cancelled");
        var browser = await SignedIn();

        foreach (var delivery in await Deliveries(browser, dispatch.DispatchId))
            await Post<OperatorDelivery>(browser, $"operator/deliveries/{delivery.DeliveryId}/cancel");

        var after = await browser.GetFromJsonAsync<OperatorDispatch>($"operator/dispatches/{dispatch.DispatchId}");
        Assert.Equal(DispatchState.Completed, after!.State);
    }

    // ── Retry ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_rejected_recipient_is_sent_again_and_its_dispatch_reopens()
    {
        if (NoDatabase) return;
        var dispatch = await Submit("retried");
        _courier.Answer = message => message.To.Contains("person1")
            ? CourierResult.Refused("401 Forbidden")
            : CourierResult.Queued($"<{message.DeliveryId:N}@fake>");
        await Pump().RunOnceAsync();

        var browser = await SignedIn();
        var rejected = (await Deliveries(browser, dispatch.DispatchId))[0];
        Assert.Equal(DeliveryStatus.Rejected, rejected.Status);

        _courier.Answer = message => CourierResult.Queued($"<{message.DeliveryId:N}@second>");
        var retried = await Post<OperatorDelivery>(browser, $"operator/deliveries/{rejected.DeliveryId}/retry");

        Assert.Equal(DeliveryStatus.Pending, retried.Status);
        Assert.Equal(0, retried.Attempts);
        Assert.Null(retried.Error);

        var reopened = await browser.GetFromJsonAsync<OperatorDispatch>($"operator/dispatches/{dispatch.DispatchId}");
        Assert.Equal(DispatchState.Ready, reopened!.State);
        Assert.Null(reopened.CompletedAt);

        await Pump().RunOnceAsync();

        var after = await Deliveries(browser, dispatch.DispatchId);
        Assert.All(after, x => Assert.Equal(DeliveryStatus.Queued, x.Status));
        Assert.EndsWith("@second>", after[0].CourierMessageId);
        Assert.Equal(3, _courier.Sent.Count);

        var done = await browser.GetFromJsonAsync<OperatorDispatch>($"operator/dispatches/{dispatch.DispatchId}");
        Assert.Equal(DispatchState.Completed, done!.State);

        // Mail that went is not sent a second time.
        var sent = await browser.PostAsync($"operator/deliveries/{after[1].DeliveryId}/retry", null);
        Assert.Equal(HttpStatusCode.Conflict, sent.StatusCode);
    }

    [Fact]
    public async Task Retrying_a_dispatch_leaves_bounced_mail_alone()
    {
        if (NoDatabase) return;
        var dispatch = await Submit("retried-whole");
        _courier.Answer = message => message.To.Contains("person1")
            ? CourierResult.Refused("401 Forbidden")
            : CourierResult.Queued($"<{message.DeliveryId:N}@fake>") with
            {
                Reason = new DeliveryReason(DeliveryReason.AllowedRecipient, "@example.org"),
                RemovedCopies = ["boss@real-customer.example"]
            };
        await Pump().RunOnceAsync();

        var browser = await SignedIn();
        var deliveries = await Deliveries(browser, dispatch.DispatchId);
        Assert.Equal("@example.org", deliveries[1].ReasonDetail);
        Assert.Equal(["boss@real-customer.example"], deliveries[1].RemovedCopies);

        // The second was taken by the courier and then bounced.
        var bounced = await _app!.CreateClient().PostAsync(
            "couriers/mailgun/events",
            new StringContent(MailgunWebhook.Body(
                "failed", _clock.Now, deliveries[1].DeliveryId, recipient: "person2@example.org",
                severity: "permanent", deliveryStatus: new { code = 550, message = "No such user" })));
        Assert.Equal(HttpStatusCode.OK, bounced.StatusCode);

        _courier.Answer = message => CourierResult.Queued($"<{message.DeliveryId:N}@second>");
        var retry = await Post<RetryResponse>(browser, $"operator/dispatches/{dispatch.DispatchId}/retry");

        Assert.Equal(1, retry.Retried);
        Assert.Equal(DispatchState.Ready, retry.Dispatch!.State);
        Assert.Equal(
            new Dictionary<string, int> { ["pending"] = 1, ["failed"] = 1 }, retry.Dispatch.Deliveries);

        // With nothing left that qualifies, a second retry says so and changes nothing.
        await Pump().RunOnceAsync();
        var nothing = await Post<RetryResponse>(browser, $"operator/dispatches/{dispatch.DispatchId}/retry");
        Assert.Equal(0, nothing.Retried);
        Assert.Equal(DispatchState.Completed, nothing.Dispatch!.State);

        // The bounce can still be sent again by itself.
        var one = await Post<OperatorDelivery>(browser, $"operator/deliveries/{deliveries[1].DeliveryId}/retry");
        Assert.Equal(DeliveryStatus.Pending, one.Status);
        Assert.Null(one.SentAt);
        Assert.Null(one.SettledAt);

        // Why it was sent the first time says nothing about the next: Clip decides again.
        Assert.Null(one.Reason);
        Assert.Null(one.ReasonDetail);
        Assert.Empty(one.RemovedCopies);
    }

    [Fact]
    public async Task Nothing_is_retried_once_the_bodies_are_gone()
    {
        if (NoDatabase) return;
        var dispatch = await Submit("swept");
        _courier.Answer = _ => CourierResult.Refused("401 Forbidden");
        await Pump().RunOnceAsync();

        await using (var sweep = _database.DataSource!.CreateCommand(
            "update public.dispatch set dispatch_swept_at = now() where dispatch_id = $1"))
        {
            sweep.Parameters.AddWithValue(dispatch.DispatchId);
            await sweep.ExecuteNonQueryAsync();
        }

        var browser = await SignedIn();
        var deliveries = await Deliveries(browser, dispatch.DispatchId);

        var whole = await browser.PostAsync($"operator/dispatches/{dispatch.DispatchId}/retry", null);
        var one = await browser.PostAsync($"operator/deliveries/{deliveries[0].DeliveryId}/retry", null);

        Assert.Equal(HttpStatusCode.Conflict, whole.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, one.StatusCode);
        Assert.Contains("removed", await one.Content.ReadAsStringAsync());
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private DeliveryPump Pump() => _app!.Services.GetRequiredService<DeliveryPump>();

    private HttpClient Browser() =>
        _app!.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    /// <summary>An operator's browser on Clip's own web app.</summary>
    private async Task<HttpClient> SignedIn()
    {
        var browser = Browser();
        var response = await browser.GetAsync("auth/ticket?ticket=ticket-ana");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        browser.DefaultRequestHeaders.Add(FromTheWebAppAttribute.Header, "1");
        return browser;
    }

    private static async Task<T> Post<T>(HttpClient browser, string path)
    {
        var response = await browser.PostAsync(path, null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task<List<OperatorDelivery>> Deliveries(HttpClient browser, Guid dispatchId) =>
        (await browser.GetFromJsonAsync<OperatorDeliveryPage>($"operator/dispatches/{dispatchId}/deliveries"))!.Items;

    private async Task<DispatchResponse> Submit(string name)
    {
        var request = DispatchValidatorTests.Valid("action-" + name);
        request.Label = "Action " + name;
        request.Recipients =
        [
            new RecipientRequest { DeliveryId = TestIds.Delivery("action-" + name, 1), To = "person1@example.org" },
            new RecipientRequest { DeliveryId = TestIds.Delivery("action-" + name, 2), To = "person2@example.org" }
        ];

        var client = _app!.CreateClient();
        client.DefaultRequestHeaders.Authorization = TestClients.Bearer();

        var response = await client.PostAsJsonAsync("dispatches", request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DispatchResponse>())!;
    }
}
