using System.Security.Claims;
using System.Text.Encodings.Web;

using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace Clip.Api.Clients;

/// <summary>
/// Authenticates a machine caller from <c>Authorization: Bearer clip_...</c>.
/// </summary>
/// <remarks>
/// Every refusal - a malformed key, an unknown prefix, a wrong secret, a revoked key, a
/// disabled client - leaves as the same 401. Which of them it was goes to the log, where the
/// operator can read it and the caller cannot.
/// </remarks>
public sealed class ClientKeyAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string SchemeName = "ClientKey";

    private const string BearerPrefix = "Bearer ";

    private readonly IClientKeyStore _store;

    public ClientKeyAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        IClientKeyStore store)
        : base(options, logger, encoder)
    {
        _store = store;
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.NoResult();

        var presented = header[BearerPrefix.Length..].Trim();
        if (!ClientKey.TryParse(presented, out var prefix, out var secret))
            return Refuse("The bearer token is not shaped like a Clip key.");

        var record = await _store.FindAsync(prefix, Context.RequestAborted);
        if (record is null)
            return Refuse($"No key has the prefix {prefix}.");

        if (!ClientKey.Matches(secret, record.Hash))
            return Refuse($"Wrong secret for key {prefix} ({record.ClientHandle}).");

        if (record.RevokedAt is not null)
            return Refuse($"Key {prefix} ({record.ClientHandle}) was revoked.");

        if (!record.ClientIsEnabled)
            return Refuse($"Client {record.ClientHandle} is disabled.");

        await _store.TouchAsync(record.KeyId, Context.RequestAborted);

        var client = new ClientIdentity(
            record.ClientId, record.ClientHandle, record.ClientName, record.Prefix, record.Domains);

        var identity = new ClaimsIdentity(client.ToClaims(), SchemeName, ClientIdentity.HandleClaim, null);
        return AuthenticateResult.Success(
            new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers[HeaderNames.WWWAuthenticate] = "Bearer";
        return Task.CompletedTask;
    }

    private AuthenticateResult Refuse(string reason)
    {
        Logger.LogWarning("Client key refused from {RemoteIp}: {Reason}",
            Context.Connection.RemoteIpAddress, reason);
        return AuthenticateResult.Fail("The client key was refused.");
    }
}
