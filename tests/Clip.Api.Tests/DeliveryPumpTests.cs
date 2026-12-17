using System.Collections.Concurrent;

using Clip.Api.Attachments;
using Clip.Api.Delivering;
using Clip.Api.Dispatches;
using Clip.Api.Mail;

using Microsoft.Extensions.Logging.Abstractions;

namespace Clip.Api.Tests;

/// <summary>A clock a test sets and moves.</summary>
internal sealed class TestClock : TimeProvider
{
    // Starts a minute ahead of the real time, because rows the database stamps on insert
    // carry the real time and have to be in this clock's past to be due.
    public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow.AddMinutes(1);

    public override DateTimeOffset GetUtcNow() => Now;

    public void Advance(TimeSpan by) => Now += by;
}

/// <summary>A courier that remembers what it was given and answers as it is told to.</summary>
internal sealed class FakeCourier : ICourier, ICourierSource
{
    public ConcurrentQueue<CourierMessage> Sent { get; } = new();

    public Func<CourierMessage, CourierResult> Answer { get; set; } =
        message => CourierResult.Queued($"<{message.DeliveryId:N}@fake>");

    public string Name => "fake";

    public bool Sends { get; set; } = true;

    public bool Carries(string domain) => true;

    public Task<ICourier> ActiveAsync(CancellationToken ct = default) => Task.FromResult<ICourier>(this);

    /// <summary>How long each send takes, to make sends overlap for real.</summary>
    public TimeSpan Takes { get; set; } = TimeSpan.Zero;

    /// <summary>The most messages from one domain that were with the courier at the same moment.</summary>
    public ConcurrentDictionary<string, int> Peak { get; } = new();

    private readonly ConcurrentDictionary<string, int> _inFlight = new();

    public async Task<CourierResult> SendAsync(
        CourierMessage message, CancellationToken cancellationToken = default)
    {
        var now = _inFlight.AddOrUpdate(message.Domain, 1, (_, count) => count + 1);
        Peak.AddOrUpdate(message.Domain, now, (_, peak) => Math.Max(peak, now));

        try
        {
            // Give up the thread, so sends in a batch really do overlap.
            if (Takes > TimeSpan.Zero)
                await Task.Delay(Takes, cancellationToken);
            else
                await Task.Yield();

            Sent.Enqueue(message);
            return Answer(message);
        }
        finally
        {
            _inFlight.AddOrUpdate(message.Domain, 0, (_, count) => count - 1);
        }
    }
}

/// <summary>
/// The worker against a real database: claiming, sending, retrying and recovering. Each test
/// is a no-op on a machine without Postgres.
/// </summary>
public sealed class DeliveryPumpTests : IClassFixture<DispatchDatabase>
{
    private readonly DispatchDatabase _database;
    private readonly TestClock _clock = new();
    private readonly FakeCourier _courier = new();
    private readonly WorkerSettings _settings = new() { BatchSize = 10, Concurrency = 4 };

    private readonly DomainGate _gate;

    public DeliveryPumpTests(DispatchDatabase database)
    {
        _database = database;
        _gate = new DomainGate(_settings, _clock);

        // Tests in this class share a database, and a pump claims whatever is due. Anything
        // an earlier test left waiting is put out of reach first.
        if (database.DataSource is not null)
            Execute("update public.delivery set delivery_status = 'cancelled' where delivery_status in ('pending', 'sending')");
    }

    private bool NoDatabase => _database.DataSource is null;

    [Fact]
    public async Task A_pass_sends_what_is_due_and_completes_the_dispatch()
    {
        if (NoDatabase) return;
        var dispatchId = await Submit("sent");

        var claimed = await Pump().RunOnceAsync();

        Assert.Equal(2, claimed);
        Assert.Equal(0, await Pump().RunOnceAsync());

        Assert.Equal("r-1:queued:1,r-2:queued:1", Summary(dispatchId));
        Assert.Equal("completed", Scalar<string>(
            "select dispatch_state from public.dispatch where dispatch_id = $1", dispatchId));
        Assert.NotNull(Scalar<object>(
            "select dispatch_completed_at from public.dispatch where dispatch_id = $1", dispatchId));

        // The courier's identifier and name are kept, and nothing is left claimed.
        Assert.Equal(2L, Scalar<long>(
            """
            select count(*) from public.delivery
            where dispatch_id = $1 and delivery_courier = 'fake'
              and delivery_courier_message_id like '<%@fake>' and delivery_sent_at is not null
              and delivery_claimed_at is null and delivery_claimed_by is null
            """, dispatchId));
    }

