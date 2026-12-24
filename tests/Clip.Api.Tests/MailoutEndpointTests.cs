using System.Net;
using System.Net.Http.Json;

using Clip.Api.Apps;
using Clip.Api.Mail;
using Clip.Api.Mailouts;
using Clip.Cli.Apps;

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace Clip.Api.Tests;

/// <summary>
/// One migrated throwaway database for the class, holding two apps: Mailer, which the tests
/// sign in as, and Learning, which owns nothing Mailer should be able to see.
/// </summary>
public sealed class MailoutDatabase : IDisposable
{
    internal ThrowawayDatabase? Database { get; }

    public NpgsqlDataSource? DataSource { get; }

    public Guid MailerId { get; }

    public Guid LearningId { get; }

    public MailoutDatabase()
    {
        Database = ThrowawayDatabase.TryCreate();
        if (Database is null) return;

        Database.Migrate();

        var admin = new AppAdmin(Database.ConnectionString);
        MailerId = admin.AddApp("mailer", "Globex Mail");
        LearningId = admin.AddApp("learning", "Learning");

        DataSource = NpgsqlDataSource.Create(Database.ConnectionString);
    }

    public void Dispose()
    {
        DataSource?.Dispose();
        Database?.Dispose();
    }
}

/// <summary>
/// Mailouts as an app meets them: the real endpoints, the real store, a real database.
/// Each test is a no-op on a machine without Postgres.
/// </summary>
public sealed class MailoutEndpointTests : IClassFixture<ClipApiFactory>, IClassFixture<MailoutDatabase>
{
    private readonly ClipApiFactory _factory;
    private readonly MailoutDatabase _database;

    public MailoutEndpointTests(ClipApiFactory factory, MailoutDatabase database)
    {
        _factory = factory;
        _database = database;
    }

    private bool NoDatabase => _database.DataSource is null;

    [Fact]
    public async Task A_new_mailout_is_stored_with_every_recipient_pending()
    {
        if (NoDatabase) return;
        var client = ClientFor(_database.MailerId);

        var response = await client.PostAsJsonAsync("mailouts", Request("stored"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var mailout = await response.Content.ReadFromJsonAsync<MailoutResponse>();
        Assert.NotNull(mailout);
        Assert.Equal(TestIds.Mailout("stored"), mailout.MailoutId);
        Assert.Equal("November newsletter", mailout.Label);
        Assert.Equal(MailoutState.Ready, mailout.State);
        Assert.Equal("mg.globex.example", mailout.Sender.Domain);
        Assert.Equal("Globex Mail", mailout.Sender.FromName);
        Assert.Equal(2, mailout.DeliveryCount);
        Assert.Equal(new Dictionary<string, int> { ["pending"] = 2 }, mailout.Deliveries);
        Assert.EndsWith($"/mailouts/{mailout.MailoutId}", response.Headers.Location?.ToString());

        // Reading it back by id gives the same thing.
        var read = await client.GetFromJsonAsync<MailoutResponse>($"mailouts/{mailout.MailoutId}");
        Assert.Equal(mailout.MailoutId, read!.MailoutId);
        Assert.Equal(2, read.DeliveryCount);

        // Each recipient is stored under the id the app gave it.
        var deliveries = await client.GetFromJsonAsync<DeliveryListResponse>(
            $"mailouts/{mailout.MailoutId}/deliveries");
        Assert.Equal(
            [TestIds.Delivery("stored", 1), TestIds.Delivery("stored", 2)],
            deliveries!.Items.Select(x => x.DeliveryId));

        // What was stored is what was sent, with a recipient's own wording kept beside the
        // mailout's and absent where it had none.
        var stored = await Scalar<string>(
            """
            select string_agg(
                delivery_address || '|' || coalesce(delivery_name, '-') || '|'
                    || array_to_string(delivery_cc, ',') || '|' || coalesce(delivery_subject, '-'),
                ';' order by delivery_number)
            from public.delivery where mailout_id = $1
            """, mailout.MailoutId);

        Assert.Equal("ana@example.org|Ana||-;ben@example.org|-|boss@example.org|Just for Ben", stored);

        Assert.Equal(
            "mailgun-webhooks-dev-e03",
            await Scalar<string>(
                "select mailout_variables ->> 'queue-name' from public.mailout where mailout_id = $1",
                mailout.MailoutId));
    }

    [Fact]
    public async Task Sending_the_same_mailout_again_returns_the_first_one()
    {
        if (NoDatabase) return;
        var client = ClientFor(_database.MailerId);

        var first = await client.PostAsJsonAsync("mailouts", Request("replayed"));
        var again = await client.PostAsJsonAsync("mailouts", Request("replayed"));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);

        var original = await first.Content.ReadFromJsonAsync<MailoutResponse>();
        var replay = await again.Content.ReadFromJsonAsync<MailoutResponse>();

        Assert.Equal(original!.MailoutId, replay!.MailoutId);

        // And nobody is in it twice.
        Assert.Equal(2L, await Scalar<long>(
            "select count(*) from public.delivery where mailout_id = $1", original.MailoutId));
    }

    [Fact]
    public async Task The_same_id_with_different_content_is_a_conflict()
    {
        if (NoDatabase) return;
        var client = ClientFor(_database.MailerId);

        var first = await client.PostAsJsonAsync("mailouts", Request("conflicted"));
        var original = await first.Content.ReadFromJsonAsync<MailoutResponse>();

        var changed = Request("conflicted");
        changed.Html = "<p>Something else entirely.</p>";
        var response = await client.PostAsJsonAsync("mailouts", changed);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);

        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Contains(original!.MailoutId.ToString(), problem!.Detail);

        // The first mailout is untouched.
        Assert.Equal("<p>Hello.</p>", await Scalar<string>(
            "select mailout_html from public.mailout where mailout_id = $1", original.MailoutId));
    }

