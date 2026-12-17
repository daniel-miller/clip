using System.Net;
using System.Net.Http.Json;

using Clip.Api.Clients;
using Clip.Api.Dispatches;
using Clip.Api.Mail;
using Clip.Cli.Clients;

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace Clip.Api.Tests;

/// <summary>
/// One migrated throwaway database for the class, holding two clients: Mailer, which the tests
/// sign in as, and Learning, which owns nothing Mailer should be able to see.
/// </summary>
public sealed class DispatchDatabase : IDisposable
{
    internal ThrowawayDatabase? Database { get; }

    public NpgsqlDataSource? DataSource { get; }

    public Guid MailerId { get; }

    public Guid LearningId { get; }

    public DispatchDatabase()
    {
        Database = ThrowawayDatabase.TryCreate();
        if (Database is null) return;

        Database.Migrate();

        var admin = new ClientAdmin(Database.ConnectionString);
        MailerId = admin.AddClient("mailer", "Globex Mail");
        LearningId = admin.AddClient("learning", "Learning");

        DataSource = NpgsqlDataSource.Create(Database.ConnectionString);
    }

    public void Dispose()
    {
        DataSource?.Dispose();
        Database?.Dispose();
    }
}

/// <summary>
/// Dispatches as a client meets them: the real endpoints, the real store, a real database.
/// Each test is a no-op on a machine without Postgres.
/// </summary>
public sealed class DispatchEndpointTests : IClassFixture<ClipApiFactory>, IClassFixture<DispatchDatabase>
{
    private readonly ClipApiFactory _factory;
    private readonly DispatchDatabase _database;

    public DispatchEndpointTests(ClipApiFactory factory, DispatchDatabase database)
    {
        _factory = factory;
        _database = database;
    }

    private bool NoDatabase => _database.DataSource is null;

    [Fact]
    public async Task A_new_dispatch_is_stored_with_every_recipient_pending()
    {
        if (NoDatabase) return;
        var client = ClientFor(_database.MailerId);

        var response = await client.PostAsJsonAsync("dispatches", Request("stored"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var dispatch = await response.Content.ReadFromJsonAsync<DispatchResponse>();
        Assert.NotNull(dispatch);
        Assert.Equal(TestIds.Dispatch("stored"), dispatch.DispatchId);
        Assert.Equal("November newsletter", dispatch.Label);
        Assert.Equal(DispatchState.Ready, dispatch.State);
        Assert.Equal("mg.globex.example", dispatch.Sender.Domain);
        Assert.Equal("Globex Mail", dispatch.Sender.FromName);
        Assert.Equal(2, dispatch.DeliveryCount);
        Assert.Equal(new Dictionary<string, int> { ["pending"] = 2 }, dispatch.Deliveries);
        Assert.EndsWith($"/dispatches/{dispatch.DispatchId}", response.Headers.Location?.ToString());

        // Reading it back by id gives the same thing.
        var read = await client.GetFromJsonAsync<DispatchResponse>($"dispatches/{dispatch.DispatchId}");
        Assert.Equal(dispatch.DispatchId, read!.DispatchId);
        Assert.Equal(2, read.DeliveryCount);

        // Each recipient is stored under the id the client gave it.
        var deliveries = await client.GetFromJsonAsync<DeliveryListResponse>(
            $"dispatches/{dispatch.DispatchId}/deliveries");
        Assert.Equal(
            [TestIds.Delivery("stored", 1), TestIds.Delivery("stored", 2)],
            deliveries!.Items.Select(x => x.DeliveryId));

        // What was stored is what was sent, with a recipient's own wording kept beside the
        // dispatch's and absent where it had none.
        var stored = await Scalar<string>(
            """
            select string_agg(
                delivery_address || '|' || coalesce(delivery_name, '-') || '|'
                    || array_to_string(delivery_cc, ',') || '|' || coalesce(delivery_subject, '-'),
                ';' order by delivery_number)
            from public.delivery where dispatch_id = $1
            """, dispatch.DispatchId);

        Assert.Equal("ana@example.org|Ana||-;ben@example.org|-|boss@example.org|Just for Ben", stored);

        Assert.Equal(
            "mailgun-webhooks-dev-e03",
            await Scalar<string>(
                "select dispatch_variables ->> 'queue-name' from public.dispatch where dispatch_id = $1",
                dispatch.DispatchId));
    }

    [Fact]
    public async Task Sending_the_same_dispatch_again_returns_the_first_one()
    {
        if (NoDatabase) return;
        var client = ClientFor(_database.MailerId);

        var first = await client.PostAsJsonAsync("dispatches", Request("replayed"));
        var again = await client.PostAsJsonAsync("dispatches", Request("replayed"));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);

        var original = await first.Content.ReadFromJsonAsync<DispatchResponse>();
        var replay = await again.Content.ReadFromJsonAsync<DispatchResponse>();

        Assert.Equal(original!.DispatchId, replay!.DispatchId);

        // And nobody is in it twice.
        Assert.Equal(2L, await Scalar<long>(
            "select count(*) from public.delivery where dispatch_id = $1", original.DispatchId));
    }

    [Fact]
    public async Task The_same_id_with_different_content_is_a_conflict()
    {
        if (NoDatabase) return;
        var client = ClientFor(_database.MailerId);

        var first = await client.PostAsJsonAsync("dispatches", Request("conflicted"));
        var original = await first.Content.ReadFromJsonAsync<DispatchResponse>();

        var changed = Request("conflicted");
        changed.Html = "<p>Something else entirely.</p>";
        var response = await client.PostAsJsonAsync("dispatches", changed);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);

        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Contains(original!.DispatchId.ToString(), problem!.Detail);

        // The first dispatch is untouched.
        Assert.Equal("<p>Hello.</p>", await Scalar<string>(
            "select dispatch_html from public.dispatch where dispatch_id = $1", original.DispatchId));
    }