    [Fact]
    public async Task The_message_is_built_from_the_dispatch_and_the_recipients_own_wording()
    {
        if (NoDatabase) return;
        await Submit("worded");

        await Pump().RunOnceAsync();

        var ana = Assert.Single(_courier.Sent, x => x.To.Contains("ana@example.org"));
        var ben = Assert.Single(_courier.Sent, x => x.To.Contains("ben@example.org"));

        Assert.Equal("mg.globex.example", ana.Domain);
        Assert.Equal("\"Globex Mail\" <noreply@mg.globex.example>", ana.From);
        Assert.Equal("\"Ana\" <ana@example.org>", ana.To);
        Assert.Equal("November news", ana.Subject);
        Assert.Equal("<p>Hello.</p>", ana.Html);
        Assert.Equal("Post Office", ana.Tag);
        Assert.Equal("mailgun-webhooks-dev-e03", ana.Variables["queue-name"]);
        Assert.Empty(ana.Cc);

        // Ben has no display name, his own subject, the shared body, and a copy to his boss.
        Assert.Equal("ben@example.org", ben.To);
        Assert.Equal("Just for Ben", ben.Subject);
        Assert.Equal("<p>Hello.</p>", ben.Html);
        Assert.Equal(["boss@example.org"], ben.Cc);
    }

    [Fact]
    public async Task A_courier_that_does_not_send_leaves_deliveries_shredded()
    {
        if (NoDatabase) return;
        var dispatchId = await Submit("shredded");
        _courier.Sends = false;

        await Pump().RunOnceAsync();

        Assert.Equal("r-1:shredded:1,r-2:shredded:1", Summary(dispatchId));
    }

    [Fact]
    public async Task Two_workers_on_one_database_send_every_delivery_exactly_once()
    {
        if (NoDatabase) return;
        var dispatchId = await Submit("raced", recipients: 300);
        _settings.BatchSize = 7;

        async Task<int> Drain(DeliveryPump pump)
        {
            var total = 0;
            for (var claimed = await pump.RunOnceAsync(); claimed > 0; claimed = await pump.RunOnceAsync())
                total += claimed;
            return total;
        }

        var totals = await Task.WhenAll(
            Task.Run(() => Drain(Pump())),
            Task.Run(() => Drain(Pump())),
            Task.Run(() => Drain(Pump())));

        // Between them they claimed all 300, and each worker did some of the work.
        Assert.Equal(300, totals.Sum());
        Assert.All(totals, total => Assert.True(total > 0));

        // No delivery reached the courier twice, and none was missed.
        Assert.Equal(300, _courier.Sent.Count);
        Assert.Equal(300, _courier.Sent.Select(x => x.DeliveryId).Distinct().Count());

        Assert.Equal(300L, Scalar<long>(
            """
            select count(*) from public.delivery
            where dispatch_id = $1 and delivery_status = 'queued' and delivery_attempt_count = 1
            """, dispatchId));
        Assert.Equal("completed", Scalar<string>(
            "select dispatch_state from public.dispatch where dispatch_id = $1", dispatchId));
    }

    [Fact]
    public async Task A_worker_that_dies_mid_batch_has_its_deliveries_taken_back_and_sent()
    {
        if (NoDatabase) return;
        var dispatchId = await Submit("crashed", recipients: 5);

        // A worker claims three and is never heard from again.
        var abandoned = await Queue().ClaimAsync("dead-worker", 3, _clock.Now.UtcDateTime);
        Assert.Equal(3, abandoned.Count);

        // A live worker sends the two that are left, and cannot touch the three.
        Assert.Equal(2, await Pump().RunOnceAsync());
        Assert.Equal(0, await Pump().RunOnceAsync());
        Assert.Equal("ready", Scalar<string>(
            "select dispatch_state from public.dispatch where dispatch_id = $1", dispatchId));

        // Inside the lease nothing is taken back: the worker might only be slow.
        _clock.Advance(TimeSpan.FromSeconds(_settings.LeaseSeconds - 1));
        Assert.Equal(0, await Pump().ReleaseStaleAsync());

        // Once the lease has run out, the three come back and are sent.
        _clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(3, await Pump().ReleaseStaleAsync());
        Assert.Equal(3, await Pump().RunOnceAsync());

        Assert.Equal("r-1:queued:2,r-2:queued:2,r-3:queued:2,r-4:queued:1,r-5:queued:1", Summary(dispatchId));
        Assert.Equal(5, _courier.Sent.Count);
        Assert.Equal("completed", Scalar<string>(
            "select dispatch_state from public.dispatch where dispatch_id = $1", dispatchId));
    }

