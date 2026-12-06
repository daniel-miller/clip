using Clip.Api.Attachments;
using Clip.Api.Delivering;
using Clip.Api.Dispatches;
using Clip.Api.Mail;

using Microsoft.Extensions.Logging.Abstractions;

namespace Clip.Api.Tests;

public sealed class RecipientAllowListTests
{
    [Fact]
    public void An_empty_list_allows_everyone()
    {
        var list = new RecipientAllowList([]);

        Assert.True(list.IsOpen);
        Assert.True(list.Allows("anyone@anywhere.example"));
        Assert.True(new RecipientAllowList(null).IsOpen);
        Assert.True(new RecipientAllowList(["", "  "]).IsOpen);
    }

    [Theory]
    [InlineData("tester@example.org", true)]
    [InlineData("TESTER@Example.ORG", true)]
    [InlineData("\"The Tester\" <tester@example.org>", true)]
    [InlineData("other@example.org", false)]
    [InlineData("anyone@globex.example", true)]
    [InlineData("\"Anyone\" <anyone@Globex.example>", true)]
    [InlineData("anyone@mail.globex.example", false)]      // a subdomain is a different domain
    [InlineData("anyone@notglobex.example", false)]
    [InlineData("tester@example.org.evil.example", false)]
    public void A_list_allows_its_addresses_and_its_domains_and_nothing_else(string recipient, bool expected)
    {
        var list = new RecipientAllowList([" tester@example.org ", "@globex.example"]);

        Assert.False(list.IsOpen);
        Assert.Equal(expected, list.Allows(recipient));
    }
}

public sealed class AllowListCourierTests
{
    private static CourierMessage To(string to) => new()
    {
        DeliveryId = Guid.NewGuid(),
        Domain = "mg.globex.example",
        From = "noreply@mg.globex.example",
        To = to,
        Cc = ["boss@real-customer.example", "tester@example.org"],
        Bcc = ["audit@real-customer.example"],
        Subject = "Hello",
        Text = "Hello."
    };

    [Fact]
    public async Task Mail_to_an_allowed_recipient_is_sent_without_the_copies_that_are_not()
    {
        var real = new FakeCourier();
        var shredder = new FakeCourier { Sends = false };
        var courier = new AllowListCourier(real, shredder, new RecipientAllowList(["tester@example.org"]));

        var result = await courier.SendAsync(To("\"Tester\" <tester@example.org>"));

        Assert.True(result.Accepted);
        Assert.Null(result.CarriedBy);
        Assert.Null(result.Sent);

        var sent = Assert.Single(real.Sent);
        Assert.Equal(["tester@example.org"], sent.Cc);
        Assert.Empty(sent.Bcc);
        Assert.Empty(shredder.Sent);
    }

    [Fact]
    public async Task Mail_to_anyone_else_is_shredded_and_says_so()
    {
        var real = new FakeCourier();
        var shredder = new ShredderCourier(new ShredderOptions(), NullLogger<ShredderCourier>.Instance);
        var courier = new AllowListCourier(real, shredder, new RecipientAllowList(["tester@example.org"]));

        var result = await courier.SendAsync(To("customer@real-customer.example"));

        Assert.True(result.Accepted);
        Assert.Equal("shredder", result.CarriedBy);
        Assert.False(result.Sent);
        Assert.EndsWith("@shredder.invalid>", result.MessageId);
        Assert.Empty(real.Sent);
    }

    [Fact]
    public void A_deployment_with_an_allow_list_wraps_mailgun_and_one_without_does_not()
    {
        var settings = new CourierSettings
        {
            Active = Couriers.Mailgun,
            Mailgun = { Domains = [new() { Domain = "mg.globex.example", ApiKey = "key" }] }
        };

        Assert.IsType<MailgunCourier>(Build(settings));

        settings.AllowedRecipients = ["@globex.example"];
        var guarded = Assert.IsType<AllowListCourier>(Build(settings));

        // It still presents itself as Mailgun: same name, same domains, and it sends.
        Assert.Equal("mailgun", guarded.Name);
        Assert.True(guarded.Sends);
        Assert.True(guarded.Carries("mg.globex.example"));
        Assert.False(guarded.Carries("acmemail.example"));

        // The shredder is never wrapped: it reaches nobody already.
        Assert.IsType<ShredderCourier>(new Couriers(settings, new OneClient(), NullLoggerFactory.Instance)
            .Build(Couriers.Shredder));
    }

