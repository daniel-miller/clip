using System.Net;
using System.Net.Http.Json;

using Clip.Api.Clients;
using Clip.Api.Diagnostic;
using Clip.Api.Internals;
using Clip.Api.Operators;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Clip.Api.Tests;

/// <summary>
/// The Settings page's endpoint. It reads no database, so these run everywhere.
/// </summary>
/// <remarks>
/// Ana is an operator, listed under acme. Ben manages the mailer client, listed under globex.
/// </remarks>
public sealed class SettingsEndpointTests : IClassFixture<ClipApiFactory>
{
    private readonly OperatorSettings _operators = OperatorSessionTests.TwoCompanies();
    private readonly WebApplicationFactory<Program> _app;

    public SettingsEndpointTests(ClipApiFactory factory)
    {
        _app = factory.WithWebHostBuilder(builder =>
        {
            // Names appsettings.json does not hold, because a file's value wins over these.
            builder.UseSetting("Clip:Couriers:Mailgun:Domains:0:Domain", "mg.example.org");
            builder.UseSetting("Clip:Couriers:Mailgun:Domains:0:ApiKey", "key-nobody-should-see");
            builder.UseSetting("Clip:Couriers:Mailgun:SigningKeys:0", "signing-nobody-should-see");
            builder.UseSetting("Clip:Couriers:Mailgun:Domains:0:BaseUrl", "https://user:nobody-should-see@api.example.org");

            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<IClientKeyStore>(new FakeClientKeyStore(TestClients.Mailer()));
                services.AddSingleton(_operators);
                services.AddSingleton<ISettingOverrideStore>(new MemorySettingOverrides());
            });
        });
    }

    [Fact]
    public async Task An_operator_is_shown_every_setting_and_no_secret()
    {
        var response = await Browser("acme", "ana@example.org").GetAsync("diagnostic/settings");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("nobody-should-see", body);

        var settings = (await response.Content.ReadFromJsonAsync<SettingsResponse>())!;
        Assert.Equal("Local", settings.Environment);

        Assert.Equal("Local", Value(settings, "Release:Environment"));
        Assert.Equal("50", Value(settings, "Clip:Worker:BatchSize"));
        Assert.Equal("mg.example.org", Value(settings, "Clip:Couriers:Mailgun:Domains:0:Domain"));

        // A secret says only whether it is set.
        foreach (var key in new[] { "Clip:Couriers:Mailgun:Domains:0:ApiKey", "Clip:Couriers:Mailgun:SigningKeys:0" })
        {
            var secret = Assert.Single(settings.Settings, x => x.Key == key);
            Assert.True(secret.IsSecret);
            Assert.True(secret.IsSet);
            Assert.Null(secret.Value);
        }

        // Set or not, which depends on the machine, a secret from the file is still one.
        foreach (var key in new[] { "Clip:Operators:SessionSecret", "Clip:Operators:Broker:ClientSecret" })
        {
            var secret = Assert.Single(settings.Settings, x => x.Key == key);
            Assert.True(secret.IsSecret);
            Assert.Null(secret.Value);
        }

        // A password inside a value that is otherwise worth reading is struck out.
        var connection = Value(settings, "Clip:Database:ConnectionString")!;
        Assert.Contains("Host=", connection);
        Assert.Contains($"Password={SettingsController.Hidden}", connection);
        Assert.Equal(
            $"https://user:{SettingsController.Hidden}@api.example.org",
            Value(settings, "Clip:Couriers:Mailgun:Domains:0:BaseUrl"));

        // Clip's own sections and nothing of the machine's environment.
        Assert.All(
            settings.Settings,
            x => Assert.Matches("^(Release|Clip|Serilog):", x.Key));
    }

    [Fact]
    public async Task Nobody_but_an_operator_is_shown_them()
    {
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await Browser("globex", "ben@example.org").GetAsync("diagnostic/settings")).StatusCode);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await _app.CreateClient().GetAsync("diagnostic/settings")).StatusCode);

        var program = _app.CreateClient();
        program.DefaultRequestHeaders.Authorization = TestClients.Bearer(TestClients.Key);
        Assert.NotEqual(HttpStatusCode.OK, (await program.GetAsync("diagnostic/settings")).StatusCode);
    }

    private static string? Value(SettingsResponse settings, string key) =>
        Assert.Single(settings.Settings, x => x.Key == key).Value;

    private HttpClient Browser(string company, string email)
    {
        var client = _app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var token = OperatorSession.Create(
            company, email, DateTimeOffset.UtcNow.AddHours(3), _operators.SessionSecret);
        client.DefaultRequestHeaders.Add("Cookie", $"{OperatorSession.CookieName}={token}");
        return client;
    }
}
