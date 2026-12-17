using System.Net;
using System.Net.Http.Json;

using Clip.Api.Clients;
using Clip.Api.Diagnostic;
using Clip.Api.Operators;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Clip.Api.Tests;

/// <summary>
/// The System page's endpoint. It reads no database, so these run everywhere.
/// </summary>
/// <remarks>
/// Ana is an operator, listed under acme. Ben manages the mailer client, listed under globex.
/// </remarks>
public sealed class AboutEndpointTests : IClassFixture<ClipApiFactory>
{
    // An hour ahead of the real time, not a fixed date: the uptime runs from when this process
    // really started, and a clock behind that start would make it negative. Whole seconds,
    // because the session cookie keeps no finer.
    private static readonly DateTimeOffset Now =
        DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds());

    private readonly OperatorSettings _operators = OperatorSessionTests.TwoCompanies();
    private readonly WebApplicationFactory<Program> _app;

    public AboutEndpointTests(ClipApiFactory factory)
    {
        _operators.Companies["acme"].Operators.Add("Zed@example.org");

        _app = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IClientKeyStore>(new FakeClientKeyStore(TestClients.Mailer()));
            services.AddSingleton<TimeProvider>(new TestClock { Now = Now });
            services.AddSingleton(_operators);
        }));
    }

    [Fact]
    public async Task An_operator_is_shown_the_build_the_server_the_operators_and_their_session()
    {
        var response = await Browser("acme", "ana@example.org").GetAsync("diagnostic/about");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var about = (await response.Content.ReadFromJsonAsync<AboutResponse>())!;
        var version = await _app.CreateClient().GetFromJsonAsync<VersionResponse>("diagnostic/version");

        Assert.Equal(version!.Version, about.Build.Version);
        Assert.Equal(version.Commit, about.Build.Commit);

        Assert.Equal(Environment.MachineName, about.Server.MachineName);
        Assert.Equal("Local", about.Server.Environment);
        Assert.Equal(Environment.ProcessId, about.Server.ProcessId);
        Assert.Equal(Now, about.Server.ServerTime);
        Assert.True(about.Server.WorkingSetBytes > 0);
        Assert.Matches(@"^\d+d \d{2}h \d{2}m \d{2}s$", about.Server.ProcessUptime);

        Assert.Equal(["acme", "globex"], about.Companies.Select(x => x.Handle));
        Assert.Equal(["ana@example.org", "Zed@example.org"], about.Companies[0].Operators);
        Assert.Empty(about.Companies[1].Operators);

        Assert.Equal("ana@example.org", about.Session.Email);
        Assert.Equal("acme", about.Session.Company);
        Assert.Equal("operator", about.Session.Role);
        Assert.Equal(12, about.Session.LifetimeHours);
        Assert.Equal(Now.AddHours(3), about.Session.ExpiresAt);
    }

    [Fact]
    public async Task A_manager_is_forbidden()
    {
        var response = await Browser("globex", "ben@example.org").GetAsync("diagnostic/about");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Nobody_signed_in_is_unauthorized()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _app.CreateClient().GetAsync("diagnostic/about")).StatusCode);
    }

    [Fact]
    public async Task A_client_key_opens_nothing_here()
    {
        var client = _app.CreateClient();
        client.DefaultRequestHeaders.Authorization = TestClients.Bearer();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("diagnostic/about")).StatusCode);
    }

    /// <summary>A browser carrying a session that has three hours left.</summary>
    private HttpClient Browser(string company, string email)
    {
        var client = _app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var token = OperatorSession.Create(company, email, Now.AddHours(3), _operators.SessionSecret);
        client.DefaultRequestHeaders.Add("Cookie", $"{OperatorSession.CookieName}={token}");
        return client;
    }
}
