using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

using Clip.Api.Apps;
using Clip.Api.Mail;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Clip.Api.Tests;

/// <summary>
/// Programs written before a dispatch was called a mailout and a client an app. They post to
/// <c>/dispatches</c>, and every name they send and read is the old one. The requests here are raw
/// JSON, because the contract types know the new names. Each test that needs a database is a no-op
/// on a machine without Postgres.
/// </summary>
public sealed class OldNamesTests : IClassFixture<ClipApiFactory>, IClassFixture<MailoutDatabase>
{
    private readonly ClipApiFactory _factory;
    private readonly MailoutDatabase _database;

    public OldNamesTests(ClipApiFactory factory, MailoutDatabase database)
    {
        _factory = factory;
        _database = database;
    }

    private bool NoDatabase => _database.DataSource is null;

    [Fact]
    public async Task A_dispatch_is_opened_filled_sealed_read_and_cancelled_at_the_old_address()
    {
        if (NoDatabase) return;
        var client = Client();
        var id = Guid.NewGuid();
        var url = $"dispatches/{id}";

        var opened = await client.PostAsJsonAsync("dispatches", Body("dispatchId", id, isSealed: false));
        Assert.Equal(HttpStatusCode.Created, opened.StatusCode);
        Assert.Equal($"http://localhost/dispatches/{id}", opened.Headers.Location?.ToString());
        await AssertOld(opened, id, "open");

        var added = await client.PostAsJsonAsync($"{url}/deliveries", new
        {
            recipients = new[] { new { deliveryId = Guid.NewGuid(), to = "ana@example.org" } }
        });
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        await AssertOld(added, id, "open");

        var held = await client.PostAsJsonAsync($"{url}/seal", new { expectedCount = 1 });
        await AssertOld(held, id, "ready");
        await AssertOld(await client.PostAsync($"{url}/hold", null), id, "held");
        await AssertOld(await client.PostAsync($"{url}/release", null), id, "ready");
        await AssertOld(await client.GetAsync(url), id, "ready");

        var deliveries = await client.GetFromJsonAsync<JsonObject>($"{url}/deliveries");
        Assert.Single(deliveries!["items"]!.AsArray());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"{url}/attachments")).StatusCode);

        await AssertOld(await client.PostAsync($"{url}/cancel", null), id, "cancelled");
    }

    [Fact]
    public async Task The_two_addresses_hold_the_same_mail()
    {
        if (NoDatabase) return;
        var client = Client();
        var id = Guid.NewGuid();
        var delivery = Guid.NewGuid();

        var first = await client.PostAsJsonAsync("dispatches", Body("dispatchId", id, delivery));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        // A program that moves to the new address between a request and its repeat sends no copy.
        var again = await client.PostAsJsonAsync("mailouts", Body("mailoutId", id, delivery));
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);

        var answer = await again.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal(id, (Guid)answer!["mailoutId"]!);
        Assert.False(answer.ContainsKey("dispatchId"));
    }

    [Fact]
    public async Task Each_address_takes_only_its_own_name()
    {
        if (NoDatabase) return;
        var client = Client();

        var old = await client.PostAsJsonAsync("dispatches", Body("mailoutId", Guid.NewGuid(), Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.BadRequest, old.StatusCode);
        var errors = (await old.Content.ReadFromJsonAsync<JsonObject>())!["errors"]!.AsObject();
        Assert.Equal("A dispatch id is required.", (string?)errors["dispatchId"]![0]);
        Assert.False(errors.ContainsKey("mailoutId"));

        var now = await client.PostAsJsonAsync("mailouts", Body("dispatchId", Guid.NewGuid(), Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.BadRequest, now.StatusCode);
        errors = (await now.Content.ReadFromJsonAsync<JsonObject>())!["errors"]!.AsObject();
        Assert.Equal("A mailout id is required.", (string?)errors["mailoutId"]![0]);
    }

    [Fact]
    public async Task Errors_use_the_words_of_the_address_they_answer()
    {
        if (NoDatabase) return;
        var client = Client();
        var id = Guid.NewGuid();

        await AssertProblem(
            await client.GetAsync($"dispatches/{id}"),
            "No such dispatch", "This client has no dispatch with that id.");
        await AssertProblem(
            await client.GetAsync($"mailouts/{id}"),
            "No such mailout", "This app has no mailout with that id.");
        await AssertProblem(
            await client.GetAsync($"dispatches/{id}/attachments"),
            "No such dispatch", "This client has no dispatch with that id.");

        // The domain an error quotes is not one of its words.
        var body = Body("dispatchId", id, Guid.NewGuid());
        body["sender"]!["domain"] = "app.example.org";
        body["sender"]!["fromAddress"] = "news@app.example.org";
        await AssertProblem(
            await client.PostAsJsonAsync("dispatches", body),
            "That domain is not yours to send from.",
            "The client 'mailer' has not been granted 'app.example.org'. GET /me lists the domains it may use.");
    }

    [Fact]
    public async Task Me_answers_with_both_names()
    {
        if (NoDatabase) return;

        var me = await Client().GetFromJsonAsync<JsonObject>("me");

        Assert.Equal("mailer", (string?)me!["appHandle"]);
        Assert.Equal("mailer", (string?)me["clientHandle"]);
        Assert.Equal((string?)me["appName"], (string?)me["clientName"]);
    }

    [Theory]
    [InlineData("App", "mailer", null, null, "mailer")]
    [InlineData("Client", "mailer", null, null, "mailer")]
    [InlineData("App", "mailer", "Client", "learning", "mailer")]
    [InlineData("Client", "learning", "App", "mailer", "mailer")]
    [InlineData("App", "", "Client", "learning", "learning")]
    public void An_always_deliver_rule_is_read_under_either_name(
        string name, string value, string? other, string? otherValue, string app)
    {
        var values = new Dictionary<string, string?>
        {
            ["AlwaysDeliver:0:Tag"] = "password-reset",
            [$"AlwaysDeliver:0:{name}"] = value
        };
        if (other is not null)
            values[$"AlwaysDeliver:0:{other}"] = otherValue;

        var settings = new ConfigurationBuilder().AddInMemoryCollection(values).Build().Get<CourierSettings>()!;

        Assert.Equal(app, Assert.Single(settings.AlwaysDeliver).App);
        Assert.Empty(settings.Problems());
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private static JsonObject Body(string idName, Guid id, Guid? delivery = null, bool isSealed = true)
    {
        var body = new JsonObject
        {
            [idName] = id,
            ["sender"] = new JsonObject
            {
                ["domain"] = "mg.globex.example",
                ["fromAddress"] = "news@mg.globex.example"
            },
            ["subject"] = "Hello",
            ["text"] = "Hello.",
            ["sendAt"] = "2099-01-01T09:00:00Z",
            ["sealed"] = isSealed
        };

        if (delivery is not null)
            body["recipients"] = new JsonArray(new JsonObject { ["deliveryId"] = delivery, ["to"] = "ana@example.org" });

        return body;
    }

    private static async Task AssertOld(HttpResponseMessage response, Guid id, string state)
    {
        var answer = await response.Content.ReadFromJsonAsync<JsonObject>();

        Assert.NotNull(answer);
        Assert.Equal("dispatchId", answer.First().Key);
        Assert.Equal(id, (Guid)answer["dispatchId"]!);
        Assert.False(answer.ContainsKey("mailoutId"));
        Assert.Equal(state, (string?)answer["state"]);
    }

    private static async Task AssertProblem(HttpResponseMessage response, string title, string detail)
    {
        var problem = await response.Content.ReadFromJsonAsync<JsonObject>();

        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(title, (string?)problem!["title"]);
        Assert.Equal(detail, (string?)problem["detail"]);
    }

    private HttpClient Client()
    {
        var record = TestApps.Mailer();
        record.AppId = _database.MailerId;

        var client = _factory
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<IAppKeyStore>(new FakeAppKeyStore(record));
                services.AddSingleton(_database.DataSource!);
            }))
            .CreateClient();

        client.DefaultRequestHeaders.Authorization = TestApps.Bearer();
        return client;
    }
}
