using System.Net;
using System.Net.Http.Json;

using Clip.Api.Clients;
using Clip.Api.Mail;

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Clip.Api.Tests;

/// <summary>
/// The test-send endpoint as Mailer would call it. Mailer holds globexmail.example and
/// mg.globex.example; Mailgun here holds credentials for mg.globex.example only.
/// </summary>
public sealed class CourierTestEndpointTests : IClassFixture<ClipApiFactory>, IDisposable
{
    private readonly ClipApiFactory _factory;
    private readonly TemporaryFolder _folder = new();
    private readonly RecordingHandler _mailgun =
        new(HttpStatusCode.OK, """{"id":"<1@mg.globex.example>","message":"Queued. Thank you."}""");

    public CourierTestEndpointTests(ClipApiFactory factory) => _factory = factory;

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task The_shredder_accepts_a_test_and_writes_it_down()
    {
        var response = await Post("shredder", new { domain = "mg.globex.example", to = "me@example.org" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<CourierTestResponse>();
        Assert.NotNull(result);
        Assert.Equal("shredder", result.Courier);
        Assert.False(result.Sends);
        Assert.Equal("shredder-test", result.Reason);
        Assert.True(result.Accepted);
        Assert.EndsWith("@shredder.invalid>", result.MessageId);

        var written = File.ReadAllText(Assert.Single(_folder.Files()));
        Assert.Contains("To:       me@example.org", written);
        Assert.Contains("postmaster@mg.globex.example", written);
        Assert.Contains("\"reason\":\"shredder-test\"", written);
        Assert.Equal(0, _mailgun.Calls);
    }

    [Fact]
    public async Task Mailgun_can_be_tested_while_the_shredder_is_the_active_courier()
    {
        var response = await Post("mailgun", new
        {
            domain = "MG.globex.example",
            fromAddress = "noreply@mg.globex.example",
            to = "me@example.org"
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<CourierTestResponse>();
        Assert.NotNull(result);
        Assert.True(result.Sends);
        Assert.Null(result.Reason);
        Assert.True(result.Accepted);
        Assert.Equal("<1@mg.globex.example>", result.MessageId);

        Assert.Equal("https://api.mailgun.net/v3/mg.globex.example/messages", _mailgun.Url);
        Assert.Equal("me@example.org", _mailgun.Fields["to"]);
        Assert.Equal("\"Clip test (Globex Mail)\" <noreply@mg.globex.example>", _mailgun.Fields["from"]);
        Assert.Equal("clip-test", _mailgun.Fields["o:tag"]);
        Assert.Empty(_folder.Files());
    }

    [Fact]
    public async Task A_mailgun_test_to_an_address_off_the_allowed_list_says_it_was_shredded()
    {
        var response = await Post(
            "mailgun", new { domain = "mg.globex.example", to = "me@example.org" }, ["@globex.example"]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<CourierTestResponse>();
        Assert.NotNull(result);
        Assert.Equal("mailgun", result.Courier);
        Assert.False(result.Sends);
        Assert.Equal("not-allowed", result.Reason);
        Assert.Equal("clip-test", result.ReasonDetail);
        Assert.Equal(0, _mailgun.Calls);

        var written = File.ReadAllText(Assert.Single(_folder.Files()));
        Assert.Contains("To:       me@example.org", written);
    }

    [Fact]
    public async Task A_mailgun_test_to_an_allowed_address_says_why_it_was_sent()
    {
        var response = await Post(
            "mailgun", new { domain = "mg.globex.example", to = "me@example.org" }, ["@example.org"]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<CourierTestResponse>();
        Assert.NotNull(result);
        Assert.True(result.Sends);
        Assert.Equal("allowed-recipient", result.Reason);
        Assert.Equal("@example.org", result.ReasonDetail);
        Assert.Equal("me@example.org", _mailgun.Fields["to"]);
        Assert.Empty(_folder.Files());
    }

    [Fact]
    public async Task A_domain_the_client_was_not_granted_is_forbidden()
    {
        var response = await Post("mailgun", new { domain = "acmemail.example", to = "me@example.org" });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("acmemail.example", (await Problem(response)).Detail);
        Assert.Equal(0, _mailgun.Calls);
    }

    [Fact]
    public async Task A_granted_domain_mailgun_has_no_credentials_for_cannot_be_sent_from()
    {
        var response = await Post("mailgun", new { domain = "globexmail.example", to = "me@example.org" });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains("globexmail.example", (await Problem(response)).Detail);
        Assert.Equal(0, _mailgun.Calls);
    }

    [Fact]
    public async Task A_sender_on_another_domain_is_refused()
    {
        var response = await Post("mailgun", new
        {
            domain = "mg.globex.example",
            fromAddress = "ceo@example.org",
            to = "me@example.org"
        });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(0, _mailgun.Calls);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-an-address")]
    [InlineData("a@example.org, b@example.org")]
    [InlineData("Someone <a@example.org>")]
    public async Task Anything_but_one_address_is_a_bad_request(string to)
    {
        var response = await Post("shredder", new { domain = "mg.globex.example", to });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(_folder.Files());
    }

    [Fact]
    public async Task An_unknown_courier_is_not_found()
    {
        var response = await Post("pigeon", new { domain = "mg.globex.example", to = "me@example.org" });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task A_test_needs_a_key()
    {
        var response = await Client().PostAsJsonAsync(
            "couriers/shredder/test", new { domain = "mg.globex.example", to = "me@example.org" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private HttpClient Client(string[]? allowed = null) =>
        _factory
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<IClientKeyStore>(new FakeClientKeyStore(TestClients.Mailer()));

                services.AddSingleton(new CourierSettings
                {
                    Active = Couriers.Shredder,
                    Shredder = { Path = _folder.Path },
                    Mailgun = { Domains = [new() { Domain = "mg.globex.example", ApiKey = "key-mailer" }] },
                    AllowedRecipients = [.. allowed ?? []]
                });

                services.AddHttpClient(Couriers.HttpClientName)
                    .ConfigurePrimaryHttpMessageHandler(() => _mailgun);
            }))
            .CreateClient();

    private Task<HttpResponseMessage> Post(string courier, object body, string[]? allowed = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"couriers/{courier}/test")
        {
            Content = JsonContent.Create(body)
        };
        request.Headers.Authorization = TestClients.Bearer();

        return Client(allowed).SendAsync(request);
    }

    private static async Task<ProblemDetails> Problem(HttpResponseMessage response)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        return problem;
    }
}
