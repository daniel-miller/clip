using System.Net;
using System.Net.Http.Json;

using Clip.Api.Diagnostic;

namespace Clip.Api.Tests;

/// <summary>
/// Hosts the real API in memory, so these cover the wiring in Program.cs (routing, the
/// configuration files, problem details) and not only the controller.
/// </summary>
public sealed class DiagnosticTests : IClassFixture<ClipApiFactory>
{
    private readonly HttpClient _client;

    public DiagnosticTests(ClipApiFactory factory) => _client = factory.CreateClient();

    [Fact]
    public async Task Health_answers_without_credentials()
    {
        var response = await _client.GetAsync("diagnostic/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var health = await response.Content.ReadFromJsonAsync<HealthResponse>();
        Assert.NotNull(health);
        Assert.False(string.IsNullOrWhiteSpace(health.Version));
        Assert.Equal("Local", health.Environment);
        Assert.Contains(health.Version, health.Status);
    }

    [Fact]
    public async Task Version_agrees_with_health()
    {
        var health = await _client.GetFromJsonAsync<HealthResponse>("diagnostic/health");
        var version = await _client.GetFromJsonAsync<VersionResponse>("diagnostic/version");

        Assert.NotNull(health);
        Assert.NotNull(version);
        Assert.Equal(health.Version, version.Version);
    }

    [Fact]
    public async Task Anything_else_is_closed_to_an_anonymous_caller()
    {
        // A route that does not exist answers 401, not 404: without a key a caller cannot
        // tell which routes exist.
        var response = await _client.GetAsync("no-such-route");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }
}
