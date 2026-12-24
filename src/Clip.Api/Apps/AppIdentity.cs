using System.Security.Claims;

namespace Clip.Api.Apps;

/// <summary>
/// The app a request was authenticated as.
/// </summary>
/// <remarks>
/// The authentication handler writes these facts as claims; <see cref="From"/> reads them back,
/// so controllers work with a typed app and never with claim names.
/// </remarks>
public sealed record AppIdentity(
    Guid Id,
    string Handle,
    string Name,
    string KeyPrefix,
    IReadOnlyList<string> Domains)
{
    public const string IdClaim = "clip:app_id";
    public const string HandleClaim = "clip:app_handle";
    public const string NameClaim = "clip:app_name";
    public const string KeyPrefixClaim = "clip:key_prefix";
    public const string DomainClaim = "clip:domain";

    /// <summary>
    /// Whether the app may send from this domain. Domain names are case-insensitive.
    /// </summary>
    public bool MayUse(string? domain) =>
        !string.IsNullOrWhiteSpace(domain)
        && Domains.Contains(domain.Trim(), StringComparer.OrdinalIgnoreCase);

    public IEnumerable<Claim> ToClaims()
    {
        yield return new Claim(IdClaim, Id.ToString());
        yield return new Claim(HandleClaim, Handle);
        yield return new Claim(NameClaim, Name);
        yield return new Claim(KeyPrefixClaim, KeyPrefix);
        foreach (var domain in Domains)
            yield return new Claim(DomainClaim, domain);
    }

    /// <summary>
    /// The app behind a principal, or null when the request was not authenticated with a
    /// app key.
    /// </summary>
    public static AppIdentity? From(ClaimsPrincipal user)
    {
        var id = user.FindFirstValue(IdClaim);
        if (id is null || !Guid.TryParse(id, out var appId))
            return null;

        return new AppIdentity(
            appId,
            user.FindFirstValue(HandleClaim) ?? string.Empty,
            user.FindFirstValue(NameClaim) ?? string.Empty,
            user.FindFirstValue(KeyPrefixClaim) ?? string.Empty,
            user.FindAll(DomainClaim).Select(claim => claim.Value).ToList());
    }
}
