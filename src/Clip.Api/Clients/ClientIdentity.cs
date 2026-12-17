using System.Security.Claims;

namespace Clip.Api.Clients;

/// <summary>
/// The client a request was authenticated as.
/// </summary>
/// <remarks>
/// The authentication handler writes these facts as claims; <see cref="From"/> reads them back,
/// so controllers work with a typed client and never with claim names.
/// </remarks>
public sealed record ClientIdentity(
    Guid Id,
    string Handle,
    string Name,
    string KeyPrefix,
    IReadOnlyList<string> Domains)
{
    public const string IdClaim = "clip:client_id";
    public const string HandleClaim = "clip:client_handle";
    public const string NameClaim = "clip:client_name";
    public const string KeyPrefixClaim = "clip:key_prefix";
    public const string DomainClaim = "clip:domain";

    /// <summary>
    /// Whether the client may send from this domain. Domain names are case-insensitive.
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
    /// The client behind a principal, or null when the request was not authenticated with a
    /// client key.
    /// </summary>
    public static ClientIdentity? From(ClaimsPrincipal user)
    {
        var id = user.FindFirstValue(IdClaim);
        if (id is null || !Guid.TryParse(id, out var clientId))
            return null;

        return new ClientIdentity(
            clientId,
            user.FindFirstValue(HandleClaim) ?? string.Empty,
            user.FindFirstValue(NameClaim) ?? string.Empty,
            user.FindFirstValue(KeyPrefixClaim) ?? string.Empty,
            user.FindAll(DomainClaim).Select(claim => claim.Value).ToList());
    }
}
