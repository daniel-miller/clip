using System.Net;
using System.Net.Http.Json;

using Clip.Api.Attachments;
using Clip.Api.Clients;
using Clip.Api.Delivering;
using Clip.Api.Diagnostic;
using Clip.Api.Dispatches;
using Clip.Api.Mail;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Clip.Api.Tests;

/// <summary>
/// What the server's watchdog asks, and what the worker tidies away. The database-backed
/// tests are no-ops on a machine without Postgres.
/// </summary>
public sealed class ReadinessAndRetentionTests
    : IClassFixture<ClipApiFactory>, IClassFixture<DispatchDatabase>, IDisposable
{
    private readonly ClipApiFactory _factory;
    private readonly DispatchDatabase _database;
    private readonly TemporaryFolder _disk = new();
    private readonly TestClock _clock = new();
    private readonly FakeCourier _courier = new();

    public ReadinessAndRetentionTests(ClipApiFactory factory, DispatchDatabase database)
    {
        _factory = factory;
        _database = database;
        if (database.DataSource is null) return;

        using var clean = database.DataSource.CreateCommand(
            "update public.delivery set delivery_status = 'cancelled' where delivery_status in ('pending', 'sending')");
        clean.ExecuteNonQuery();
    }

    public void Dispose() => _disk.Dispose();

    private bool NoDatabase => _database.DataSource is null;

    // ── Readiness ────────────────────────────────────────────────────────────

    [Fact]
    public async Task Without_a_database_clip_is_up_but_not_ready()
    {
        // The factory's own connection string names a database that is not there.
        var client = _factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("diagnostic/health")).StatusCode);

        var response = await client.GetAsync("diagnostic/ready");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);

        var readiness = await response.Content.ReadFromJsonAsync<ReadinessResponse>();
        Assert.Equal("not ready", readiness!.Status);
        Assert.False(Assert.Single(readiness.Checks, x => x.Name == "database").Ok);
    }

    [Fact]
    public async Task With_everything_in_order_clip_is_ready_and_needs_no_key_to_say_so()
    {
        if (NoDatabase) return;
        var (_, client) = Host(new WorkerSettings { Enabled = false }, new HealthSettings());
        client.DefaultRequestHeaders.Authorization = null;

        var response = await client.GetAsync("diagnostic/ready");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var readiness = await response.Content.ReadFromJsonAsync<ReadinessResponse>();
        Assert.Equal("ready", readiness!.Status);
        Assert.All(readiness.Checks, check => Assert.True(check.Ok, check.Detail));
        Assert.Contains(readiness.Checks, x => x.Name == "overdue");
        Assert.Contains(readiness.Checks, x => x.Name.StartsWith("disk "));
    }

    [Fact]
    public async Task Mail_due_for_too_long_makes_clip_not_ready()
    {
        if (NoDatabase) return;
        var (_, client) = Host(new WorkerSettings { Enabled = false }, new HealthSettings { OverdueMinutes = 15 });

        // Scheduled an hour out: waiting, and not overdue, however long it has existed.
        var request = Request("due-later");
        request.SendAt = _clock.Now.AddHours(1).ToString("O");
        await client.PostAsJsonAsync("dispatches", request);

        _clock.Advance(TimeSpan.FromMinutes(74));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("diagnostic/ready")).StatusCode);

        // A quarter of an hour past its time with nothing sent is a fault.
        _clock.Advance(TimeSpan.FromMinutes(2));
        var response = await client.GetAsync("diagnostic/ready");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var overdue = Assert.Single(
            (await response.Content.ReadFromJsonAsync<ReadinessResponse>())!.Checks, x => x.Name == "overdue");
        Assert.Contains("2 delivery(ies)", overdue.Detail);
    }

    [Fact]
    public async Task A_worker_that_has_stopped_going_round_makes_clip_not_ready()
    {
        if (NoDatabase) return;
        var (app, client) = Host(new WorkerSettings { Enabled = true, ImmediateMax = 0 }, new HealthSettings());
        var heartbeat = app.Services.GetRequiredService<WorkerHeartbeat>();

        async Task<ReadinessCheck> Worker() => Assert.Single(
            (await (await client.GetAsync("diagnostic/ready")).Content.ReadFromJsonAsync<ReadinessResponse>())!.Checks,
            x => x.Name == "worker");

        Assert.False((await Worker()).Ok);

        heartbeat.Beat(_clock.Now.UtcDateTime);
        Assert.True((await Worker()).Ok);

        _clock.Advance(TimeSpan.FromMinutes(1));
        Assert.True((await Worker()).Ok);

        _clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Contains("3 minutes ago", (await Worker()).Detail);
    }

    [Fact]
    public async Task A_disk_short_of_room_makes_clip_not_ready()
    {
        if (NoDatabase) return;
        var (_, client) = Host(
            new WorkerSettings { Enabled = false },
            new HealthSettings { Volumes = [Path.GetTempPath()], MinFreeGigabytes = 1_000_000 });

        var response = await client.GetAsync("diagnostic/ready");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var disks = (await response.Content.ReadFromJsonAsync<ReadinessResponse>())!
            .Checks.Where(x => x.Name.StartsWith("disk ")).ToList();
        Assert.NotEmpty(disks);
        Assert.All(disks, disk => Assert.False(disk.Ok));
    }

    // ── Retention ────────────────────────────────────────────────────────────

    [Fact]
    public async Task Thirty_days_after_it_finishes_a_dispatch_loses_its_bodies_and_files_and_keeps_its_record()
    {
        if (NoDatabase) return;
        var (app, client) = Host(new WorkerSettings { Enabled = false, RetainDays = 30 }, new HealthSettings());
        var pump = app.Services.GetRequiredService<DeliveryPump>();

        var request = Request("kept-thirty-days");
        request.Sealed = false;
        request.Recipients![1].Html = "<p>Ben's own.</p>";
        var dispatch = await (await client.PostAsJsonAsync("dispatches", request))
            .Content.ReadFromJsonAsync<DispatchResponse>();
        var url = $"dispatches/{dispatch!.DispatchId}";

        var form = new MultipartFormDataContent { { new ByteArrayContent([1, 2, 3]), "file", "agenda.pdf" } };
        await client.PostAsync($"{url}/attachments", form);
        await client.PostAsJsonAsync($"{url}/seal", new SealRequest { ExpectedCount = 2 });
        await pump.RunOnceAsync();

        var folder = Path.Combine(_disk.Path, dispatch.DispatchId.ToString("N"));
        Assert.Single(Directory.GetFiles(folder));

        // On the thirtieth day everything is still there.
        _clock.Advance(TimeSpan.FromDays(30) - TimeSpan.FromMinutes(5));
        Assert.Equal(0, await pump.SweepAsync());
        Assert.Equal("<p>Hello.</p>", Scalar<string>(
            "select dispatch_html from public.dispatch where dispatch_id = $1", dispatch.DispatchId));

        _clock.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(1, await pump.SweepAsync());

        // The mail itself is gone...
        Assert.Equal(DBNull.Value, Scalar<object>(
            "select dispatch_html from public.dispatch where dispatch_id = $1", dispatch.DispatchId));
        Assert.Equal(0L, Scalar<long>(
            "select count(*) from public.delivery where dispatch_id = $1 and delivery_html is not null",
            dispatch.DispatchId));
        Assert.Empty((await client.GetFromJsonAsync<List<AttachmentResponse>>($"{url}/attachments"))!);
        Assert.False(Directory.Exists(folder));

        // ...and what happened to each recipient is not.
        var after = await client.GetFromJsonAsync<DispatchResponse>(url);
        Assert.Equal(DispatchState.Completed, after!.State);
        Assert.Equal(new Dictionary<string, int> { ["queued"] = 2 }, after.Deliveries);

        var deliveries = await client.GetFromJsonAsync<DeliveryListResponse>($"{url}/deliveries");
        Assert.All(deliveries!.Items, x => Assert.NotNull(x.CourierMessageId));
        Assert.Equal("November news", Scalar<string>(
            "select dispatch_subject from public.dispatch where dispatch_id = $1", dispatch.DispatchId));

        // Once swept, it is not swept again.
        Assert.Equal(0, await pump.SweepAsync());
    }

    [Fact]
    public async Task A_dispatch_still_in_progress_is_never_swept_and_zero_days_keeps_everything()
    {
        if (NoDatabase) return;
        var (app, client) = Host(new WorkerSettings { Enabled = false, RetainDays = 30 }, new HealthSettings());

        // Scheduled a year out: never sent, so never finished.
        var request = Request("still-waiting");
        request.SendAt = _clock.Now.AddDays(365).ToString("O");
        var waiting = await (await client.PostAsJsonAsync("dispatches", request))
            .Content.ReadFromJsonAsync<DispatchResponse>();

        _clock.Advance(TimeSpan.FromDays(90));
        await app.Services.GetRequiredService<DeliveryPump>().SweepAsync();

        Assert.Equal("<p>Hello.</p>", Scalar<string>(
            "select dispatch_html from public.dispatch where dispatch_id = $1", waiting!.DispatchId));

        // And with retention switched off, a finished one is kept too.
        var (keeper, keeperClient) = Host(new WorkerSettings { Enabled = false, RetainDays = 0 }, new HealthSettings());
        var finished = await (await keeperClient.PostAsJsonAsync("dispatches", Request("kept-for-ever")))
            .Content.ReadFromJsonAsync<DispatchResponse>();
        var pump = keeper.Services.GetRequiredService<DeliveryPump>();
        await pump.RunOnceAsync();

        _clock.Advance(TimeSpan.FromDays(400));
        Assert.Equal(0, await pump.SweepAsync());
        Assert.Equal("<p>Hello.</p>", Scalar<string>(
            "select dispatch_html from public.dispatch where dispatch_id = $1", finished!.DispatchId));
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private (WebApplicationFactory<Program> App, HttpClient Client) Host(WorkerSettings worker, HealthSettings health)
    {
        var signedIn = TestClients.Mailer();
        signedIn.ClientId = _database.MailerId;

        var app = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IClientKeyStore>(new FakeClientKeyStore(signedIn));
            services.AddSingleton(_database.DataSource!);
            services.AddSingleton<TimeProvider>(_clock);
            services.AddSingleton<ICourierSource>(_courier);
            services.AddSingleton(worker);
            services.AddSingleton(health);
            services.AddSingleton(new AttachmentSettings { Path = _disk.Path });
        }));

        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = TestClients.Bearer();
        return (app, client);
    }

    private static DispatchRequest Request(string name) => DispatchValidatorTests.Valid(name);

    private T Scalar<T>(string sql, Guid dispatchId)
    {
        using var command = _database.DataSource!.CreateCommand(sql);
        command.Parameters.AddWithValue(dispatchId);
        return (T)command.ExecuteScalar()!;
    }
}
