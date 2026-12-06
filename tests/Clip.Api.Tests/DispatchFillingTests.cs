using System.Net;
using System.Net.Http.Json;

using Clip.Api.Clients;
using Clip.Api.Delivering;
using Clip.Api.Dispatches;
using Clip.Api.Mail;

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Clip.Api.Tests;

/// <summary>
/// A dispatch too large for one request: opened, filled in batches, and sealed. The real
/// endpoints, store and pump run against a real database. Each test is a no-op on a machine
/// without Postgres.
/// </summary>
public sealed class DispatchFillingTests : IClassFixture<ClipApiFactory>, IClassFixture<DispatchDatabase>
{
    private readonly DispatchDatabase _database;
    private readonly TestClock _clock = new();
    private readonly FakeCourier _courier = new();
    private readonly WebApplicationFactory<Program>? _app;
    private readonly HttpClient? _client;

    public DispatchFillingTests(ClipApiFactory factory, DispatchDatabase database)
    {
        _database = database;
        if (database.DataSource is null) return;

        using (var clean = database.DataSource.CreateCommand(
            """
            update public.delivery set delivery_status = 'cancelled' where delivery_status in ('pending', 'sending');
            update public.dispatch set dispatch_state = 'cancelled' where dispatch_state = 'open';
            """))
            clean.ExecuteNonQuery();

        var signedIn = TestClients.Mailer();
        signedIn.ClientId = database.MailerId;

        _app = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IClientKeyStore>(new FakeClientKeyStore(signedIn));
            services.AddSingleton(database.DataSource);
            services.AddSingleton<TimeProvider>(_clock);
            services.AddSingleton<ICourierSource>(_courier);
            services.AddSingleton(new WorkerSettings { BatchSize = 100, ImmediateMax = 0 });
        }));

        _client = _app.CreateClient();
        _client.DefaultRequestHeaders.Authorization = TestClients.Bearer();
    }

    private bool NoDatabase => _database.DataSource is null;

    private DeliveryPump Pump => _app!.Services.GetRequiredService<DeliveryPump>();

    [Fact]
    public async Task A_dispatch_is_opened_filled_in_batches_sealed_and_only_then_sent()
    {
        if (NoDatabase) return;

        // Opened with nobody in it at all.
        var opened = await Open("filled", recipients: 0);
        Assert.Equal(DispatchState.Open, opened.State);
        Assert.Equal(0, opened.DeliveryCount);
        Assert.Null(opened.SealedAt);

        var first = await Append(opened.DispatchId, 1, 3);
        Assert.Equal(3, first.Added);
        Assert.Equal(3, first.DeliveryCount);

        // While it is open a worker passes it by, however long it waits.
        _clock.Advance(TimeSpan.FromMinutes(30));
        Assert.Equal(0, await Pump.RunOnceAsync());

        var second = await Append(opened.DispatchId, 4, 2);
        Assert.Equal(2, second.Added);
        Assert.Equal(5, second.DeliveryCount);
        Assert.Equal(DispatchState.Open, second.State);

        var seal = await Seal(opened.DispatchId, 5);
        Assert.Equal(HttpStatusCode.OK, seal.StatusCode);

        var sealedDispatch = await seal.Content.ReadFromJsonAsync<DispatchResponse>();
        Assert.Equal(DispatchState.Ready, sealedDispatch!.State);
        Assert.Equal(5, sealedDispatch.DeliveryCount);
        Assert.NotNull(sealedDispatch.SealedAt);

        Assert.Equal(5, await Pump.RunOnceAsync());
        Assert.Equal(DispatchState.Completed, (await Read(opened.DispatchId)).State);

        // Batches keep their order across requests.
        var deliveries = await _client!.GetFromJsonAsync<DeliveryListResponse>(
            $"dispatches/{opened.DispatchId}/deliveries");
        Assert.Equal(
            Enumerable.Range(1, 5).Select(i => TestIds.Delivery(opened.DispatchId, i)),
            deliveries!.Items.Select(x => x.DeliveryId));
    }

    [Fact]
    public async Task A_batch_sent_twice_is_added_once()
    {
        if (NoDatabase) return;
        var opened = await Open("repeated", recipients: 2);

        var first = await Append(opened.DispatchId, 3, 4);
        var again = await Append(opened.DispatchId, 3, 4);

        Assert.Equal(4, first.Added);
        Assert.Equal(0, first.AlreadyPresent);
        Assert.Equal(0, again.Added);
        Assert.Equal(4, again.AlreadyPresent);
        Assert.Equal(6, again.DeliveryCount);

        // A batch that overlaps an earlier one adds only what is new.
        var overlap = await Append(opened.DispatchId, 5, 4);
        Assert.Equal(2, overlap.Added);
        Assert.Equal(2, overlap.AlreadyPresent);
        Assert.Equal(8, overlap.DeliveryCount);

        Assert.Equal(8L, Scalar<long>(
            "select count(*) from public.delivery where dispatch_id = $1", opened.DispatchId));
    }

    [Fact]
    public async Task A_delivery_id_reused_for_someone_else_refuses_the_whole_batch()
    {
        if (NoDatabase) return;
        var opened = await Open("clashing", recipients: 2);
        var first = TestIds.Delivery(opened.DispatchId, 1);

        var batch = new AppendRequest
        {
            Recipients =
            [
                new() { DeliveryId = TestIds.Delivery(opened.DispatchId, 3), To = "person3@example.org" },
                new() { DeliveryId = first, To = "someone-else@example.org" }
            ]
        };

        var response = await _client!.PostAsJsonAsync($"dispatches/{opened.DispatchId}/deliveries", batch);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains(first.ToString(), (await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);

        // Recipient 3 was valid, and it was not kept either.
        Assert.Equal(2, (await Read(opened.DispatchId)).DeliveryCount);
        Assert.Equal("person1@example.org", Scalar<string>(
            "select delivery_address from public.delivery where delivery_id = $1", first));
    }

    [Fact]
    public async Task A_delivery_id_another_dispatch_holds_refuses_the_whole_batch()
    {
        if (NoDatabase) return;
        var holder = await Open("holder", recipients: 2);
        var borrower = await Open("borrower", recipients: 0);

        // The same id with the same content, but in another dispatch, is not a repeat.
        var batch = Batch(borrower.DispatchId, 3, 1);
        batch.Recipients!.Add(new()
        {
            DeliveryId = TestIds.Delivery(holder.DispatchId, 1), To = "person1@example.org"
        });

        var response = await _client!.PostAsJsonAsync($"dispatches/{borrower.DispatchId}/deliveries", batch);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(0, (await Read(borrower.DispatchId)).DeliveryCount);
        Assert.Equal(holder.DispatchId, Scalar<Guid>(
            "select dispatch_id from public.delivery where delivery_id = $1",
            TestIds.Delivery(holder.DispatchId, 1)));
    }

    [Fact]
    public async Task A_seal_with_the_wrong_count_is_refused_and_nothing_is_sent()
    {
        if (NoDatabase) return;
        var opened = await Open("miscounted", recipients: 3);
        await Append(opened.DispatchId, 4, 2);

        // The client believes it sent 7; a batch never arrived.
        var refused = await Seal(opened.DispatchId, 7);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("holds 5 recipient(s), not 7",
            (await refused.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
        Assert.Equal(DispatchState.Open, (await Read(opened.DispatchId)).State);
        Assert.Equal(0, await Pump.RunOnceAsync());

        // It sends the missing batch and seals again.
        await Append(opened.DispatchId, 6, 2);
        Assert.Equal(HttpStatusCode.OK, (await Seal(opened.DispatchId, 7)).StatusCode);

        // Sealing again with the same count is a repeat; with another count it is not.
        Assert.Equal(HttpStatusCode.OK, (await Seal(opened.DispatchId, 7)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Seal(opened.DispatchId, 8)).StatusCode);

        Assert.Equal(7, await Pump.RunOnceAsync());
    }

    [Fact]
    public async Task A_sealed_dispatch_takes_no_more_recipients()
    {
        if (NoDatabase) return;
        var opened = await Open("closed", recipients: 2);
        await Seal(opened.DispatchId, 2);

        var response = await _client!.PostAsJsonAsync(
            $"dispatches/{opened.DispatchId}/deliveries", Batch(opened.DispatchId, 3, 1));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(2, (await Read(opened.DispatchId)).DeliveryCount);

        // A dispatch submitted whole was sealed from the start.
        var whole = await Open("whole", recipients: 2, sealNow: true);
        Assert.Equal(DispatchState.Ready, whole.State);
        Assert.NotNull(whole.SealedAt);
        Assert.Equal(HttpStatusCode.Conflict, (await _client!.PostAsJsonAsync(
            $"dispatches/{whole.DispatchId}/deliveries", Batch(whole.DispatchId, 3, 1))).StatusCode);
    }

    [Fact]
    public async Task An_empty_dispatch_cannot_be_sealed_and_a_bad_batch_is_refused_whole()
    {
        if (NoDatabase) return;
        var opened = await Open("empty", recipients: 0);

        Assert.Equal(HttpStatusCode.Conflict, (await Seal(opened.DispatchId, 0)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _client!.PostAsJsonAsync(
            $"dispatches/{opened.DispatchId}/seal", new { })).StatusCode);

        var bad = Batch(opened.DispatchId, 1, 3);
        bad.Recipients![1].To = "not an address";
        var response = await _client!.PostAsJsonAsync($"dispatches/{opened.DispatchId}/deliveries", bad);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["recipients[1].to"],
            (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.Keys);
        Assert.Equal(0, (await Read(opened.DispatchId)).DeliveryCount);

        Assert.Equal(HttpStatusCode.BadRequest, (await _client!.PostAsJsonAsync(
            $"dispatches/{opened.DispatchId}/deliveries", new AppendRequest())).StatusCode);
        var missing = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await _client!.PostAsJsonAsync(
            $"dispatches/{missing}/deliveries", Batch(missing, 1, 1))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Seal(Guid.NewGuid(), 1)).StatusCode);
    }

    [Fact]
    public async Task An_appended_recipient_falls_back_on_the_dispatchs_wording_or_brings_its_own()
    {
        if (NoDatabase) return;

        // This dispatch carries a body and no subject, so every recipient needs its own.
        var request = Request("subjectless", recipients: 0);
        request.Subject = null;
        request.Sealed = false;
        var opened = await (await _client!.PostAsJsonAsync("dispatches", request))
            .Content.ReadFromJsonAsync<DispatchResponse>();

        var without = await _client!.PostAsJsonAsync(
            $"dispatches/{opened!.DispatchId}/deliveries", Batch(opened.DispatchId, 1, 1));
        Assert.Equal(HttpStatusCode.BadRequest, without.StatusCode);
        Assert.Equal(["recipients[0].subject"],
            (await without.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.Keys);

        var with = Batch(opened.DispatchId, 1, 1);
        with.Recipients![0].Subject = "Yours alone";
        Assert.Equal(HttpStatusCode.OK, (await _client!.PostAsJsonAsync(
            $"dispatches/{opened.DispatchId}/deliveries", with)).StatusCode);

        await Seal(opened.DispatchId, 1);
        await Pump.RunOnceAsync();

        var sent = Assert.Single(_courier.Sent);
        Assert.Equal("Yours alone", sent.Subject);
        Assert.Equal("<p>Hello.</p>", sent.Html);
    }

    [Fact]
    public async Task Batches_arriving_together_are_all_kept_and_counted()
    {
        if (NoDatabase) return;
        var opened = await Open("parallel", recipients: 0);

        // Ten batches of fifty, all at once, and a seal racing the last of them is not
        // possible: the seal waits its turn behind whatever append holds the dispatch.
        var results = await Task.WhenAll(
            Enumerable.Range(0, 10).Select(i => Append(opened.DispatchId, i * 50 + 1, 50)));

        Assert.All(results, result => Assert.Equal(50, result.Added));
        Assert.Equal(HttpStatusCode.OK, (await Seal(opened.DispatchId, 500)).StatusCode);

        var sealedDispatch = await Read(opened.DispatchId);
        Assert.Equal(500, sealedDispatch.DeliveryCount);
        Assert.Equal(new Dictionary<string, int> { ["pending"] = 500 }, sealedDispatch.Deliveries);
    }

    [Fact]
    public async Task A_dispatch_left_open_too_long_is_cancelled_and_never_sent()
    {
        if (NoDatabase) return;
        var opened = await Open("abandoned", recipients: 3);

        // Inside the hour it is left alone: the client may still be filling it.
        _clock.Advance(TimeSpan.FromMinutes(58));
        Assert.Equal(0, await Pump.AbandonOpenAsync());

        _clock.Advance(TimeSpan.FromMinutes(3));
        Assert.Equal(1, await Pump.AbandonOpenAsync());

        var abandoned = await Read(opened.DispatchId);
        Assert.Equal(DispatchState.Cancelled, abandoned.State);
        Assert.Equal(new Dictionary<string, int> { ["cancelled"] = 3 }, abandoned.Deliveries);
        Assert.Equal("clip/never-sealed", Scalar<string>(
            "select dispatch_cancelled_by from public.dispatch where dispatch_id = $1", opened.DispatchId));

        // The client comes back too late, and is told so.
        Assert.Equal(HttpStatusCode.Conflict, (await _client!.PostAsJsonAsync(
            $"dispatches/{opened.DispatchId}/deliveries", Batch(opened.DispatchId, 4, 1))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Seal(opened.DispatchId, 3)).StatusCode);
        Assert.Equal(0, await Pump.RunOnceAsync());
    }

    [Fact]
    public async Task An_open_dispatch_can_be_cancelled_and_opening_it_again_returns_the_same_one()
    {
        if (NoDatabase) return;
        var opened = await Open("opened-twice", recipients: 2);

        // The opening request is safe to repeat, like any other submission.
        var request = Request("opened-twice", recipients: 2);
        request.Sealed = false;
        var again = await _client!.PostAsJsonAsync("dispatches", request);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(opened.DispatchId, (await again.Content.ReadFromJsonAsync<DispatchResponse>())!.DispatchId);

        // Sealed and unsealed are different submissions under one id.
        request.Sealed = true;
        Assert.Equal(HttpStatusCode.Conflict, (await _client!.PostAsJsonAsync("dispatches", request)).StatusCode);

        var cancelled = await _client!.PostAsync($"dispatches/{opened.DispatchId}/cancel", null);
        Assert.Equal(DispatchState.Cancelled,
            (await cancelled.Content.ReadFromJsonAsync<DispatchResponse>())!.State);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private static DispatchRequest Request(string name, int recipients)
    {
        var request = DispatchValidatorTests.Valid(name);
        request.Recipients = Batch(TestIds.Dispatch(name), 1, recipients).Recipients;
        return request;
    }

    // Recipients from..from+count-1 of a dispatch. Recipient 3 has the same id however often
    // it is sent, which is what lets a test send a batch twice.
    private static AppendRequest Batch(Guid dispatchId, int from, int count) => new()
    {
        Recipients =
        [
            .. Enumerable.Range(from, count).Select(i => new RecipientRequest
            {
                DeliveryId = TestIds.Delivery(dispatchId, i),
                To = $"person{i}@example.org"
            })
        ]
    };

    private async Task<DispatchResponse> Open(string name, int recipients, bool sealNow = false)
    {
        var request = Request(name, recipients);
        request.Sealed = sealNow;

        var response = await _client!.PostAsJsonAsync("dispatches", request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DispatchResponse>())!;
    }

    private async Task<AppendResponse> Append(Guid dispatchId, int from, int count)
    {
        var response = await _client!.PostAsJsonAsync(
            $"dispatches/{dispatchId}/deliveries", Batch(dispatchId, from, count));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AppendResponse>())!;
    }

    private Task<HttpResponseMessage> Seal(Guid dispatchId, int expectedCount) =>
        _client!.PostAsJsonAsync($"dispatches/{dispatchId}/seal", new SealRequest { ExpectedCount = expectedCount });

    private async Task<DispatchResponse> Read(Guid dispatchId) =>
        (await _client!.GetFromJsonAsync<DispatchResponse>($"dispatches/{dispatchId}"))!;

    private T Scalar<T>(string sql, Guid dispatchId)
    {
        using var command = _database.DataSource!.CreateCommand(sql);
        command.Parameters.AddWithValue(dispatchId);
        return (T)command.ExecuteScalar()!;
    }
}