    [Fact]
    public async Task A_worker_presumed_dead_cannot_overwrite_what_its_replacement_did()
    {
        if (NoDatabase) return;
        var dispatchId = await Submit("overrun", recipients: 1);
        var queue = Queue();

        var slow = Assert.Single(await queue.ClaimAsync("slow-worker", 1, _clock.Now.UtcDateTime));

        _clock.Advance(TimeSpan.FromSeconds(_settings.LeaseSeconds + 1));
        await Pump().ReleaseStaleAsync();
        var replacement = Assert.Single(await queue.ClaimAsync("replacement", 1, _clock.Now.UtcDateTime));

        // The slow worker finally finishes. Its claim is no longer the current one.
        Assert.False(await queue.AcceptAsync(slow, "queued", "fake", "<late@fake>", _clock.Now.UtcDateTime));
        Assert.Equal("r-1:sending:2", Summary(dispatchId));

        Assert.True(await queue.AcceptAsync(replacement, "queued", "fake", "<first@fake>", _clock.Now.UtcDateTime));
        Assert.Equal("<first@fake>", Scalar<string>(
            "select delivery_courier_message_id from public.delivery where dispatch_id = $1", dispatchId));
    }

    [Fact]
    public async Task A_busy_courier_is_tried_again_later_and_then_given_up_on()
    {
        if (NoDatabase) return;
        var dispatchId = await Submit("retried", recipients: 1);
        _settings.MaxAttempts = 3;
        _courier.Answer = _ => CourierResult.Unavailable("429 Too Many Requests: slow down");

        // First attempt fails: back to pending, due in a minute, error kept.
        await Pump().RunOnceAsync();
        Assert.Equal("r-1:pending:1", Summary(dispatchId));
        Assert.Contains("429", Scalar<string>(
            "select delivery_error from public.delivery where dispatch_id = $1", dispatchId));

        // It is not picked up again until its time comes.
        _clock.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal(0, await Pump().RunOnceAsync());

        _clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(1, await Pump().RunOnceAsync());
        Assert.Equal("r-1:pending:2", Summary(dispatchId));

        // The wait after the second failure is five minutes, not one.
        _clock.Advance(TimeSpan.FromMinutes(4));
        Assert.Equal(0, await Pump().RunOnceAsync());

        // The third attempt is the last one allowed.
        _clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(1, await Pump().RunOnceAsync());
        Assert.Equal("r-1:failed:3", Summary(dispatchId));
        Assert.StartsWith("Gave up after 3 attempts.", Scalar<string>(
            "select delivery_error from public.delivery where dispatch_id = $1", dispatchId));

        Assert.Equal("completed", Scalar<string>(
            "select dispatch_state from public.dispatch where dispatch_id = $1", dispatchId));
        Assert.Equal(3, _courier.Sent.Count);
    }

    [Fact]
    public async Task A_retry_that_succeeds_clears_the_error()
    {
        if (NoDatabase) return;
        var dispatchId = await Submit("recovered", recipients: 1);

        _courier.Answer = _ => CourierResult.Unavailable("503 Service Unavailable");
        await Pump().RunOnceAsync();

        _courier.Answer = message => CourierResult.Queued($"<{message.DeliveryId:N}@fake>");
        _clock.Advance(TimeSpan.FromMinutes(2));
        await Pump().RunOnceAsync();

        Assert.Equal("r-1:queued:2", Summary(dispatchId));
        Assert.Equal(DBNull.Value, Scalar<object>(
            "select delivery_error from public.delivery where dispatch_id = $1", dispatchId));
    }

    [Fact]
    public async Task A_refusal_is_final_and_keeps_the_couriers_reason()
    {
        if (NoDatabase) return;
        var dispatchId = await Submit("refused");
        _courier.Answer = message => message.To.Contains("ana@")
            ? CourierResult.Refused("400 Bad Request: to parameter is not a valid address")
            : CourierResult.Queued("<ok@fake>");

        await Pump().RunOnceAsync();
        _clock.Advance(TimeSpan.FromHours(2));
        Assert.Equal(0, await Pump().RunOnceAsync());

        Assert.Equal("r-1:rejected:1,r-2:queued:1", Summary(dispatchId));
        Assert.Contains("not a valid address", Scalar<string>(
            "select delivery_error from public.delivery where dispatch_id = $1 order by delivery_number limit 1",
            dispatchId));
        Assert.Equal("completed", Scalar<string>(
            "select dispatch_state from public.dispatch where dispatch_id = $1", dispatchId));
    }

    [Fact]
    public async Task A_courier_that_throws_does_not_strand_the_delivery()
    {
        if (NoDatabase) return;
        var dispatchId = await Submit("thrown", recipients: 1);
        _courier.Answer = _ => throw new InvalidOperationException("the courier broke");

        await Pump().RunOnceAsync();

        Assert.Equal("r-1:pending:1", Summary(dispatchId));
        Assert.Contains("the courier broke", Scalar<string>(
            "select delivery_error from public.delivery where dispatch_id = $1", dispatchId));
    }

