namespace Clip.Api.Internals;

/// <summary>
/// Deployment identity, bound from the <c>Release</c> configuration section.
/// </summary>
/// <remarks>
/// Which environment this instance serves is a fact about the deployment, so it comes from
/// configuration. Which build is running is a fact about the binary, and the diagnostic
/// endpoints read that from the assembly instead.
/// </remarks>
public sealed class ReleaseSettings
{
    public string Environment { get; set; } = "Local";
}
