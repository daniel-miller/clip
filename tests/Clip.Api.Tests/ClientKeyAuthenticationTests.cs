using System.Net;
using System.Net.Http.Json;

using Clip.Api.Clients;
using Clip.Api.Internals;
using Clip.Api.Mail;

using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Clip.Api.Tests;

/// <summary>
/// The gate as a caller meets it: the real authentication handler and the real routing, with
/// the key table replaced by one in memory.
/// </summary>
public sealed class ClientKeyAuthenticationTests : IClassFixture<ClipApiFactory>
{
    private readonly ClipApiFactory _factory;

    public ClientKeyAuthenticationTests(ClipApiFactory factory) => _factory = factory;

    [Fact]
    public async Task A_live_key_is_told_who_it_is()
    {
        var store = new FakeClientKeyStore(TestClients.Mailer());

        var response = await Send(store, TestClients.Key);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var me = await response.Content.ReadFromJsonAsync<MeResponse>();
        Assert.NotNull(me);
        Assert.Equal("mailer", me.ClientHandle);
        Assert.Equal("Globex Mail", me.ClientName);
        Assert.Equal(TestClients.Prefix, me.KeyPrefix);
        Assert.Equal(["globexmail.example", "mg.globex.example"], me.Domains);
        Assert.Equal(1, store.Touches);
    }

    [Theory]
    [InlineData("shredder", "", "nobody")]
    [InlineData("shredder", "@example.org", "nobody")]
    [InlineData("mailgun", "@example.org", "allowed")]
    [InlineData("mailgun", "", "everyone")]
    public async Task A_client_is_told_who_its_mail_really_reaches(
        string courier, string allowed, string reaches)
    {
        var couriers = new CourierSettings
        {
            Active = courier,
            AllowedRecipients = allowed.Length == 0 ? [] : [allowed]
        };

        var request = new HttpRequestMessage(HttpMethod.Get, "me");
        request.Headers.Authorization = TestClients.Bearer();
        var response = await ClientFor(new FakeClientKeyStore(TestClients.Mailer()), couriers).SendAsync(request);

        var me = (await response.Content.ReadFromJsonAsync<MeResponse>())!;
        Assert.Equal(courier, me.Courier);
        Assert.Equal(reaches, me.MailReaches);

        // Whether there is a list is the answer; what is on it stays with the operators.
        Assert.DoesNotContain("example.org", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_client_is_told_which_of_its_tags_reach_their_recipient_anyway()
    {
        var couriers = new CourierSettings
        {
            Active = "mailgun",
            AllowedRecipients = ["@example.org"],
            AlwaysDeliver =
            [
                new AlwaysDeliverRule { Client = "mailer", Tag = " password-reset " },
                new AlwaysDeliverRule { Client = "learning", Tag = "enrolment" }
            ]
        };

        Assert.Equal(["password-reset"], (await Me(couriers)).AlwaysDelivered);

        // With no list every tag reaches everyone, and with the shredder none reaches anybody.
        couriers.AllowedRecipients = [];
        Assert.Empty((await Me(couriers)).AlwaysDelivered);

        couriers.AllowedRecipients = ["@example.org"];
        couriers.Active = "shredder";
        Assert.Empty((await Me(couriers)).AlwaysDelivered);
    }

    [Fact]
    public async Task A_client_is_told_the_tags_its_managers_added_and_not_those_they_took_away()
    {
        var couriers = new CourierSettings
        {
            Active = "mailgun",
            AllowedRecipients = ["@example.org"],
            AlwaysDeliver = [new AlwaysDeliverRule { Client = "mailer", Tag = "password-reset" }]
        };
        var changes = new MemoryAlwaysDeliverChanges();
        await new AlwaysDeliverRules(couriers, changes).SetAsync(
            "mailer", ["magic-link"], "operator/ben@example.org", DateTime.UtcNow);

        Assert.Equal(["magic-link"], (await Me(couriers, changes)).AlwaysDelivered);
    }

    private async Task<MeResponse> Me(CourierSettings couriers, IAlwaysDeliverStore? always = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "me");
        request.Headers.Authorization = TestClients.Bearer();
        var response = await ClientFor(new FakeClientKeyStore(TestClients.Mailer()), couriers, always).SendAsync(request);

        return (await response.Content.ReadFromJsonAsync<MeResponse>())!;
    }

    [Fact]
    public async Task No_key_is_refused_as_problem_details()
    {
        var response = await Send(new FakeClientKeyStore(TestClients.Mailer()), key: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("Bearer", response.Headers.WwwAuthenticate.ToString());
    }

    [Fact]
    public async Task A_malformed_key_is_refused_without_a_lookup()
    {
        var store = new FakeClientKeyStore(TestClients.Mailer());

        var response = await Send(store, "clip_local_nonsense");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, store.Lookups);
    }

    [Fact]
    public async Task An_unknown_prefix_is_refused()
    {
        var response = await Send(new FakeClientKeyStore(), TestClients.Key);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_wrong_secret_is_refused()
    {
        var store = new FakeClientKeyStore(TestClients.Mailer());

        var response = await Send(store, $"clip_local_{TestClients.Prefix}_{new string('b', 64)}");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, store.Touches);
    }

    [Fact]
    public async Task A_revoked_key_is_refused()
    {
        var record = TestClients.Mailer();
        record.RevokedAt = DateTimeOffset.UtcNow.AddMinutes(-1);

        var response = await Send(new FakeClientKeyStore(record), TestClients.Key);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_disabled_client_is_refused()
    {
        var record = TestClients.Mailer();
        record.ClientIsEnabled = false;

        var response = await Send(new FakeClientKeyStore(record), TestClients.Key);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task An_unknown_route_is_a_404_once_the_caller_is_known()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "no-such-route");
        request.Headers.Authorization = TestClients.Bearer();

        var response = await ClientFor(new FakeClientKeyStore(TestClients.Mailer())).SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Health_needs_no_key()
    {
        var client = ClientFor(new FakeClientKeyStore());

        var response = await client.GetAsync("diagnostic/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private HttpClient ClientFor(
        IClientKeyStore store, CourierSettings? couriers = null, IAlwaysDeliverStore? always = null) =>
        _factory
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.AddSingleton(store);
                services.AddSingleton<ISettingOverrideStore>(new MemorySettingOverrides());
                services.AddSingleton<IAlwaysDeliverStore>(always ?? new MemoryAlwaysDeliverChanges());
                if (couriers is not null)
                    services.AddSingleton(couriers);
            }))
            .CreateClient();

    private Task<HttpResponseMessage> Send(IClientKeyStore store, string? key)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "me");
        if (key is not null)
            request.Headers.Authorization = TestClients.Bearer(key);

        return ClientFor(store).SendAsync(request);
    }
}
