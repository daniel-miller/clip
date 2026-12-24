using System.Security.Claims;
using System.Text.Encodings.Web;

using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace Clip.Api.Apps;

/// <summary>
/// Authenticates a machine caller from <c>Authorization: Bearer clip_...</c>.
/// </summary>
/// <remarks>
/// Every refusal - a malformed key, an unknown prefix, a wrong secret, a revoked key, a
/// disabled app - leaves as the same 401. Which of them it was goes to the log, where the
/// operator can read it and the caller cannot.
/// </remarks>
public sealed class AppKeyAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string SchemeName = "AppKey";

    private const string BearerPrefix = "Bearer ";

    private readonly IAppKeyStore _store;

    public AppKeyAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        IAppKeyStore store)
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
        if (!AppKey.TryParse(presented, out var prefix, out var secret))
            return Refuse("The bearer token is not shaped like a Clip key.");

        var record = await _store.FindAsync(prefix, Context.RequestAborted);
        if (record is null)
            return Refuse($"No key has the prefix {prefix}.");

        if (!AppKey.Matches(secret, record.Hash))
            return Refuse($"Wrong secret for key {prefix} ({record.AppHandle}).");

        if (record.RevokedAt is not null)
            return Refuse($"Key {prefix} ({record.AppHandle}) was revoked.");

        if (!record.AppIsEnabled)
            return Refuse($"App {record.AppHandle} is disabled.");

        await _store.TouchAsync(record.KeyId, Context.RequestAborted);

        var app = new AppIdentity(
            record.AppId, record.AppHandle, record.AppName, record.Prefix, record.Domains);

        var identity = new ClaimsIdentity(app.ToClaims(), SchemeName, AppIdentity.HandleClaim, null);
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
        Logger.LogWarning("App key refused from {RemoteIp}: {Reason}",
            Context.Connection.RemoteIpAddress, reason);
        return AuthenticateResult.Fail("The app key was refused.");
    }
}
