using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

using Clip.Api.Clients;
using Clip.Api.Delivering;
using Clip.Api.Mail;
using Clip.Api.Operators;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Clip.Api.Tests;

/// <summary>
/// Issuing and revoking client keys from the web app: the real endpoints, the real key store
/// and a real database, with the brokers stood in for. A key issued here is then presented as a
/// program would present it. Each test is a no-op on a machine without Postgres.
/// </summary>
/// <remarks>
/// Ana is an operator, listed under acme. Ben manages the mailer client, listed under globex.
/// </remarks>
public sealed class ClientKeyEndpointTests : IClassFixture<ClipApiFactory>, IClassFixture<DispatchDatabase>
{
    private readonly DispatchDatabase _database;
    private readonly WebApplicationFactory<Program>? _app;

    public ClientKeyEndpointTests(ClipApiFactory factory, DispatchDatabase database)
    {
        _database = database;
        if (database.DataSource is null) return;

        _app = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            // The key store is the real one: a key issued here has to work, and a revoked one
            // has to stop working, against the same rows.
            services.AddSingleton(database.DataSource);
            services.AddSingleton<IClientKeyStore>(new ClientKeyStore(database.DataSource));
            services.AddSingleton<TimeProvider>(new TestClock());
            services.AddSingleton<ICourierSource>(new FakeCourier());
            services.AddSingleton(new WorkerSettings { BatchSize = 10, Concurrency = 2, ImmediateMax = 0 });
            services.AddSingleton(OperatorSessionTests.TwoCompanies());
            services.AddSingleton(new CourierSettings());
            services.AddSingleton<ITicketRedeemer>(new FakeTicketRedeemer());
        }));
    }

    private bool NoDatabase => _database.DataSource is null;

    [Fact]
    public async Task An_issued_key_is_shown_once_and_works_at_once()
    {
        if (NoDatabase) return;
        var ana = await SignedIn("acme", "ticket-ana");

        var response = await Post(ana, "operator/clients/mailer/keys", new { label = "  Mailer Development  " });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);

        var issued = (await response.Content.ReadFromJsonAsync<IssuedKeyResponse>())!;
        Assert.Matches("^clip_local_[0-9a-f]{12}_[0-9a-f]{64}$", issued.Key);
        Assert.Equal("Mailer Development", issued.Summary.Label);
        Assert.StartsWith($"clip_local_{issued.Summary.Prefix}_", issued.Key);

        // A program presenting it is the mailer client.
        Assert.Equal(HttpStatusCode.OK, (await AsProgram(issued.Key).GetAsync("me")).StatusCode);

        // The list names it, and nothing in the list is the secret.
        var listing = await ana.GetStringAsync("operator/clients/mailer/keys");
        Assert.Contains(issued.Summary.Prefix, listing);
        Assert.DoesNotContain(issued.Key[^64..], listing);
    }

    [Fact]
    public async Task A_revoked_key_is_refused_from_the_next_request_and_stays_listed()
    {
        if (NoDatabase) return;
        var ana = await SignedIn("acme", "ticket-ana");
        var key = await Issue(ana, "mailer", "to be revoked");
        var program = AsProgram(key.Key);
        Assert.Equal(HttpStatusCode.OK, (await program.GetAsync("me")).StatusCode);

        var revoked = await Post(ana, $"operator/clients/mailer/keys/{key.Summary.Prefix}/revoke");
        Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);
        Assert.NotNull((await revoked.Content.ReadFromJsonAsync<ClientKeySummary>())!.RevokedAt);

        Assert.Equal(HttpStatusCode.Unauthorized, (await program.GetAsync("me")).StatusCode);

        var list = await ana.GetFromJsonAsync<List<ClientKeySummary>>("operator/clients/mailer/keys");
        Assert.NotNull(Assert.Single(list!, x => x.Prefix == key.Summary.Prefix).RevokedAt);

        // Twice is refused, and says why.
        Assert.Equal(
            HttpStatusCode.Conflict,
            (await Post(ana, $"operator/clients/mailer/keys/{key.Summary.Prefix}/revoke")).StatusCode);
    }

    [Fact]
    public async Task A_revoked_key_can_be_deleted_and_a_live_one_cannot()
    {
        if (NoDatabase) return;
        var ana = await SignedIn("acme", "ticket-ana");
        var key = await Issue(ana, "mailer", "to be deleted");
        var path = $"operator/clients/mailer/keys/{key.Summary.Prefix}";

        // Live, it is refused and goes on working.
        Assert.Equal(HttpStatusCode.Conflict, (await Send(ana, HttpMethod.Delete, path)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await AsProgram(key.Key).GetAsync("me")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await Post(ana, $"{path}/revoke")).StatusCode);

        // Only through its own client, and only from the web app.
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await Send(ana, HttpMethod.Delete, $"operator/clients/learning/keys/{key.Summary.Prefix}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ana.DeleteAsync(path)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await Send(ana, HttpMethod.Delete, path)).StatusCode);

        var list = await ana.GetFromJsonAsync<List<ClientKeySummary>>("operator/clients/mailer/keys");
        Assert.DoesNotContain(list!, x => x.Prefix == key.Summary.Prefix);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(ana, HttpMethod.Delete, path)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await AsProgram(key.Key).GetAsync("me")).StatusCode);
    }

    [Fact]
    public async Task A_key_is_revoked_only_through_its_own_client()
    {
        if (NoDatabase) return;
        var ana = await SignedIn("acme", "ticket-ana");
        var key = await Issue(ana, "learning", "belongs to learning");

        Assert.Equal(
            HttpStatusCode.NotFound,
            (await Post(ana, $"operator/clients/mailer/keys/{key.Summary.Prefix}/revoke")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await AsProgram(key.Key).GetAsync("me")).StatusCode);
    }

    [Fact]
    public async Task A_key_needs_a_label_and_a_client_that_exists()
    {
        if (NoDatabase) return;
        var ana = await SignedIn("acme", "ticket-ana");

        Assert.Equal(HttpStatusCode.BadRequest, (await Post(ana, "operator/clients/mailer/keys", new { label = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(ana, "operator/clients/mailer/keys", new { label = new string('x', 101) })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(ana, "operator/clients/nobody/keys", new { label = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ana.GetAsync("operator/clients/nobody/keys")).StatusCode);
    }

    [Fact]
    public async Task A_manager_sees_their_own_clients_keys_and_deletes_only_a_revoked_one()
    {
        if (NoDatabase) return;
        var ana = await SignedIn("acme", "ticket-ana");
        var key = await Issue(ana, "mailer", "not for managers");
        await Issue(ana, "learning", "another client's");

        var ben = await SignedIn("globex", "ticket-ben");

        // The list, which holds no secret. Another client's does not exist as far as he can tell.
        var listing = await ben.GetStringAsync("operator/clients/mailer/keys");
        Assert.Contains(key.Summary.Prefix, listing);
        Assert.DoesNotContain(key.Key[^64..], listing);
        Assert.Equal(HttpStatusCode.NotFound, (await ben.GetAsync("operator/clients/learning/keys")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ben.GetAsync("operator/clients/nobody/keys")).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await Post(ben, "operator/clients/mailer/keys", new { label = "mine" })).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await Post(ben, $"operator/clients/mailer/keys/{key.Summary.Prefix}/revoke")).StatusCode);

        // A live key is not his to delete, and another client's key does not exist.
        var path = $"operator/clients/mailer/keys/{key.Summary.Prefix}";
        var theirs = await Issue(ana, "learning", "revoked, and still not his");
        Assert.Equal(HttpStatusCode.OK, (await Post(ana, $"operator/clients/learning/keys/{theirs.Summary.Prefix}/revoke")).StatusCode);

        Assert.Equal(HttpStatusCode.Conflict, (await Send(ben, HttpMethod.Delete, path)).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await Send(ben, HttpMethod.Delete, $"operator/clients/learning/keys/{theirs.Summary.Prefix}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await AsProgram(key.Key).GetAsync("me")).StatusCode);

        // Once an operator has revoked it, he can.
        Assert.Equal(HttpStatusCode.OK, (await Post(ana, $"{path}/revoke")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(ben, HttpMethod.Delete, path)).StatusCode);
        Assert.DoesNotContain(key.Summary.Prefix, await ben.GetStringAsync("operator/clients/mailer/keys"));

        var kept = await ana.GetFromJsonAsync<List<ClientKeySummary>>("operator/clients/learning/keys");
        Assert.Contains(kept!, x => x.Prefix == theirs.Summary.Prefix);
    }

    [Fact]
    public async Task A_change_that_did_not_come_from_the_web_app_is_refused()
    {
        if (NoDatabase) return;
        var ana = await SignedIn("acme", "ticket-ana");

        var response = await ana.PostAsJsonAsync("operator/clients/mailer/keys", new { label = "forged" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private HttpClient Browser() =>
        _app!.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    private async Task<HttpClient> SignedIn(string company, string ticket)
    {
        var browser = Browser();
        var response = await browser.GetAsync($"auth/ticket/{company}?ticket={ticket}");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return browser;
    }

    private HttpClient AsProgram(string key)
    {
        var client = _app!.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return client;
    }

    private static Task<HttpResponseMessage> Post(HttpClient browser, string path, object? body = null) =>
        Send(browser, HttpMethod.Post, path, body);

    private static Task<HttpResponseMessage> Send(
        HttpClient browser, HttpMethod method, string path, object? body = null)
    {
        var request = new HttpRequestMessage(method, path)
        {
            Content = body is null ? null : JsonContent.Create(body)
        };
        request.Headers.Add(FromTheWebAppAttribute.Header, "1");
        return browser.SendAsync(request);
    }

    private static async Task<IssuedKeyResponse> Issue(HttpClient browser, string client, string label)
    {
        var response = await Post(browser, $"operator/clients/{client}/keys", new { label });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<IssuedKeyResponse>())!;
    }
}