    private static ICourier Build(CourierSettings settings) =>
        new Couriers(settings, new OneClient(), NullLoggerFactory.Instance).Active();

    private sealed class OneClient : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }
}

/// <summary>
/// Pacing against a real database: how many messages one domain has with the courier at once,
/// and what happens when the courier says a domain is going too fast. Each test is a no-op on
/// a machine without Postgres.
/// </summary>
public sealed class DomainPacingTests : IClassFixture<DispatchDatabase>
{
    private readonly DispatchDatabase _database;
    private readonly TestClock _clock = new();
    private readonly FakeCourier _courier = new();
    private readonly WorkerSettings _settings = new() { BatchSize = 40, Concurrency = 3 };
    private readonly DomainGate _gate;

    public DomainPacingTests(DispatchDatabase database)
    {
        _database = database;
        _gate = new DomainGate(_settings, _clock);

        if (database.DataSource is not null)
            Execute("update public.delivery set delivery_status = 'cancelled' where delivery_status in ('pending', 'sending')");
    }

    private bool NoDatabase => _database.DataSource is null;

    [Fact]
    public async Task One_domain_never_has_more_than_its_limit_with_the_courier_and_two_domains_do_not_share_it()
    {
        if (NoDatabase) return;
        await Submit("paced-mailer", "mg.globex.example", 20);
        await Submit("paced-globex", "globexmail.example", 20);
        _courier.Takes = TimeSpan.FromMilliseconds(40);

        Assert.Equal(40, await Pump().RunOnceAsync());

        Assert.Equal(40, _courier.Sent.Count);

        // Each domain reached its limit of three and never passed it.
        Assert.Equal(3, _courier.Peak["mg.globex.example"]);
        Assert.Equal(3, _courier.Peak["globexmail.example"]);
    }

    [Fact]
    public async Task The_limit_holds_across_two_pumps_sharing_one_gate()
    {
        if (NoDatabase) return;
        await Submit("paced-shared", "mg.globex.example", 40);
        _settings.BatchSize = 20;
        _courier.Takes = TimeSpan.FromMilliseconds(30);

        // Two workers in one process, as the worker and a request in the immediate lane are.
        var totals = await Task.WhenAll(Pump().RunOnceAsync(), Pump().RunOnceAsync());

        Assert.Equal(40, totals.Sum());
        Assert.Equal(3, _courier.Peak["mg.globex.example"]);
    }

