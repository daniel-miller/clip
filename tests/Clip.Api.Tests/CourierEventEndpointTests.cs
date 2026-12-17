using System.Net;
using System.Net.Http.Json;
using System.Text;

using Clip.Api.Clients;
using Clip.Api.Delivering;
using Clip.Api.Dispatches;
using Clip.Api.Mail;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Clip.Api.Tests;

/// <summary>
/// Mailgun's delivery events as they arrive: the real endpoint, store and pump against a real
/// database, with the test's own clock and courier. Each test is a no-op on a machine without
/// Postgres.
/// </summary>
public sealed class CourierEventEndpointTests : IClassFixture<ClipApiFactory>, IClassFixture<DispatchDatabase>
{
    private const string Events = "couriers/mailgun/events";

    private readonly DispatchDatabase _database;
    private readonly TestClock _clock = new();
    private readonly FakeCourier _courier = new();
    private readonly WorkerSettings _settings = new() { BatchSize = 10, Concurrency = 2, ImmediateMax = 0 };
    private readonly CourierSettings _couriers = new()
    {
        Mailgun = { WebhookSigningKey = MailgunWebhook.Key }
    };
    private readonly WebApplicationFactory<Program>? _app;
    private readonly HttpClient? _client;
    private readonly HttpClient? _mailgun;