    [Fact]
    public async Task A_stale_claim_on_its_last_attempt_is_failed_and_not_sent_again()
    {
        if (NoDatabase) return;
        var dispatchId = await Submit("exhausted", recipients: 1);
        _settings.MaxAttempts = 1;

        await Queue().ClaimAsync("dead-worker", 1, _clock.Now.UtcDateTime);
        _clock.Advance(TimeSpan.FromSeconds(_settings.LeaseSeconds + 1));

        Assert.Equal(1, await Pump().ReleaseStaleAsync());
        Assert.Equal(0, await Pump().RunOnceAsync());
        Assert.Equal("r-1:failed:1", Summary(dispatchId));
        Assert.Empty(_courier.Sent);
    }

    [Theory]
    [InlineData("held")]
    [InlineData("open")]
    [InlineData("cancelled")]
    public async Task Only_a_ready_dispatch_is_sent(string state)
    {
        if (NoDatabase) return;
        var dispatchId = await Submit($"state-{state}");
        Execute($"update public.dispatch set dispatch_state = '{state}' where dispatch_id = '{dispatchId}'");

        Assert.Equal(0, await Pump().RunOnceAsync());
        Assert.Equal("r-1:pending:0,r-2:pending:0", Summary(dispatchId));
    }

    [Fact]
    public async Task A_dispatch_scheduled_for_later_waits_for_its_time()
    {
        if (NoDatabase) return;
        var dispatchId = await Submit("scheduled");
        var due = _clock.Now.AddHours(3);
        Execute($"update public.dispatch set dispatch_send_at = '{due:O}' where dispatch_id = '{dispatchId}'");

        Assert.Equal(0, await Pump().RunOnceAsync());

        _clock.Advance(TimeSpan.FromHours(3) - TimeSpan.FromSeconds(1));
        Assert.Equal(0, await Pump().RunOnceAsync());

        _clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(2, await Pump().RunOnceAsync());
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 5)]
    [InlineData(3, 15)]
    [InlineData(4, 60)]
    [InlineData(9, 60)]
    public void The_wait_grows_with_each_failed_attempt(int attempt, int minutes)
    {
        Assert.Equal(TimeSpan.FromMinutes(minutes), new WorkerSettings().RetryDelay(attempt));
    }

    [Fact]
    public void Worker_settings_below_one_are_named()
    {
        var settings = new WorkerSettings { BatchSize = 0, LeaseSeconds = -5 };

        Assert.Equal(
            [
                "Clip:Worker:BatchSize is 0; it must be at least 1.",
                "Clip:Worker:LeaseSeconds is -5; it must be at least 1."
            ],
            settings.Problems());
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private DeliveryQueue Queue() => new(_database.DataSource!);

    private DeliveryPump Pump() =>
        new(Queue(), _courier, new AttachmentFiles(new AttachmentSettings()), _gate, _settings, _clock,
            NullLogger<DeliveryPump>.Instance);

    private async Task<Guid> Submit(string name, int? recipients = null)
    {
        var request = DispatchValidatorTests.Valid(name);
        request.Recipients![1].Subject = "Just for Ben";

        if (recipients is not null)
            request.Recipients =
            [
                .. Enumerable.Range(1, recipients.Value).Select(i => new RecipientRequest
                {
                    DeliveryId = TestIds.Delivery(name, i),
                    To = $"person{i}@example.org"
                })
            ];

        var (dispatch, errors) = DispatchValidator.Validate(request);
        Assert.Empty(errors);

        var result = await new DispatchStore(_database.DataSource!)
            .CreateAsync(_database.MailerId, dispatch!);

        Assert.Equal(CreateOutcome.Created, result.Outcome);
        return result.Dispatch!.DispatchId;
    }

    /// <summary>
    /// Each delivery as r-position:status:attempts, in submission order. The first recipient
    /// submitted is r-1.
    /// </summary>
    private string Summary(Guid dispatchId) => Scalar<string>(
        """
        select string_agg(
            'r-' || position || ':' || delivery_status || ':' || delivery_attempt_count,
            ',' order by position)
        from (
            select delivery_status, delivery_attempt_count,
                   row_number() over (order by delivery_number) as position
            from public.delivery where dispatch_id = $1
        ) d
        """, dispatchId);

    private T Scalar<T>(string sql, Guid dispatchId)
    {
        using var command = _database.DataSource!.CreateCommand(sql);
        command.Parameters.AddWithValue(dispatchId);
        return (T)command.ExecuteScalar()!;
    }

    private void Execute(string sql)
    {
        using var command = _database.DataSource!.CreateCommand(sql);
        command.ExecuteNonQuery();
    }
}
