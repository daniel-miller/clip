using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

using Clip.Api.Internals;
using Clip.Api.Operators;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Clip.Api.Diagnostic;

/// <summary>
/// What the web app's System page shows: the build, the process serving the request, who may
/// operate this deployment, and the session asking.
/// </summary>
/// <remarks>
/// Operators only, unlike health and version: the host name, the process and the operator lists
/// describe the deployment, and are nobody else's business.
/// </remarks>
[Authorize(Policy = OperatorAuthenticationHandler.Policy)]
public sealed class AboutController(
    ReleaseSettings release,
    OperatorSettings operators,
    TimeProvider clock) : ControllerBase
{
    [HttpGet("diagnostic/about")]
    [ProducesResponseType(typeof(AboutResponse), StatusCodes.Status200OK)]
    public ActionResult<AboutResponse> Get()
    {
        var (version, commit) = DiagnosticController.ReadVersion();

        using var process = Process.GetCurrentProcess();
        var startedAt = new DateTimeOffset(process.StartTime.ToUniversalTime(), TimeSpan.Zero);
        var now = clock.GetUtcNow();
        var uptime = now - startedAt;

        var email = User.FindFirst(OperatorAuthenticationHandler.EmailClaim)?.Value ?? string.Empty;
        var company = User.FindFirst(OperatorAuthenticationHandler.CompanyClaim)?.Value ?? string.Empty;
        var expires = long.TryParse(
            User.FindFirst(OperatorAuthenticationHandler.ExpiresClaim)?.Value,
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out var seconds)
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : (DateTimeOffset?)null;

        return Ok(new AboutResponse
        {
            Build = new AboutBuild
            {
                Version = version,
                Commit = commit
            },
            Server = new AboutServer
            {
                MachineName = Environment.MachineName,
                Environment = release.Environment,
                Framework = RuntimeInformation.FrameworkDescription,
                OperatingSystem = RuntimeInformation.OSDescription,
                Architecture = RuntimeInformation.OSArchitecture.ToString(),
                ProcessorCount = Environment.ProcessorCount,
                ProcessId = process.Id,
                ProcessStartedAt = startedAt,
                ProcessUptime =
                    $"{(int)uptime.TotalDays}d {uptime.Hours:D2}h {uptime.Minutes:D2}m {uptime.Seconds:D2}s",
                WorkingSetBytes = process.WorkingSet64,
                GcTotalMemoryBytes = GC.GetTotalMemory(forceFullCollection: false),
                ServerTime = now,
                Timezone = TimeZoneInfo.Local.Id
            },
            Companies = [.. operators.AllCompanies().Select(x => new AboutCompany
            {
                Handle = x.Handle,
                Name = x.Name,
                Operators = [.. x.Operators.Order(StringComparer.OrdinalIgnoreCase)]
            })],
            Session = new AboutSession
            {
                Email = email,
                Company = company,
                Role = operators.Resolve(company, email).RoleName,
                LifetimeHours = operators.SessionHours,
                ExpiresAt = expires
            }
        });
    }
}

public sealed class AboutResponse
{
    public AboutBuild Build { get; set; } = new();

    public AboutServer Server { get; set; } = new();

    /// <summary>Every company people sign in with, and the operators listed under it.</summary>
    public List<AboutCompany> Companies { get; set; } = [];

    /// <summary>The session that asked.</summary>
    public AboutSession Session { get; set; } = new();
}

public sealed class AboutBuild
{
    public string Version { get; set; } = string.Empty;

    /// <summary>The commit the binary was built from. Null outside a git checkout.</summary>
    public string? Commit { get; set; }
}

public sealed class AboutServer
{
    public string MachineName { get; set; } = string.Empty;

    /// <summary>The deployment's environment, as health reports it.</summary>
    public string Environment { get; set; } = string.Empty;

    public string Framework { get; set; } = string.Empty;

    public string OperatingSystem { get; set; } = string.Empty;

    public string Architecture { get; set; } = string.Empty;

    public int ProcessorCount { get; set; }

    public int ProcessId { get; set; }

    public DateTimeOffset ProcessStartedAt { get; set; }

    /// <summary>How long the process has run, as <c>2d 03h 04m 05s</c>.</summary>
    public string ProcessUptime { get; set; } = string.Empty;

    public long WorkingSetBytes { get; set; }

    public long GcTotalMemoryBytes { get; set; }

    public DateTimeOffset ServerTime { get; set; }

    /// <summary>The server's own timezone, which the scheduled tasks run on.</summary>
    public string Timezone { get; set; } = string.Empty;
}

public sealed class AboutCompany
{
    public string Handle { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public List<string> Operators { get; set; } = [];
}

public sealed class AboutSession
{
    public string Email { get; set; } = string.Empty;

    /// <summary>The company signed in with. Empty on a workstation's own sign-in.</summary>
    public string Company { get; set; } = string.Empty;

    public string Role { get; set; } = string.Empty;

    /// <summary>How long a new session lasts.</summary>
    public int LifetimeHours { get; set; }

    public DateTimeOffset? ExpiresAt { get; set; }
}