    public CourierEventEndpointTests(ClipApiFactory factory, DispatchDatabase database)
    {
        _database = database;
        if (database.DataSource is null) return;

        // Tests in this class share a database, and a pump claims whatever is due.
        Execute("update public.delivery set delivery_status = 'cancelled' where delivery_status in ('pending', 'sending')");

        _app = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IClientKeyStore>(new FakeClientKeyStore(Signed(database.MailerId)));
            services.AddSingleton(database.DataSource);
            services.AddSingleton<TimeProvider>(_clock);
            services.AddSingleton<ICourierSource>(_courier);
            services.AddSingleton(_settings);
            services.AddSingleton(_couriers);
        }));

        _client = _app.CreateClient();
        _client.DefaultRequestHeaders.Authorization = TestClients.Bearer();

        // Mailgun carries no client key.
        _mailgun = _app.CreateClient();
    }

    private bool NoDatabase => _database.DataSource is null;

    private DeliveryPump Pump => _app!.Services.GetRequiredService<DeliveryPump>();

    // ── Settling ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_delivered_event_moves_the_delivery_from_queued_to_delivered()
    {
        if (NoDatabase) return;
        var (dispatch, deliveries) = await Send("arrives");
        var first = deliveries[0];

        var answer = await Report(MailgunWebhook.Body("delivered", _clock.Now, first.DeliveryId));

        Assert.True(answer.Recorded);
        Assert.True(answer.Matched);
        Assert.Equal(DeliveryStatus.Delivered, answer.Settled);

        var after = await Deliveries(dispatch.DispatchId);
        Assert.Equal(DeliveryStatus.Delivered, after[0].Status);
        Assert.NotNull(after[0].SettledAt);
        Assert.Null(after[0].Error);
        Assert.Equal(DeliveryStatus.Queued, after[1].Status);
        Assert.Null(after[1].SettledAt);

        var read = await Read(dispatch.DispatchId);
        Assert.Equal(new Dictionary<string, int> { ["delivered"] = 1, ["queued"] = 1 }, read.Deliveries);
    }

    [Fact]
    public async Task A_replayed_event_is_refused_and_changes_nothing()
    {
        if (NoDatabase) return;
        var (dispatch, deliveries) = await Send("replayed");
        var body = MailgunWebhook.Body("delivered", _clock.Now, deliveries[0].DeliveryId);

        Assert.True((await Report(body)).Recorded);

        var again = await Report(body);
        Assert.False(again.Recorded);
        Assert.Null(again.Settled);

        Assert.Equal(1L, Scalar<long>(
            "select count(*) from public.delivery_event where delivery_id = $1", deliveries[0].DeliveryId));

        // The same request, held back until it is old, is not accepted at all.
        _clock.Advance(TimeSpan.FromMinutes(16));
        var late = await Post(body);
        Assert.Equal(HttpStatusCode.NotAcceptable, late.StatusCode);
        Assert.Equal(DeliveryStatus.Delivered, (await Deliveries(dispatch.DispatchId))[0].Status);
    }

    [Fact]
    public async Task A_permanent_failure_fails_the_delivery_with_the_mail_servers_reason()
    {
        if (NoDatabase) return;
        var (dispatch, deliveries) = await Send("bounces");

        var answer = await Report(MailgunWebhook.Body(
            "failed", _clock.Now, deliveries[0].DeliveryId, severity: "permanent",
            deliveryStatus: new { code = 550, message = "5.1.1 No such user" }));

        Assert.Equal(DeliveryStatus.Failed, answer.Settled);

        var after = (await Deliveries(dispatch.DispatchId))[0];
        Assert.Equal(DeliveryStatus.Failed, after.Status);
        Assert.Equal("550 5.1.1 No such user", after.Error);
        Assert.NotNull(after.SentAt);
        Assert.NotNull(after.SettledAt);
    }

    [Fact]
    public async Task A_temporary_failure_is_kept_and_leaves_the_delivery_queued()
    {
        if (NoDatabase) return;
        var (dispatch, deliveries) = await Send("deferred");

        var answer = await Report(MailgunWebhook.Body(
            "failed", _clock.Now, deliveries[0].DeliveryId, severity: "temporary"));

        Assert.True(answer.Recorded);
        Assert.True(answer.Matched);
        Assert.Null(answer.Settled);
        Assert.Equal(DeliveryStatus.Queued, (await Deliveries(dispatch.DispatchId))[0].Status);

        // The courier's final word still settles it afterwards.
        await Report(MailgunWebhook.Body("delivered", _clock.Now, deliveries[0].DeliveryId));
        Assert.Equal(DeliveryStatus.Delivered, (await Deliveries(dispatch.DispatchId))[0].Status);
    }

    [Fact]
    public async Task A_settled_delivery_is_not_settled_again()
    {
        if (NoDatabase) return;
        var (dispatch, deliveries) = await Send("settled-once");

        await Report(MailgunWebhook.Body(
            "failed", _clock.Now, deliveries[0].DeliveryId, severity: "permanent", reason: "bounce"));
        var second = await Report(MailgunWebhook.Body("delivered", _clock.Now, deliveries[0].DeliveryId));

        Assert.True(second.Recorded);
        Assert.Null(second.Settled);
        Assert.Equal(DeliveryStatus.Failed, (await Deliveries(dispatch.DispatchId))[0].Status);
    }

    [Fact]
    public async Task An_event_about_a_copy_does_not_settle_the_recipients_delivery()
    {
        if (NoDatabase) return;
        var (dispatch, deliveries) = await Send("copied");

        var answer = await Report(MailgunWebhook.Body(
            "delivered", _clock.Now, deliveries[0].DeliveryId, recipient: "manager@example.org"));

        Assert.True(answer.Matched);
        Assert.Null(answer.Settled);
        Assert.Equal(DeliveryStatus.Queued, (await Deliveries(dispatch.DispatchId))[0].Status);
    }

    [Fact]
    public async Task An_event_without_clips_variable_is_matched_by_the_message_id()
    {
        if (NoDatabase) return;
        var (dispatch, deliveries) = await Send("by-message-id");

        // Stored as the courier returned it, in angle brackets; reported without them.
        var bare = CourierEvents.Bare(deliveries[0].CourierMessageId);
        Assert.NotEqual(bare, deliveries[0].CourierMessageId);

        var answer = await Report(MailgunWebhook.Body("delivered", _clock.Now, messageId: bare));

        Assert.True(answer.Matched);
        Assert.Equal(DeliveryStatus.Delivered, answer.Settled);
        Assert.Equal(DeliveryStatus.Delivered, (await Deliveries(dispatch.DispatchId))[0].Status);
    }

    [Fact]
    public async Task An_event_about_mail_clip_never_sent_is_kept_with_no_delivery()
    {
        if (NoDatabase) return;
        var body = MailgunWebhook.Body(
            "delivered", _clock.Now, Guid.NewGuid(), messageId: "elsewhere@mg.example.org", token: "stranger-1",
            account: "acct-elsewhere", domain: "MG.Example.org");

        var answer = await Report(body);

        Assert.True(answer.Recorded);
        Assert.False(answer.Matched);
        Assert.Equal(1L, Scalar<long>(
            "select count(*) from public.delivery_event "
            + "where delivery_event_token = 'stranger-1' and delivery_id is null"));

        // Where it came from is kept beside it, so it can be listed by its source.
        Assert.Equal("acct-elsewhere mg.example.org", Scalar<string>(
            "select delivery_event_account || ' ' || delivery_event_domain from public.delivery_event "
            + "where delivery_event_token = 'stranger-1'"));

        // So are the sender's own variables, which outlive the payload.
        Assert.Equal(1L, Scalar<long>(
            "select count(*) from public.delivery_event "
            + "where delivery_event_token = 'stranger-1' and delivery_event_variables ? 'clip-delivery-id'"));
    }

    [Fact]
    public async Task A_report_that_overtakes_the_worker_settles_the_delivery_and_it_is_not_sent_again()
    {
        if (NoDatabase) return;
        var dispatch = await Submit("overtaken");
        var deliveryId = (await Deliveries(dispatch.DispatchId))[0].DeliveryId;

        // The worker claimed both and stopped before it stored the courier's answer.
        Execute(
            """
            update public.delivery
            set delivery_status = 'sending', delivery_attempt_count = 1,
                delivery_claimed_at = now(), delivery_claimed_by = 'gone'
            where dispatch_id = $1
            """, dispatch.DispatchId);

        var answer = await Report(MailgunWebhook.Body(
            "delivered", _clock.Now, deliveryId, messageId: "late@mg.example.org"));
        Assert.Equal(DeliveryStatus.Delivered, answer.Settled);

        // The reaper returns the other one, and only that one is sent.
        _clock.Advance(TimeSpan.FromMinutes(10));
        await Pump.ReleaseStaleAsync();
        await Pump.RunOnceAsync();

        var sent = Assert.Single(_courier.Sent);
        Assert.NotEqual(deliveryId, sent.DeliveryId);

        var after = await Deliveries(dispatch.DispatchId);
        Assert.Equal(DeliveryStatus.Delivered, after[0].Status);
        Assert.Equal("<late@mg.example.org>", after[0].CourierMessageId);
        Assert.Equal(DispatchState.Completed, (await Read(dispatch.DispatchId)).State);
    }

    [Fact]
    public async Task A_delivery_never_handed_to_the_courier_is_not_settled()
    {
        if (NoDatabase) return;
        var dispatch = await Submit("never-sent", sendAt: _clock.Now.AddHours(1));
        var deliveryId = (await Deliveries(dispatch.DispatchId))[0].DeliveryId;

        var answer = await Report(MailgunWebhook.Body("delivered", _clock.Now, deliveryId));

        Assert.True(answer.Matched);
        Assert.Null(answer.Settled);
        Assert.Equal(DeliveryStatus.Pending, (await Deliveries(dispatch.DispatchId))[0].Status);
    }

    // ── Refusing ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task An_unsigned_event_is_refused_and_nothing_is_stored()
    {
        if (NoDatabase) return;
        var (dispatch, deliveries) = await Send("forged");
        var body = MailgunWebhook.Body(
            "delivered", _clock.Now, deliveries[0].DeliveryId, token: "forged-1", key: "a-guess");

        var response = await Post(body);

        Assert.Equal(HttpStatusCode.NotAcceptable, response.StatusCode);
        Assert.Equal(0L, Scalar<long>(
            "select count(*) from public.delivery_event where delivery_event_token = 'forged-1'"));
        Assert.Equal(DeliveryStatus.Queued, (await Deliveries(dispatch.DispatchId))[0].Status);
    }

    [Fact]
    public async Task An_event_signed_by_a_second_account_is_taken_when_its_domain_names_the_key()
    {
        if (NoDatabase) return;
        var (dispatch, deliveries) = await Send("second account");
        var body = MailgunWebhook.Body(
            "delivered", _clock.Now, deliveries[0].DeliveryId, key: "the-other-accounts-key");

        // Until a domain names that account's key, its events are forgeries like any other.
        Assert.Equal(HttpStatusCode.NotAcceptable, (await Post(body)).StatusCode);

        _couriers.Mailgun.Domains.Add(new MailgunDomainSettings
        {
            Domain = "mail.elsewhere.example",
            ApiKey = "key-elsewhere",
            WebhookSigningKey = "the-other-accounts-key"
        });

        var answer = await Report(body);

        Assert.True(answer.Recorded);
        Assert.Equal(DeliveryStatus.Delivered, answer.Settled);

        // The first account's events are still taken.
        var first = await Report(MailgunWebhook.Body(
            "delivered", _clock.Now, deliveries[1].DeliveryId, recipient: "person2@example.org"));
        Assert.Equal(DeliveryStatus.Delivered, first.Settled);
        Assert.Equal(DeliveryStatus.Delivered, (await Deliveries(dispatch.DispatchId))[1].Status);
    }

    [Fact]
    public async Task Without_a_signing_key_every_event_is_turned_away_as_unavailable()
    {
        if (NoDatabase) return;
        _couriers.Mailgun.WebhookSigningKey = "";

        var response = await Post(MailgunWebhook.Body("delivered", _clock.Now, key: ""));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    // ── Retention ────────────────────────────────────────────────────────────

    [Fact]
    public async Task Sweeping_removes_the_payloads_and_the_events_nothing_matched()
    {
        if (NoDatabase) return;
        var (dispatch, deliveries) = await Send("swept");
        await Report(MailgunWebhook.Body("delivered", _clock.Now, deliveries[0].DeliveryId, token: "kept-1"));
        await Report(MailgunWebhook.Body("delivered", _clock.Now, Guid.NewGuid(), token: "stranger-2"));

        _clock.Advance(TimeSpan.FromDays(_settings.RetainDays + 1));
        await Pump.SweepAsync();

        Assert.Equal(1L, Scalar<long>(
            "select count(*) from public.delivery_event "
            + "where delivery_event_token = 'kept-1' and delivery_event_payload is null"));
        Assert.Equal(0L, Scalar<long>(
            "select count(*) from public.delivery_event "
            + "where delivery_event_token = 'stranger-2'"));
        Assert.Equal(DeliveryStatus.Delivered, (await Deliveries(dispatch.DispatchId))[0].Status);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private static ClientKeyRecord Signed(Guid clientId)
    {
        var record = TestClients.Mailer();
        record.ClientId = clientId;
        return record;
    }

    private async Task<DispatchResponse> Submit(string name, DateTimeOffset? sendAt = null)
    {
        name = "events-" + name;

        var request = DispatchValidatorTests.Valid(name);
        request.SendAt = sendAt?.ToString("O");
        request.Recipients =
        [
            new RecipientRequest { DeliveryId = TestIds.Delivery(name, 1), To = "person1@example.org" },
            new RecipientRequest { DeliveryId = TestIds.Delivery(name, 2), To = "person2@example.org" }
        ];

        var response = await _client!.PostAsJsonAsync("dispatches", request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DispatchResponse>())!;
    }

    /// <summary>Submits a dispatch of two and has the courier accept both.</summary>
    private async Task<(DispatchResponse Dispatch, List<DeliveryResponse> Deliveries)> Send(string name)
    {
        var dispatch = await Submit(name);
        Assert.Equal(2, await Pump.RunOnceAsync());
        return (dispatch, await Deliveries(dispatch.DispatchId));
    }

    private async Task<DispatchResponse> Read(Guid dispatchId) =>
        (await _client!.GetFromJsonAsync<DispatchResponse>($"dispatches/{dispatchId}"))!;

    private async Task<List<DeliveryResponse>> Deliveries(Guid dispatchId) =>
        (await _client!.GetFromJsonAsync<DeliveryListResponse>($"dispatches/{dispatchId}/deliveries"))!.Items;

    private Task<HttpResponseMessage> Post(string body) =>
        _mailgun!.PostAsync(Events, new StringContent(body, Encoding.UTF8, "application/json"));

    private async Task<CourierEventResponse> Report(string body)
    {
        var response = await Post(body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CourierEventResponse>())!;
    }

    private void Execute(string sql, params object[] parameters)
    {
        using var command = _database.DataSource!.CreateCommand(sql);
        foreach (var parameter in parameters)
            command.Parameters.AddWithValue(parameter);
        command.ExecuteNonQuery();
    }

    private T Scalar<T>(string sql, params object[] parameters)
    {
        using var command = _database.DataSource!.CreateCommand(sql);
        foreach (var parameter in parameters)
            command.Parameters.AddWithValue(parameter);
        return (T)command.ExecuteScalar()!;
    }
}