    [Fact]
    public async Task A_domain_told_to_slow_down_is_left_alone_and_other_domains_carry_on()
    {
        if (NoDatabase) return;
        var throttled = await Submit("throttled", "mg.globex.example", 10);
        var other = await Submit("unaffected", "globexmail.example", 5);
        _settings.Concurrency = 1;
        _settings.MaxAttempts = 1;

        // Mailgun refuses everything from one domain, however often it is asked.
        _courier.Answer = message => message.Domain == "mg.globex.example"
            ? CourierResult.TooFast("429 Too Many Requests: rate limit exceeded", TimeSpan.FromSeconds(120))
            : CourierResult.Queued($"<{message.DeliveryId:N}@fake>");

        Assert.Equal(15, await Pump().RunOnceAsync());

        // Asked once. The other nine were put back without troubling the courier again.
        Assert.Equal(1, _courier.Sent.Count(x => x.Domain == "mg.globex.example"));
        Assert.Equal(5, _courier.Sent.Count(x => x.Domain == "globexmail.example"));

        // Nothing was failed, though one attempt is all a delivery is normally allowed here:
        // the courier never judged these messages.
        Assert.Equal(10L, Scalar<long>(
            "select count(*) from public.delivery where dispatch_id = $1 and delivery_status = 'pending'", throttled));
        Assert.Equal("completed", Scalar<string>(
            "select dispatch_state from public.dispatch where dispatch_id = $1", other));
        Assert.NotNull(_gate.PausedUntil("mg.globex.example"));
        Assert.Null(_gate.PausedUntil("globexmail.example"));

        // For the two minutes Mailgun asked for, the domain is not even claimed from.
        _clock.Advance(TimeSpan.FromSeconds(119));
        Assert.Equal(0, await Pump().RunOnceAsync());
        Assert.Equal(1, _courier.Sent.Count(x => x.Domain == "mg.globex.example"));

        // Then Mailgun relents, and everything goes.
        _courier.Answer = message => CourierResult.Queued($"<{message.DeliveryId:N}@fake>");
        _clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(10, await Pump().RunOnceAsync());

        Assert.Equal(10L, Scalar<long>(
            "select count(*) from public.delivery where dispatch_id = $1 and delivery_status = 'queued'", throttled));
        Assert.Null(_gate.PausedUntil("mg.globex.example"));
    }

    [Fact]
    public async Task Without_a_retry_after_the_configured_wait_is_used()
    {
        if (NoDatabase) return;
        await Submit("throttled-silently", "mg.globex.example", 2);
        _settings.ThrottleSeconds = 45;
        _courier.Answer = _ => CourierResult.TooFast("429 Too Many Requests", retryAfter: null);

        await Pump().RunOnceAsync();

        var until = _gate.PausedUntil("mg.globex.example");
        Assert.NotNull(until);
        Assert.Equal(_clock.Now.UtcDateTime.AddSeconds(45), until.Value, TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task Off_the_allow_list_a_delivery_is_shredded_and_on_it_a_delivery_is_sent()
    {
        if (NoDatabase) return;
        var dispatchId = await Submit("allow-listed", "mg.globex.example", 3);

        var guarded = new AllowListCourier(
            _courier,
            new ShredderCourier(new ShredderOptions(), NullLogger<ShredderCourier>.Instance),
            new RecipientAllowList(["person2@example.org"]));

        Assert.Equal(3, await Pump(new Fixed(guarded)).RunOnceAsync());

        Assert.Equal(
            "person1:shredded:shredder,person2:queued:fake,person3:shredded:shredder",
            Scalar<string>(
                """
                select string_agg(
                    split_part(delivery_address, '@', 1) || ':' || delivery_status || ':' || delivery_courier,
                    ',' order by delivery_number)
                from public.delivery where dispatch_id = $1
                """, dispatchId));

        Assert.Equal("person2@example.org", Assert.Single(_courier.Sent).To);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private sealed class Fixed(ICourier courier) : ICourierSource
    {
        public ICourier Active() => courier;
    }

    private DeliveryPump Pump(ICourierSource? couriers = null) => new(
        new DeliveryQueue(_database.DataSource!), couriers ?? _courier,
        new AttachmentFiles(new AttachmentSettings()), _gate, _settings, _clock,
        NullLogger<DeliveryPump>.Instance);

    private async Task<Guid> Submit(string name, string domain, int recipients)
    {
        var request = DispatchValidatorTests.Valid(name);
        request.Sender = new SenderRequest { Domain = domain, FromAddress = $"noreply@{domain}" };
        request.Recipients =
        [
            .. Enumerable.Range(1, recipients).Select(i => new RecipientRequest
            {
                DeliveryId = TestIds.Delivery(name, i),
                To = $"person{i}@example.org"
            })
        ];

        var (dispatch, errors) = DispatchValidator.Validate(request);
        Assert.Empty(errors);

        var result = await new DispatchStore(_database.DataSource!).CreateAsync(_database.MailerId, dispatch!);
        return result.Dispatch!.DispatchId;
    }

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
