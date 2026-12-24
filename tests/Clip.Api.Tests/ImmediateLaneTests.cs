using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;

using Clip.Api.Apps;
using Clip.Api.Delivering;
using Clip.Api.Mail;
using Clip.Api.Mailouts;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Clip.Api.Tests;

/// <summary>
/// The immediate lane: a small mailout that is due now is sent by the request that submits
/// it. No pump is run in these tests unless a test says so, which is the point - whatever was
/// sent, the request sent. Each test is a no-op on a machine without Postgres.
/// </summary>
public sealed class ImmediateLaneTests : IClassFixture<ClipApiFactory>, IClassFixture<MailoutDatabase>
{
    private readonly ClipApiFactory _factory;
    private readonly MailoutDatabase _database;
    private readonly TestClock _clock = new();
    private readonly FakeCourier _courier = new();

    public ImmediateLaneTests(ClipApiFactory factory, MailoutDatabase database)
    {
        _factory = factory;
        _database = database;
        if (database.DataSource is null) return;

        using var clean = database.DataSource.CreateCommand(
            "update public.delivery set delivery_status = 'cancelled' where delivery_status in ('pending', 'sending')");
        clean.ExecuteNonQuery();
    }

    private bool NoDatabase => _database.DataSource is null;

    [Fact]
    public async Task A_one_recipient_mailout_answers_with_the_couriers_message_id()
    {
        if (NoDatabase) return;
        var (app, client) = Host(new WorkerSettings());

        var response = await client.PostAsJsonAsync("mailouts", Request("alert", recipients: 1));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var mailout = await response.Content.ReadFromJsonAsync<MailoutResponse>();
        Assert.Equal(MailoutState.Completed, mailout!.State);
        Assert.Equal(new Dictionary<string, int> { ["queued"] = 1 }, mailout.Deliveries);
        Assert.NotNull(mailout.CompletedAt);

        var result = Assert.Single(mailout.Results!);
        Assert.Equal(TestIds.Delivery("alert", 1), result.DeliveryId);
        Assert.Equal(DeliveryStatus.Queued, result.Status);
        Assert.Equal("fake", result.Courier);
        Assert.Equal($"<{result.DeliveryId:N}@fake>", result.CourierMessageId);
        Assert.Equal(1, result.Attempts);
        Assert.NotNull(result.SentAt);

        // The request did it. No pump has run, and one that runs now finds nothing.
        Assert.Single(_courier.Sent);
        Assert.Equal(0, await app.Services.GetRequiredService<DeliveryPump>().RunOnceAsync());
    }

