using Microsoft.AspNetCore.Mvc.Testing;

namespace Clip.Api.Tests;

/// <summary>
/// Hosts the real API in memory for tests.
/// </summary>
/// <remarks>
/// Program.cs validates configuration before the host is built, which is earlier than
/// WebApplicationFactory can inject settings, so the one required value is supplied through
/// the environment, the source Program.cs reads last. The connection string names a server
/// that is never contacted: tests that reach a database create their own.
/// </remarks>
public sealed class ClipApiFactory : WebApplicationFactory<Program>
{
    private const string ConnectionStringVariable = "Clip__Database__ConnectionString";

    public ClipApiFactory()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ConnectionStringVariable)))
            Environment.SetEnvironmentVariable(
                ConnectionStringVariable,
                "Host=localhost;Port=5432;Database=clip_unused;Username=postgres;Password=unused");

        // The files the host adds by itself are not watched either. Every test class starts a
        // host of its own, each watcher takes an inotify instance, and a Linux build agent
        // allows 128 of them: past that, hosts fail to start with an IOException.
        Environment.SetEnvironmentVariable("DOTNET_hostBuilder__reloadConfigOnChange", "false");

        // The hosted worker stays off. Tests that send run the pump themselves, one pass at a
        // time, so nothing claims a delivery behind a test's back.
        Environment.SetEnvironmentVariable("Clip__Worker__Enabled", "false");
    }
}
