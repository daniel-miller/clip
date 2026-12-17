using System.Net;
using System.Net.Http.Json;

using Clip.Api.Clients;
using Clip.Api.Delivering;
using Clip.Api.Dispatches;
using Clip.Api.Mail;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Clip.Api.Tests;

/// <summary>
/// Holding mail until it is due, and stopping it before then. The real endpoints, store and
/// pump run against a real database; the clock and the courier are the test's own, so a test
/// decides what time it is and sees exactly what was sent. Each test is a no-op on a machine
/// without Postgres.
/// </summary>
public sealed class DispatchSchedulingTests : IClassFixture<ClipApiFactory>, IClassFixture<DispatchDatabase>
{
    private readonly DispatchDatabase _database;
    private readonly TestClock _clock = new();
    private readonly FakeCourier _courier = new();
    // The immediate lane is off here, so every send in these tests is one the test asked the
    // pump for.
    private readonly WorkerSettings _settings = new() { BatchSize = 2, Concurrency = 2, ImmediateMax = 0 };
    private readonly WebApplicationFactory<Program>? _app;
    private readonly HttpClient? _client;

    public DispatchSchedulingTests(ClipApiFactory factory, DispatchDatabase database)
    {
        _database = database;
        if (database.DataSource is null) return;

        // Tests in this class share a database, and a pump claims whatever is due.
        using (var clean = database.DataSource.CreateCommand(
            "update public.delivery set delivery_status = 'cancelled' where delivery_status in ('pending', 'sending')"))
            clean.ExecuteNonQuery();

        _app = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IClientKeyStore>(new FakeClientKeyStore(Signed(database.MailerId)));
            services.AddSingleton(database.DataSource);
            services.AddSingleton<TimeProvider>(_clock);
            services.AddSingleton<ICourierSource>(_courier);
            services.AddSingleton(_settings);
        }));

        _client = _app.CreateClient();
        _client.DefaultRequestHeaders.Authorization = TestClients.Bearer();
    }

    private bool NoDatabase => _database.DataSource is null;

    private DeliveryPump Pump => _app!.Services.GetRequiredService<DeliveryPump>();

    // ── Scheduling ───────────────────────────────────────────────────────────

    [Fact]
    public async Task A_scheduled_dispatch_is_held_until_its_time_and_not_a_second_before()
    {
        if (NoDatabase) return;
        var dispatch = await Submit("on-time", sendAt: _clock.Now.AddHours(72));

        Assert.Equal(DispatchState.Ready, dispatch.State);
        Assert.Equal(_clock.Now.AddHours(72).UtcDateTime, dispatch.SendAt!.Value, TimeSpan.FromMilliseconds(1));

        Assert.Equal(0, await Pump.RunOnceAsync());

        _clock.Advance(TimeSpan.FromHours(72) - TimeSpan.FromSeconds(1));
        Assert.Equal(0, await Pump.RunOnceAsync());
        Assert.Empty(_courier.Sent);

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(2, await Pump.RunOnceAsync());
        Assert.Equal(2, _courier.Sent.Count);

        var after = await Read(dispatch.DispatchId);
        Assert.Equal(DispatchState.Completed, after.State);
        Assert.Equal(new Dictionary<string, int> { ["queued"] = 2 }, after.Deliveries);
    }

    [Fact]
    public async Task A_send_time_in_the_past_means_now()
    {
        if (NoDatabase) return;
        await Submit("overdue", sendAt: _clock.Now.AddDays(-2));

        Assert.Equal(2, await Pump.RunOnceAsync());
    }

    [Theory]
    [InlineData("2026-12-01T09:00:00")]     // no offset: whose nine o'clock?
    [InlineData("2026-12-01")]
    [InlineData("next Tuesday")]
    public async Task A_send_time_must_say_which_zone_it_is_in(string sendAt)
    {
        if (NoDatabase) return;
        var request = Request("zoneless");
        request.SendAt = sendAt;

        var response = await _client!.PostAsJsonAsync("dispatches", request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ── Cancelling a dispatch ────────────────────────────────────────────────

    [Fact]
    public async Task Cancelling_one_second_before_the_send_time_sends_nothing()
    {
        if (NoDatabase) return;
        var dispatch = await Submit("stopped-in-time", sendAt: _clock.Now.AddHours(72));

        _clock.Advance(TimeSpan.FromHours(72) - TimeSpan.FromSeconds(1));
        var response = await _client!.PostAsync($"dispatches/{dispatch.DispatchId}/cancel", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var cancelled = await response.Content.ReadFromJsonAsync<DispatchResponse>();
        Assert.Equal(DispatchState.Cancelled, cancelled!.State);
        Assert.Equal(new Dictionary<string, int> { ["cancelled"] = 2 }, cancelled.Deliveries);
        Assert.Equal(_clock.Now.UtcDateTime, cancelled.CancelledAt!.Value, TimeSpan.FromMilliseconds(1));

        // The time comes and goes, and nothing leaves.
        _clock.Advance(TimeSpan.FromDays(7));
        Assert.Equal(0, await Pump.RunOnceAsync());
        Assert.Empty(_courier.Sent);

        Assert.Equal($"mailer/{TestClients.Prefix}", Scalar<string>(
            "select dispatch_cancelled_by from public.dispatch where dispatch_id = $1", dispatch.DispatchId));
    }

    [Fact]
    public async Task Cancelling_partway_keeps_the_record_of_who_was_already_sent()
    {
        if (NoDatabase) return;
        var dispatch = await Submit("stopped-partway", recipients: 5);

        // One batch of two goes out, then the cancel arrives.
        Assert.Equal(2, await Pump.RunOnceAsync());
        var cancelled = await Post<DispatchResponse>($"dispatches/{dispatch.DispatchId}/cancel");

        Assert.Equal(DispatchState.Cancelled, cancelled.State);
        Assert.Equal(new Dictionary<string, int> { ["queued"] = 2, ["cancelled"] = 3 }, cancelled.Deliveries);

        Assert.Equal(0, await Pump.RunOnceAsync());
        Assert.Equal(2, _courier.Sent.Count);

        var sent = await _client!.GetFromJsonAsync<DeliveryListResponse>(
            $"dispatches/{dispatch.DispatchId}/deliveries?status=queued");
        Assert.Equal(
            [TestIds.Delivery(dispatch.DispatchId, 1), TestIds.Delivery(dispatch.DispatchId, 2)],
            sent!.Items.Select(x => x.DeliveryId));
    }

    [Fact]
    public async Task A_delivery_in_a_workers_hands_is_not_called_cancelled()
    {
        if (NoDatabase) return;
        var dispatch = await Submit("stopped-mid-flight", recipients: 3);
        var queue = _app!.Services.GetRequiredService<IDeliveryQueue>();

        // A worker has claimed two and is talking to the courier when the cancel lands.
        var inFlight = await queue.ClaimAsync("busy-worker", 2, _clock.Now.UtcDateTime);
        var cancelled = await Post<DispatchResponse>($"dispatches/{dispatch.DispatchId}/cancel");

        Assert.Equal(new Dictionary<string, int> { ["sending"] = 2, ["cancelled"] = 1 }, cancelled.Deliveries);

        // The worker finishes, and its two are recorded as what they are: sent.
        foreach (var delivery in inFlight)
            Assert.True(await queue.AcceptAsync(delivery, "queued", "fake", "<x@fake>", _clock.Now.UtcDateTime));

        var after = await Read(dispatch.DispatchId);
        Assert.Equal(DispatchState.Cancelled, after.State);
        Assert.Equal(new Dictionary<string, int> { ["queued"] = 2, ["cancelled"] = 1 }, after.Deliveries);
    }

    [Fact]
    public async Task Cancelling_twice_is_harmless_and_a_completed_dispatch_cannot_be_cancelled()
    {
        if (NoDatabase) return;
        var stopped = await Submit("stopped-twice");

        await Post<DispatchResponse>($"dispatches/{stopped.DispatchId}/cancel");
        var again = await _client!.PostAsync($"dispatches/{stopped.DispatchId}/cancel", null);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(DispatchState.Cancelled, (await again.Content.ReadFromJsonAsync<DispatchResponse>())!.State);

        var finished = await Submit("finished");
        await Pump.RunOnceAsync();

        var tooLate = await _client.PostAsync($"dispatches/{finished.DispatchId}/cancel", null);
        Assert.Equal(HttpStatusCode.Conflict, tooLate.StatusCode);
        Assert.Equal(DispatchState.Completed, (await Read(finished.DispatchId)).State);

        Assert.Equal(HttpStatusCode.NotFound,
            (await _client.PostAsync($"dispatches/{Guid.NewGuid()}/cancel", null)).StatusCode);
    }

    // ── Cancelling one recipient ─────────────────────────────────────────────

    [Fact]
    public async Task One_recipient_can_be_cancelled_and_the_rest_still_go()
    {
        if (NoDatabase) return;
        var dispatch = await Submit("one-removed", sendAt: _clock.Now.AddHours(1));
        var url = $"dispatches/{dispatch.DispatchId}/deliveries";
        var anaId = TestIds.Delivery(dispatch.DispatchId, 1);
        var benId = TestIds.Delivery(dispatch.DispatchId, 2);

        var ana = await Post<DeliveryResponse>($"{url}/{anaId}/cancel");
        Assert.Equal(DeliveryStatus.Cancelled, ana.Status);

        _clock.Advance(TimeSpan.FromHours(2));
        Assert.Equal(1, await Pump.RunOnceAsync());
        Assert.Equal("ben@example.org", Assert.Single(_courier.Sent).To);

        // Asking again changes nothing, and a recipient already sent says so.
        Assert.Equal(DeliveryStatus.Cancelled, (await Post<DeliveryResponse>($"{url}/{anaId}/cancel")).Status);
        Assert.Equal(DeliveryStatus.Queued, (await Post<DeliveryResponse>($"{url}/{benId}/cancel")).Status);

        Assert.Equal(HttpStatusCode.NotFound,
            (await _client!.PostAsync($"{url}/{Guid.NewGuid()}/cancel", null)).StatusCode);

        var after = await Read(dispatch.DispatchId);
        Assert.Equal(DispatchState.Completed, after.State);
        Assert.Equal(new Dictionary<string, int> { ["cancelled"] = 1, ["queued"] = 1 }, after.Deliveries);
    }

    [Fact]
    public async Task Cancelling_every_recipient_one_by_one_leaves_nothing_to_send()
    {
        if (NoDatabase) return;
        var dispatch = await Submit("all-removed", sendAt: _clock.Now.AddHours(1));

        foreach (var recipient in new[] { 1, 2 })
            await Post<DeliveryResponse>(
                $"dispatches/{dispatch.DispatchId}/deliveries/"
                + $"{TestIds.Delivery(dispatch.DispatchId, recipient)}/cancel");

        // With nobody left waiting, the dispatch is finished without a worker ever seeing it.
        Assert.Equal(DispatchState.Completed, (await Read(dispatch.DispatchId)).State);

        _clock.Advance(TimeSpan.FromHours(2));
        Assert.Equal(0, await Pump.RunOnceAsync());
    }

    // ── Hold and release ─────────────────────────────────────────────────────

    [Fact]
    public async Task A_held_dispatch_waits_until_it_is_released()
    {
        if (NoDatabase) return;
        var dispatch = await Submit("paused", recipients: 4);

        Assert.Equal(2, await Pump.RunOnceAsync());

        var held = await Post<DispatchResponse>($"dispatches/{dispatch.DispatchId}/hold");
        Assert.Equal(DispatchState.Held, held.State);
        Assert.NotNull(held.HeldAt);

        _clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(0, await Pump.RunOnceAsync());

        var released = await Post<DispatchResponse>($"dispatches/{dispatch.DispatchId}/release");
        Assert.Equal(DispatchState.Ready, released.State);

        Assert.Equal(2, await Pump.RunOnceAsync());
        Assert.Equal(4, _courier.Sent.Count);
        Assert.Equal(DispatchState.Completed, (await Read(dispatch.DispatchId)).State);
    }

    [Fact]
    public async Task Hold_and_release_repeat_safely_and_refuse_a_dispatch_that_is_over()
    {
        if (NoDatabase) return;
        var dispatch = await Submit("paused-twice", sendAt: _clock.Now.AddHours(1));
        var url = $"dispatches/{dispatch.DispatchId}";

        // Releasing something that is not held, and holding something already held, are repeats.
        Assert.Equal(DispatchState.Ready, (await Post<DispatchResponse>($"{url}/release")).State);
        Assert.Equal(DispatchState.Held, (await Post<DispatchResponse>($"{url}/hold")).State);
        Assert.Equal(DispatchState.Held, (await Post<DispatchResponse>($"{url}/hold")).State);

        // A held dispatch can still be cancelled, and then it is over.
        Assert.Equal(DispatchState.Cancelled, (await Post<DispatchResponse>($"{url}/cancel")).State);
        Assert.Equal(HttpStatusCode.Conflict, (await _client!.PostAsync($"{url}/hold", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await _client.PostAsync($"{url}/release", null)).StatusCode);
    }

    [Fact]
    public async Task Releasing_a_dispatch_that_finished_while_held_completes_it()
    {
        if (NoDatabase) return;
        var dispatch = await Submit("finished-while-held");
        var queue = _app!.Services.GetRequiredService<IDeliveryQueue>();

        // Both deliveries are with the courier when the hold lands, and both then succeed.
        var inFlight = await queue.ClaimAsync("busy-worker", 2, _clock.Now.UtcDateTime);
        await Post<DispatchResponse>($"dispatches/{dispatch.DispatchId}/hold");
        foreach (var delivery in inFlight)
            await queue.AcceptAsync(delivery, "queued", "fake", "<x@fake>", _clock.Now.UtcDateTime);

        Assert.Equal(DispatchState.Held, (await Read(dispatch.DispatchId)).State);

        var released = await Post<DispatchResponse>($"dispatches/{dispatch.DispatchId}/release");
        Assert.Equal(DispatchState.Completed, released.State);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private static ClientKeyRecord Signed(Guid clientId)
    {
        var record = TestClients.Mailer();
        record.ClientId = clientId;
        return record;
    }

    private static DispatchRequest Request(string name, int? recipients = null)
    {
        var request = DispatchValidatorTests.Valid(name);

        if (recipients is not null)
            request.Recipients =
            [
                .. Enumerable.Range(1, recipients.Value).Select(i => new RecipientRequest
                {
                    DeliveryId = TestIds.Delivery(name, i),
                    To = $"person{i}@example.org"
                })
            ];

        return request;
    }

    private async Task<DispatchResponse> Submit(
        string name, DateTimeOffset? sendAt = null, int? recipients = null)
    {
        var request = Request(name, recipients);
        request.SendAt = sendAt?.ToString("O");

        var response = await _client!.PostAsJsonAsync("dispatches", request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DispatchResponse>())!;
    }

    private async Task<DispatchResponse> Read(Guid dispatchId) =>
        (await _client!.GetFromJsonAsync<DispatchResponse>($"dispatches/{dispatchId}"))!;

    private async Task<T> Post<T>(string url)
    {
        var response = await _client!.PostAsync(url, null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private T Scalar<T>(string sql, Guid dispatchId)
    {
        using var command = _database.DataSource!.CreateCommand(sql);
        command.Parameters.AddWithValue(dispatchId);
        return (T)command.ExecuteScalar()!;
    }
}