    [Fact]
    public async Task A_priority_goes_to_the_courier_and_makes_a_different_request()
    {
        if (NoDatabase) return;
        var (_, client) = Host(new WorkerSettings());

        var request = Request("urgent", recipients: 1);
        request.Priority = " High ";
        await Submit(client, request);

        Assert.Equal("High", Assert.Single(_courier.Sent).Priority);

        // The same id without the priority is not the same mailout.
        request.Priority = null;
        Assert.Equal(HttpStatusCode.Conflict,
            (await client.PostAsJsonAsync("mailouts", request)).StatusCode);

        request.Priority = "High\nBcc: someone@example.org";
        request.MailoutId = TestIds.Mailout("urgent-2");
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("mailouts", request)).StatusCode);
    }

    [Fact]
    public async Task Each_recipient_gets_its_own_outcome()
    {
        if (NoDatabase) return;
        var (_, client) = Host(new WorkerSettings());
        _courier.Answer = message => message.To.Contains("person2@")
            ? CourierResult.Refused("400 Bad Request: to parameter is not a valid address")
            : message.To.Contains("person3@")
                ? CourierResult.Unavailable("429 Too Many Requests")
                : CourierResult.Queued($"<{message.DeliveryId:N}@fake>");

        var mailout = await Submit(client, Request("mixed", recipients: 4));

        Assert.Equal(
            Enumerable.Range(1, 4).Select(i => TestIds.Delivery("mixed", i)),
            mailout.Results!.Select(x => x.DeliveryId));
        Assert.Equal(
            ["queued", "rejected", "pending", "queued"],
            mailout.Results!.Select(x => x.Status));

        Assert.Contains("not a valid address", mailout.Results![1].Error);
        Assert.Contains("429", mailout.Results[2].Error);

        // One delivery is waiting to be tried again, so the mailout is not finished.
        Assert.Equal(MailoutState.Ready, mailout.State);
    }

    [Fact]
    public async Task A_mailout_of_100_is_sent_in_the_request_and_one_of_101_is_left_for_the_worker()
    {
        if (NoDatabase) return;
        var (app, client) = Host(new WorkerSettings());

        var small = await Submit(client, Request("hundred", recipients: 100));
        Assert.Equal(new Dictionary<string, int> { ["queued"] = 100 }, small.Deliveries);
        Assert.Equal(100, small.Results!.Count);
        Assert.Equal(100, _courier.Sent.Count);

        var large = await Submit(client, Request("hundred-and-one", recipients: 101));
        Assert.Equal(new Dictionary<string, int> { ["pending"] = 101 }, large.Deliveries);
        Assert.Equal(MailoutState.Ready, large.State);
        Assert.Null(large.Results);
        Assert.Equal(100, _courier.Sent.Count);

        // The worker takes it from there.
        var pump = app.Services.GetRequiredService<DeliveryPump>();
        Assert.Equal(50, await pump.RunOnceAsync());
    }

    [Fact]
    public async Task A_scheduled_mailout_waits_however_small_it_is()
    {
        if (NoDatabase) return;
        var (app, client) = Host(new WorkerSettings());

        var request = Request("later", recipients: 1);
        request.SendAt = _clock.Now.AddHours(1).ToString("O");
        var mailout = await Submit(client, request);

        Assert.Equal(MailoutState.Ready, mailout.State);
        Assert.Equal(DeliveryStatus.Pending, Assert.Single(mailout.Results!).Status);
        Assert.Empty(_courier.Sent);

        _clock.Advance(TimeSpan.FromHours(2));
        Assert.Equal(1, await app.Services.GetRequiredService<DeliveryPump>().RunOnceAsync());
    }

    [Fact]
    public async Task A_mailout_left_open_is_not_sent_by_its_request()
    {
        if (NoDatabase) return;
        var (_, client) = Host(new WorkerSettings());

        var request = Request("still-open", recipients: 1);
        request.Sealed = false;
        var mailout = await Submit(client, request);

        Assert.Equal(MailoutState.Open, mailout.State);
        Assert.Null(mailout.Results);
        Assert.Empty(_courier.Sent);
    }

    [Fact]
    public async Task A_small_mailout_sealed_later_is_sent_by_the_seal()
    {
        if (NoDatabase) return;
        var (app, client) = Host(new WorkerSettings());

        var request = Request("sealed-later", recipients: 2);
        request.Sealed = false;
        var open = await Submit(client, request);

        var response = await client.PostAsJsonAsync(
            $"mailouts/{open.MailoutId}/seal", new SealRequest { ExpectedCount = 2 });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var mailout = await response.Content.ReadFromJsonAsync<MailoutResponse>();
        Assert.Equal(MailoutState.Completed, mailout!.State);
        Assert.Equal(2, mailout.Results!.Count);
        Assert.All(mailout.Results, x => Assert.Equal(DeliveryStatus.Queued, x.Status));
        Assert.All(mailout.Results, x => Assert.NotNull(x.CourierMessageId));

        Assert.Equal(2, _courier.Sent.Count);
        Assert.Equal(0, await app.Services.GetRequiredService<DeliveryPump>().RunOnceAsync());

        // Sealing again is harmless and sends nothing more.
        await client.PostAsJsonAsync(
            $"mailouts/{open.MailoutId}/seal", new SealRequest { ExpectedCount = 2 });
        Assert.Equal(2, _courier.Sent.Count);
    }

    [Fact]
    public async Task A_scheduled_mailout_sealed_later_still_waits()
    {
        if (NoDatabase) return;
        var (app, client) = Host(new WorkerSettings());

        var request = Request("sealed-later-scheduled", recipients: 1);
        request.Sealed = false;
        request.SendAt = _clock.GetUtcNow().AddHours(1).ToString("O");
        var open = await Submit(client, request);

        var response = await client.PostAsJsonAsync(
            $"mailouts/{open.MailoutId}/seal", new SealRequest { ExpectedCount = 1 });
        var mailout = await response.Content.ReadFromJsonAsync<MailoutResponse>();

        Assert.Equal(MailoutState.Ready, mailout!.State);
        Assert.Empty(_courier.Sent);

        _clock.Advance(TimeSpan.FromHours(2));
        Assert.Equal(1, await app.Services.GetRequiredService<DeliveryPump>().RunOnceAsync());
    }

    [Fact]
    public async Task Repeating_the_request_returns_the_same_results_and_sends_nothing_more()
    {
        if (NoDatabase) return;
        var (_, client) = Host(new WorkerSettings());

        var first = await Submit(client, Request("repeated-alert", recipients: 2));
        var again = await client.PostAsJsonAsync("mailouts", Request("repeated-alert", recipients: 2));

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);

        var replay = await again.Content.ReadFromJsonAsync<MailoutResponse>();
        Assert.Equal(first.MailoutId, replay!.MailoutId);
        Assert.Equal(
            first.Results!.Select(x => x.CourierMessageId),
            replay.Results!.Select(x => x.CourierMessageId));
        Assert.Equal(2, _courier.Sent.Count);
    }

    [Fact]
    public async Task Several_alerts_at_once_are_each_sent_once()
    {
        if (NoDatabase) return;
        var (_, client) = Host(new WorkerSettings());

        var mailouts = await Task.WhenAll(
            Enumerable.Range(0, 12).Select(i => Submit(client, Request($"burst-{i}", recipients: 3))));

        Assert.All(mailouts, x => Assert.Equal(MailoutState.Completed, x.State));
        Assert.Equal(36, _courier.Sent.Count);
        Assert.Equal(36, _courier.Sent.Select(x => x.DeliveryId).Distinct().Count());
    }

    [Fact]
    public async Task A_request_that_runs_out_of_time_hands_the_rest_to_the_worker()
    {
        if (NoDatabase) return;

        // One at a time, a second allowed, and every send takes two seconds of the clock.
        var (app, client) = Host(new WorkerSettings { Concurrency = 1, ImmediateSeconds = 1 });
        _courier.Answer = message =>
        {
            _clock.Advance(TimeSpan.FromSeconds(2));
            return CourierResult.Queued($"<{message.DeliveryId:N}@fake>");
        };

        var mailout = await Submit(client, Request("too-slow", recipients: 3));

        // Whichever got its turn first was started in time and seen through; the other two
        // were not started.
        Assert.Equal(
            ["pending", "pending", "queued"],
            mailout.Results!.Select(x => x.Status).Order());
        Assert.Equal(MailoutState.Ready, mailout.State);
        Assert.Single(_courier.Sent);

        // They are due at once, not after a lease, and the worker finishes the mailout.
        var pump = app.Services.GetRequiredService<DeliveryPump>();
        Assert.Equal(2, await pump.RunOnceAsync());
        Assert.Equal(3, _courier.Sent.Count);
    }

    [Fact]
    public async Task With_the_worker_switched_off_nothing_is_sent_in_the_request_either()
    {
        if (NoDatabase) return;
        var (_, client) = Host(new WorkerSettings { Enabled = false });

        var mailout = await Submit(client, Request("worker-off", recipients: 1));

        Assert.Equal(DeliveryStatus.Pending, Assert.Single(mailout.Results!).Status);
        Assert.Empty(_courier.Sent);
    }

    [Fact]
    public async Task The_signal_ends_the_workers_rest_at_once_and_counts_many_calls_as_one()
    {
        var signal = new WorkerSignal();
        var rest = TimeSpan.FromSeconds(30);

        // Nothing has happened: the worker would rest the whole interval.
        var resting = signal.WaitAsync(rest, CancellationToken.None);
        Assert.False(resting.IsCompleted);

        var timer = Stopwatch.StartNew();
        signal.Notify();
        await resting;
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(5));

        // Three notifications before the worker looks are one wake-up, not three.
        signal.Notify();
        signal.Notify();
        signal.Notify();
        await signal.WaitAsync(rest, CancellationToken.None);
        Assert.False(signal.WaitAsync(rest, CancellationToken.None).IsCompleted);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private (WebApplicationFactory<Program> App, HttpClient Client) Host(WorkerSettings settings)
    {
        var signedIn = TestApps.Mailer();
        signedIn.AppId = _database.MailerId;

        var app = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IAppKeyStore>(new FakeAppKeyStore(signedIn));
            services.AddSingleton(_database.DataSource!);
            services.AddSingleton<TimeProvider>(_clock);
            services.AddSingleton<ICourierSource>(_courier);
            services.AddSingleton(settings);
        }));

        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = TestApps.Bearer();
        return (app, client);
    }

    private static MailoutRequest Request(string name, int recipients)
    {
        var request = MailoutValidatorTests.Valid(name);
        request.Recipients =
        [
            .. Enumerable.Range(1, recipients).Select(i => new RecipientRequest
            {
                DeliveryId = TestIds.Delivery(name, i),
                To = $"person{i}@example.org"
            })
        ];
        return request;
    }

    private static async Task<MailoutResponse> Submit(HttpClient client, MailoutRequest request)
    {
        var response = await client.PostAsJsonAsync("mailouts", request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<MailoutResponse>())!;
    }
}
