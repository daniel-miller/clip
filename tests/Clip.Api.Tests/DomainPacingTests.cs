using Clip.Api.Attachments;
using Clip.Api.Delivering;
using Clip.Api.Dispatches;
using Clip.Api.Mail;
using Clip.Api.Operators;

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

    [Theory]
    [InlineData("\"The Tester\" <TESTER@example.org>", "tester@example.org")]
    [InlineData("anyone@GLOBEX.example", "@globex.example")]
    [InlineData("boss@globex.example", "boss@globex.example")]     // the address before its domain
    [InlineData("other@example.org", null)]
    public void It_names_the_entry_that_holds_a_recipient(string recipient, string? expected)
    {
        var list = new RecipientAllowList([" tester@example.org ", "@globex.example", "boss@globex.example"]);

        Assert.Equal(expected, list.EntryFor(recipient));
    }

    [Fact]
    public void An_empty_list_has_no_entry_to_name() =>
        Assert.Null(new RecipientAllowList([]).EntryFor("anyone@anywhere.example"));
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

        // It says which entry let the message through, and who was left off it.
        Assert.Equal(new DeliveryReason(DeliveryReason.AllowedRecipient, "tester@example.org"), result.Reason);
        Assert.Equal(["boss@real-customer.example", "audit@real-customer.example"], result.RemovedCopies);
    }

    [Fact]
    public async Task An_empty_list_sends_to_everyone_and_gives_no_reason()
    {
        var real = new FakeCourier();
        var courier = new AllowListCourier(real, new FakeCourier { Sends = false }, new RecipientAllowList([]));

        var result = await courier.SendAsync(To("customer@real-customer.example"));

        Assert.Equal(["boss@real-customer.example", "tester@example.org"], Assert.Single(real.Sent).Cc);
        Assert.Null(result.Reason);
        Assert.Empty(result.RemovedCopies);
    }

    [Fact]
    public async Task A_copy_left_out_twice_is_named_once()
    {
        var courier = new AllowListCourier(
            new FakeCourier(), new FakeCourier { Sends = false }, new RecipientAllowList(["tester@example.org"]));

        var result = await courier.SendAsync(To("tester@example.org") with
        {
            Cc = ["boss@real-customer.example"],
            Bcc = ["Boss@real-customer.example"]
        });

        Assert.Equal(["boss@real-customer.example"], result.RemovedCopies);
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
        Assert.Equal(new DeliveryReason(DeliveryReason.NotAllowed), result.Reason);
        Assert.Empty(result.RemovedCopies);
        Assert.Empty(real.Sent);
    }

    private static readonly AlwaysDeliverList Resets =
        new([new AlwaysDeliverRule { Client = "mailer", Tag = "password-reset" }]);

    private static CourierMessage Reset(
        string to, string? client = "mailer", string? tag = "password-reset", int size = 1) =>
        To(to) with { Client = client, Tag = tag, DispatchSize = size };

    [Fact]
    public async Task A_lone_message_whose_client_and_tag_are_always_delivered_reaches_anyone()
    {
        var real = new FakeCourier();
        var shredder = new FakeCourier { Sends = false };
        var courier = new AllowListCourier(
            real, shredder, new RecipientAllowList(["tester@example.org"]), Resets);

        var result = await courier.SendAsync(Reset("customer@real-customer.example"));

        Assert.True(result.Accepted);
        Assert.Equal(new DeliveryReason(DeliveryReason.AlwaysDelivered, "password-reset"), result.Reason);
        Assert.Equal(["boss@real-customer.example", "audit@real-customer.example"], result.RemovedCopies);
        Assert.Null(result.CarriedBy);
        Assert.Null(result.Sent);

        // The rule reaches the person the message is to, and nobody it copies.
        var sent = Assert.Single(real.Sent);
        Assert.Equal("customer@real-customer.example", sent.To);
        Assert.Equal(["tester@example.org"], sent.Cc);
        Assert.Empty(sent.Bcc);
        Assert.Empty(shredder.Sent);
    }

    [Theory]
    // A mailout that carries the tag.
    [InlineData("mailer", "password-reset", 40, DeliveryReason.NotAlone, "40")]
    // Another client's tag of the same name.
    [InlineData("learning", "password-reset", 1, DeliveryReason.NotAllowed, "password-reset")]
    // Another of the client's tags.
    [InlineData("mailer", "newsletter", 1, DeliveryReason.NotAllowed, "newsletter")]
    // No tag at all.
    [InlineData("mailer", null, 1, DeliveryReason.NotAllowed, null)]
    [InlineData("mailer", " ", 1, DeliveryReason.NotAllowed, null)]
    // A courier test, which has no dispatch.
    [InlineData(null, "password-reset", 0, DeliveryReason.NotAllowed, "password-reset")]
    public async Task Mail_no_rule_covers_is_still_shredded_and_says_why(
        string? client, string? tag, int size, string code, string? detail)
    {
        var real = new FakeCourier();
        var shredder = new FakeCourier { Sends = false };
        var courier = new AllowListCourier(
            real, shredder, new RecipientAllowList(["tester@example.org"]), Resets);

        var result = await courier.SendAsync(Reset("customer@real-customer.example", client, tag, size));

        Assert.Equal("fake", result.CarriedBy);
        Assert.False(result.Sent);
        Assert.Equal(new DeliveryReason(code, detail), result.Reason);

        // The shredder is told, so the file it keeps says why too.
        Assert.Equal(result.Reason, Assert.Single(shredder.Sent).ShreddedBecause);
        Assert.Empty(real.Sent);
    }

    [Fact]
    public async Task Mail_to_an_allowed_recipient_does_not_go_past_the_list_when_a_rule_covers_it()
    {
        var real = new FakeCourier();
        var courier = new AllowListCourier(
            real, new FakeCourier { Sends = false }, new RecipientAllowList(["tester@example.org"]), Resets);

        var result = await courier.SendAsync(Reset("tester@example.org"));

        Assert.Equal(DeliveryReason.AllowedRecipient, result.Reason?.Code);
        Assert.Single(real.Sent);
    }

    [Fact]
    public void A_rule_matches_its_client_and_tag_whatever_their_case_and_spacing()
    {
        var rules = new AlwaysDeliverList(
        [
            new AlwaysDeliverRule { Client = " Mailer ", Tag = " Password-Reset " },
            new AlwaysDeliverRule { Client = "learning", Tag = " " },
            null
        ]);

        Assert.True(rules.Covers(Reset("customer@real-customer.example", "mailer", "password-reset ")));
        Assert.False(rules.Covers(Reset("customer@real-customer.example", "learning", " ")));
        Assert.True(new AlwaysDeliverList([new AlwaysDeliverRule { Client = "mailer" }, null]).IsEmpty);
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
        Assert.IsType<ShredderCourier>(Of(settings).Build(Couriers.Shredder));
    }

    private static ICourier Build(CourierSettings settings) => Of(settings).Build(settings.ConfiguredName())!;

    private static Couriers Of(CourierSettings settings) => new(
        settings, new ActiveCourier(settings, new MemorySettingOverrides()),
        new AlwaysDeliverRules(settings, new MemoryAlwaysDeliverChanges()), new OneClient(),
        NullLoggerFactory.Instance);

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

    [Fact]
    public async Task A_lone_message_with_an_always_delivered_tag_goes_past_the_list_and_says_so()
    {
        if (NoDatabase) return;
        var reset = await Submit("always-reset", "mg.globex.example", 1, "password-reset");
        var mailout = await Submit("always-mailout", "mg.globex.example", 2, "password-reset");
        var other = await Submit(
            "always-other", "mg.globex.example", 1, "password-reset", _database.LearningId);

        var guarded = new AllowListCourier(
            _courier,
            new ShredderCourier(new ShredderOptions(), NullLogger<ShredderCourier>.Instance),
            new RecipientAllowList(["tester@example.org"]),
            new AlwaysDeliverList([new AlwaysDeliverRule { Client = "mailer", Tag = "password-reset" }]));

        Assert.Equal(4, await Pump(new Fixed(guarded)).RunOnceAsync());

        Assert.Equal("queued:fake:true", Outcomes(reset));
        Assert.Equal("shredded:shredder:false,shredded:shredder:false", Outcomes(mailout));
        Assert.Equal("shredded:shredder:false", Outcomes(other));
        Assert.Equal("person1@example.org", Assert.Single(_courier.Sent).To);

        // Whoever reads the dispatch sees why a stranger's mail was not shredded, and why a
        // mailout with the same tag was.
        Assert.Equal("always-delivered/password-reset", await Reasons(reset));
        Assert.Equal("not-alone/2,not-alone/2", await Reasons(mailout));
        Assert.Equal("not-allowed/password-reset", await Reasons(other));
    }

    [Fact]
    public async Task A_delivery_sent_without_its_copies_names_them()
    {
        if (NoDatabase) return;
        var dispatchId = await Submit("without-copies", "mg.globex.example", 1);
        Execute(
            $"""
            update public.delivery
            set delivery_cc = array['boss@real-customer.example', 'tester@example.org']
            where dispatch_id = '{dispatchId}'
            """);

        var guarded = new AllowListCourier(
            _courier, new FakeCourier { Sends = false },
            new RecipientAllowList(["person1@example.org", "tester@example.org"]));

        Assert.Equal(1, await Pump(new Fixed(guarded)).RunOnceAsync());

        var delivery = Assert.Single(await Deliveries(dispatchId));
        Assert.Equal(DeliveryReason.AllowedRecipient, delivery.Reason);
        Assert.Equal("person1@example.org", delivery.ReasonDetail);
        Assert.Equal(["boss@real-customer.example"], delivery.RemovedCopies);
    }

    [Fact]
    public async Task With_the_shredder_in_force_every_delivery_says_so()
    {
        if (NoDatabase) return;
        var dispatchId = await Submit("all-shredded", "mg.globex.example", 2, "password-reset");

        var shredder = new ShredderCourier(new ShredderOptions(), NullLogger<ShredderCourier>.Instance);
        Assert.Equal(2, await Pump(new Fixed(shredder)).RunOnceAsync());

        Assert.Equal("shredder/,shredder/", await Reasons(dispatchId));
    }

    [Fact]
    public async Task Where_everything_is_sent_there_is_no_reason_to_give()
    {
        if (NoDatabase) return;
        var dispatchId = await Submit("open", "mg.globex.example", 1);

        Assert.Equal(1, await Pump().RunOnceAsync());

        var delivery = Assert.Single(await Deliveries(dispatchId));
        Assert.Equal("queued", delivery.Status);
        Assert.Null(delivery.Reason);
        Assert.Empty(delivery.RemovedCopies);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    /// <summary>Each delivery of a dispatch as status:courier:past-the-list, in order.</summary>
    private string Outcomes(Guid dispatchId) => Scalar<string>(
        """
        select string_agg(
            delivery_status || ':' || delivery_courier || ':' || delivery_is_past_allow_list,
            ',' order by delivery_number)
        from public.delivery where dispatch_id = $1
        """, dispatchId);

    private async Task<List<OperatorDelivery>> Deliveries(Guid dispatchId) =>
        (await new OperatorReader(_database.DataSource!)
            .ListDeliveriesAsync(dispatchId, null, null, 1, 10))!.Items;

    /// <summary>Why each delivery of a dispatch was sent or shredded, as code/detail, in order.</summary>
    private async Task<string> Reasons(Guid dispatchId) =>
        string.Join(",", (await Deliveries(dispatchId)).Select(x => $"{x.Reason}/{x.ReasonDetail}"));

    private sealed class Fixed(ICourier courier) : ICourierSource
    {
        public Task<ICourier> ActiveAsync(CancellationToken ct = default) => Task.FromResult(courier);
    }

    private DeliveryPump Pump(ICourierSource? couriers = null) => new(
        new DeliveryQueue(_database.DataSource!), couriers ?? _courier,
        new AttachmentFiles(new AttachmentSettings()), _gate, _settings, _clock,
        NullLogger<DeliveryPump>.Instance);

    private async Task<Guid> Submit(
        string name, string domain, int recipients, string? tag = null, Guid? clientId = null)
    {
        var request = DispatchValidatorTests.Valid(name);
        request.Sender = new SenderRequest { Domain = domain, FromAddress = $"noreply@{domain}" };
        if (tag is not null)
            request.Tag = tag;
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

        var result = await new DispatchStore(_database.DataSource!)
            .CreateAsync(clientId ?? _database.MailerId, dispatch!);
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