    [Fact]
    public async Task Two_identical_requests_at_the_same_moment_make_one_mailout()
    {
        if (NoDatabase) return;
        var client = ClientFor(_database.MailerId);

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(_ => client.PostAsJsonAsync("mailouts", Request("raced"))));

        Assert.Equal(1, responses.Count(x => x.StatusCode == HttpStatusCode.Created));
        Assert.Equal(7, responses.Count(x => x.StatusCode == HttpStatusCode.OK));

        Assert.Equal(1L, await Scalar<long>(
            "select count(*) from public.mailout where mailout_id = $1", TestIds.Mailout("raced")));
        Assert.Equal(2L, await Scalar<long>(
            "select count(*) from public.delivery where mailout_id = $1", TestIds.Mailout("raced")));
    }

    [Fact]
    public async Task A_mailout_id_another_app_holds_is_refused_and_reveals_nothing()
    {
        if (NoDatabase) return;
        var mailer = ClientFor(_database.MailerId);
        var learning = ClientFor(_database.LearningId);

        var mine = await (await mailer.PostAsJsonAsync("mailouts", Request("claimed")))
            .Content.ReadFromJsonAsync<MailoutResponse>();

        // Learning sends the same request under the same id. It is refused even though the
        // content matches, because the mailout that holds the id is not Learning's.
        var theirs = await learning.PostAsJsonAsync("mailouts", Request("claimed"));
        Assert.Equal(HttpStatusCode.Conflict, theirs.StatusCode);
        var answer = await theirs.Content.ReadAsStringAsync();
        Assert.DoesNotContain("November newsletter", answer);
        Assert.DoesNotContain("\"state\"", answer);

        // Neither app can read the other's mailout.
        var own = await (await learning.PostAsJsonAsync("mailouts", Request("learning-own")))
            .Content.ReadFromJsonAsync<MailoutResponse>();

        Assert.Equal(HttpStatusCode.NotFound,
            (await learning.GetAsync($"mailouts/{mine!.MailoutId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await mailer.GetAsync($"mailouts/{own!.MailoutId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await mailer.GetAsync($"mailouts/{own.MailoutId}/deliveries")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await mailer.GetAsync($"mailouts/{Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task A_mailout_is_read_back_by_the_id_its_app_gave_it()
    {
        if (NoDatabase) return;
        var mailer = ClientFor(_database.MailerId);

        await mailer.PostAsJsonAsync("mailouts", Request("found-by-id"));

        var found = await mailer.GetFromJsonAsync<MailoutResponse>(
            $"mailouts/{TestIds.Mailout("found-by-id")}");
        Assert.Equal(2, found!.DeliveryCount);

        Assert.Equal(HttpStatusCode.NotFound,
            (await mailer.GetAsync($"mailouts/{TestIds.Mailout("never-submitted")}")).StatusCode);
    }

    [Fact]
    public async Task A_delivery_id_another_mailout_holds_refuses_the_whole_mailout()
    {
        if (NoDatabase) return;
        var client = ClientFor(_database.MailerId);

        await client.PostAsJsonAsync("mailouts", Request("first-holder"));

        var request = Request("second-holder");
        request.Recipients![1].DeliveryId = TestIds.Delivery("first-holder", 1);

        var response = await client.PostAsJsonAsync("mailouts", request);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains(
            TestIds.Delivery("first-holder", 1).ToString(),
            (await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);

        // Recipient 1 had an id of its own, and it was not kept either.
        Assert.Equal(0L, await Scalar<long>(
            "select count(*) from public.mailout where mailout_id = $1",
            TestIds.Mailout("second-holder")));
        Assert.Equal(0L, await Scalar<long>(
            "select count(*) from public.delivery where delivery_id = $1",
            TestIds.Delivery("second-holder", 1)));
    }

    [Fact]
    public async Task Deliveries_page_in_the_order_they_were_submitted()
    {
        if (NoDatabase) return;
        var client = ClientFor(_database.MailerId);

        var request = Request("paged");
        request.Recipients =
        [
            .. Enumerable.Range(1, 5).Select(i => new RecipientRequest
            {
                DeliveryId = TestIds.Delivery("paged", i),
                To = $"person{i}@example.org"
            })
        ];

        var mailout = await (await client.PostAsJsonAsync("mailouts", request))
            .Content.ReadFromJsonAsync<MailoutResponse>();
        var url = $"mailouts/{mailout!.MailoutId}/deliveries";

        static Guid[] Ids(params int[] recipients) =>
            [.. recipients.Select(i => TestIds.Delivery("paged", i))];

        var first = await client.GetFromJsonAsync<DeliveryListResponse>($"{url}?take=2");
        Assert.Equal(Ids(1, 2), first!.Items.Select(x => x.DeliveryId));
        Assert.All(first.Items, x => Assert.Equal(DeliveryStatus.Pending, x.Status));
        Assert.NotNull(first.Next);

        var second = await client.GetFromJsonAsync<DeliveryListResponse>($"{url}?take=2&after={first.Next}");
        Assert.Equal(Ids(3, 4), second!.Items.Select(x => x.DeliveryId));

        var last = await client.GetFromJsonAsync<DeliveryListResponse>($"{url}?take=2&after={second.Next}");
        Assert.Equal(Ids(5), last!.Items.Select(x => x.DeliveryId));
        Assert.Null(last.Next);

        // A page that ends exactly on the last row is still the last page.
        var exact = await client.GetFromJsonAsync<DeliveryListResponse>($"{url}?take=5");
        Assert.Equal(5, exact!.Items.Count);
        Assert.Null(exact.Next);

        Assert.Equal(5, (await client.GetFromJsonAsync<DeliveryListResponse>($"{url}?status=pending"))!.Items.Count);
        Assert.Empty((await client.GetFromJsonAsync<DeliveryListResponse>($"{url}?status=queued"))!.Items);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"{url}?status=lost")).StatusCode);
    }

    [Fact]
    public async Task A_bad_mailout_is_refused_whole_with_every_error_named()
    {
        if (NoDatabase) return;
        var client = ClientFor(_database.MailerId);

        var request = Request("refused");
        request.Sender!.FromAddress = "ceo@example.org";
        request.Recipients![0].To = "not an address";

        var response = await client.PostAsJsonAsync("mailouts", request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Equal(["recipients[0].to", "sender.fromAddress"], problem!.Errors.Keys.Order());

        Assert.Equal(0L, await Scalar<long>(
            "select count(*) from public.mailout where mailout_id = $1", TestIds.Mailout("refused")));
    }

    [Fact]
    public async Task A_domain_the_app_was_not_granted_is_forbidden()
    {
        if (NoDatabase) return;
        var client = ClientFor(_database.MailerId);

        var request = Request("forbidden");
        request.Sender = new SenderRequest { Domain = "acmemail.example", FromAddress = "noreply@acmemail.example" };

        var response = await client.PostAsJsonAsync("mailouts", request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0L, await Scalar<long>(
            "select count(*) from public.mailout where mailout_id = $1", TestIds.Mailout("forbidden")));
    }

    [Fact]
    public async Task A_domain_the_active_courier_cannot_send_from_is_refused_at_the_door()
    {
        if (NoDatabase) return;

        // Mailgun is active here and holds credentials for mg.globex.example only; the app
        // has been granted globexmail.example as well.
        var client = ClientFor(_database.MailerId, new CourierSettings
        {
            Active = Couriers.Mailgun,
            Mailgun = { Domains = [new() { Domain = "mg.globex.example", ApiKey = "key-mailer" }] }
        });

        var request = Request("uncarried");
        request.Sender = new SenderRequest { Domain = "globexmail.example", FromAddress = "noreply@globexmail.example" };

        var response = await client.PostAsJsonAsync("mailouts", request);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(HttpStatusCode.Created,
            (await client.PostAsJsonAsync("mailouts", Request("carried"))).StatusCode);
    }

    [Fact]
    public async Task A_mailout_needs_a_key()
    {
        var response = await _factory.CreateClient().PostAsJsonAsync("mailouts", Request("anonymous"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static MailoutRequest Request(string name)
    {
        var request = MailoutValidatorTests.Valid(name);
        request.Recipients![1].Subject = "Just for Ben";
        return request;
    }

    private HttpClient ClientFor(Guid appId, CourierSettings? couriers = null)
    {
        var record = TestApps.Mailer();
        record.AppId = appId;

        var client = _factory
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<IAppKeyStore>(new FakeAppKeyStore(record));
                services.AddSingleton(_database.DataSource!);

                if (couriers is not null)
                    services.AddSingleton(couriers);
            }))
            .CreateClient();

        client.DefaultRequestHeaders.Authorization = TestApps.Bearer();
        return client;
    }

    private async Task<T> Scalar<T>(string sql, object parameter)
    {
        await using var command = _database.DataSource!.CreateCommand(sql);
        command.Parameters.AddWithValue(parameter);
        return (T)(await command.ExecuteScalarAsync())!;
    }
}
