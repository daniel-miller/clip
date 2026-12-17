using System.Reflection;

using Clip.Api.Internals;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Clip.Api.Diagnostic;

/// <summary>
/// Liveness and build information.
/// </summary>
/// <remarks>
/// Both endpoints are anonymous and touch no database, so a probe stays cheap and keeps
/// answering when Postgres does not.
/// </remarks>
[AllowAnonymous]
public sealed class DiagnosticController : ControllerBase
{
    private readonly ReleaseSettings _release;

    public DiagnosticController(ReleaseSettings release) => _release = release;

    [HttpGet("diagnostic/health")]
    [ProducesResponseType(typeof(HealthResponse), StatusCodes.Status200OK)]
    public ActionResult<HealthResponse> Health()
    {
        var (version, _) = ReadVersion();

        return Ok(new HealthResponse
        {
            Status = $"Clip API {version} is online in the {_release.Environment} environment.",
            Version = version,
            Environment = _release.Environment,
        });
    }

    /// <summary>
    /// Build identity: the version and the commit the binary was built from.
    /// </summary>
    [HttpGet("diagnostic/version")]
    [ProducesResponseType(typeof(VersionResponse), StatusCodes.Status200OK)]
    public ActionResult<VersionResponse> Version()
    {
        var (version, commit) = ReadVersion();

        return Ok(new VersionResponse
        {
            Version = version,
            Commit = commit,
        });
    }

    /// <summary>
    /// The assembly version, split at the "+{commit sha}" suffix the SDK appends.
    /// </summary>
    /// <remarks>
    /// Health and version read the same assembly attribute, so they cannot disagree. Commit is
    /// null when the binary was built outside a git checkout.
    /// </remarks>
    internal static (string Version, string? Commit) ReadVersion()
    {
        var informational = typeof(DiagnosticController).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

        if (string.IsNullOrEmpty(informational))
            return (typeof(DiagnosticController).Assembly.GetName().Version?.ToString() ?? "0.0.0.0", null);

        var parts = informational.Split('+', 2);
        return (parts[0], parts.Length > 1 ? parts[1] : null);
    }
}

public sealed class HealthResponse
{
    public string Status { get; set; } = string.Empty;

    public string Version { get; set; } = string.Empty;

    public string Environment { get; set; } = string.Empty;
}

public sealed class VersionResponse
{
    public string Version { get; set; } = string.Empty;

    public string? Commit { get; set; }
}