    [Fact]
    public async Task Two_identical_requests_at_the_same_moment_make_one_dispatch()
    {
        if (NoDatabase) return;
        var client = ClientFor(_database.MailerId);

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(_ => client.PostAsJsonAsync("dispatches", Request("raced"))));

        Assert.Equal(1, responses.Count(x => x.StatusCode == HttpStatusCode.Created));
        Assert.Equal(7, responses.Count(x => x.StatusCode == HttpStatusCode.OK));

        Assert.Equal(1L, await Scalar<long>(
            "select count(*) from public.dispatch where dispatch_id = $1", TestIds.Dispatch("raced")));
        Assert.Equal(2L, await Scalar<long>(
            "select count(*) from public.delivery where dispatch_id = $1", TestIds.Dispatch("raced")));
    }

    [Fact]
    public async Task A_dispatch_id_another_client_holds_is_refused_and_reveals_nothing()
    {
        if (NoDatabase) return;
        var mailer = ClientFor(_database.MailerId);
        var learning = ClientFor(_database.LearningId);

        var mine = await (await mailer.PostAsJsonAsync("dispatches", Request("claimed")))
            .Content.ReadFromJsonAsync<DispatchResponse>();

        // Learning sends the same request under the same id. It is refused even though the
        // content matches, because the dispatch that holds the id is not Learning's.
        var theirs = await learning.PostAsJsonAsync("dispatches", Request("claimed"));
        Assert.Equal(HttpStatusCode.Conflict, theirs.StatusCode);
        var answer = await theirs.Content.ReadAsStringAsync();
        Assert.DoesNotContain("November newsletter", answer);
        Assert.DoesNotContain("\"state\"", answer);

        // Neither client can read the other's dispatch.
        var own = await (await learning.PostAsJsonAsync("dispatches", Request("learning-own")))
            .Content.ReadFromJsonAsync<DispatchResponse>();

        Assert.Equal(HttpStatusCode.NotFound,
            (await learning.GetAsync($"dispatches/{mine!.DispatchId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await mailer.GetAsync($"dispatches/{own!.DispatchId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await mailer.GetAsync($"dispatches/{own.DispatchId}/deliveries")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await mailer.GetAsync($"dispatches/{Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task A_dispatch_is_read_back_by_the_id_its_client_gave_it()
    {
        if (NoDatabase) return;
        var mailer = ClientFor(_database.MailerId);

        await mailer.PostAsJsonAsync("dispatches", Request("found-by-id"));

        var found = await mailer.GetFromJsonAsync<DispatchResponse>(
            $"dispatches/{TestIds.Dispatch("found-by-id")}");
        Assert.Equal(2, found!.DeliveryCount);

        Assert.Equal(HttpStatusCode.NotFound,
            (await mailer.GetAsync($"dispatches/{TestIds.Dispatch("never-submitted")}")).StatusCode);
    }

    [Fact]
    public async Task A_delivery_id_another_dispatch_holds_refuses_the_whole_dispatch()
    {
        if (NoDatabase) return;
        var client = ClientFor(_database.MailerId);

        await client.PostAsJsonAsync("dispatches", Request("first-holder"));

        var request = Request("second-holder");
        request.Recipients![1].DeliveryId = TestIds.Delivery("first-holder", 1);

        var response = await client.PostAsJsonAsync("dispatches", request);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains(
            TestIds.Delivery("first-holder", 1).ToString(),
            (await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);

        // Recipient 1 had an id of its own, and it was not kept either.
        Assert.Equal(0L, await Scalar<long>(
            "select count(*) from public.dispatch where dispatch_id = $1",
            TestIds.Dispatch("second-holder")));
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

        var dispatch = await (await client.PostAsJsonAsync("dispatches", request))
            .Content.ReadFromJsonAsync<DispatchResponse>();
        var url = $"dispatches/{dispatch!.DispatchId}/deliveries";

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
    public async Task A_bad_dispatch_is_refused_whole_with_every_error_named()
    {
        if (NoDatabase) return;
        var client = ClientFor(_database.MailerId);

        var request = Request("refused");
        request.Sender!.FromAddress = "ceo@example.org";
        request.Recipients![0].To = "not an address";

        var response = await client.PostAsJsonAsync("dispatches", request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Equal(["recipients[0].to", "sender.fromAddress"], problem!.Errors.Keys.Order());

        Assert.Equal(0L, await Scalar<long>(
            "select count(*) from public.dispatch where dispatch_id = $1", TestIds.Dispatch("refused")));
    }

    [Fact]
    public async Task A_domain_the_client_was_not_granted_is_forbidden()
    {
        if (NoDatabase) return;
        var client = ClientFor(_database.MailerId);

        var request = Request("forbidden");
        request.Sender = new SenderRequest { Domain = "acmemail.example", FromAddress = "noreply@acmemail.example" };

        var response = await client.PostAsJsonAsync("dispatches", request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0L, await Scalar<long>(
            "select count(*) from public.dispatch where dispatch_id = $1", TestIds.Dispatch("forbidden")));
    }

    [Fact]
    public async Task A_domain_the_active_courier_cannot_send_from_is_refused_at_the_door()
    {
        if (NoDatabase) return;

        // Mailgun is active here and holds credentials for mg.globex.example only; the client
        // has been granted globexmail.example as well.
        var client = ClientFor(_database.MailerId, new CourierSettings
        {
            Active = Couriers.Mailgun,
            Mailgun = { Domains = [new() { Domain = "mg.globex.example", ApiKey = "key-mailer" }] }
        });

        var request = Request("uncarried");
        request.Sender = new SenderRequest { Domain = "globexmail.example", FromAddress = "noreply@globexmail.example" };

        var response = await client.PostAsJsonAsync("dispatches", request);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(HttpStatusCode.Created,
            (await client.PostAsJsonAsync("dispatches", Request("carried"))).StatusCode);
    }

    [Fact]
    public async Task A_dispatch_needs_a_key()
    {
        var response = await _factory.CreateClient().PostAsJsonAsync("dispatches", Request("anonymous"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static DispatchRequest Request(string name)
    {
        var request = DispatchValidatorTests.Valid(name);
        request.Recipients![1].Subject = "Just for Ben";
        return request;
    }

    private HttpClient ClientFor(Guid clientId, CourierSettings? couriers = null)
    {
        var record = TestClients.Mailer();
        record.ClientId = clientId;

        var client = _factory
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<IClientKeyStore>(new FakeClientKeyStore(record));
                services.AddSingleton(_database.DataSource!);

                if (couriers is not null)
                    services.AddSingleton(couriers);
            }))
            .CreateClient();

        client.DefaultRequestHeaders.Authorization = TestClients.Bearer();
        return client;
    }

    private async Task<T> Scalar<T>(string sql, object parameter)
    {
        await using var command = _database.DataSource!.CreateCommand(sql);
        command.Parameters.AddWithValue(parameter);
        return (T)(await command.ExecuteScalarAsync())!;
    }
}
