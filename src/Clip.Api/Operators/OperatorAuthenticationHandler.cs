using System.Globalization;
using System.Security.Claims;
using System.Text.Encodings.Web;

using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Clip.Api.Operators;

/// <summary>
/// Authenticates a person from the session cookie.
/// </summary>
/// <remarks>
/// A second scheme beside the client key, and deliberately separate from it: an endpoint names
/// the one it accepts, so a machine's key opens no operator page and an operator's session
/// submits no mail. A signed-in person who is not on the list is authenticated and then
/// forbidden, which is the difference between 401 and 403.
/// </remarks>
public sealed class OperatorAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string SchemeName = "Operator";

    /// <summary>The policy for everything a person sees: signed in, and on the list.</summary>
    public const string Policy = "Operator";

    public const string EmailClaim = "clip:operator_email";
    public const string CompanyClaim = "clip:company";

    /// <summary>When the session ends, in Unix seconds.</summary>
    public const string ExpiresClaim = "clip:session_expires";

    /// <summary>Present for an operator. Absent for a person who is not on the list.</summary>
    public const string OperatorClaim = "clip:operator";

    private readonly OperatorSettings _settings;
    private readonly TimeProvider _clock;

    public OperatorAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        OperatorSettings settings,
        TimeProvider clock)
        : base(options, logger, encoder)
    {
        _settings = settings;
        _clock = clock;
    }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var signedIn = OperatorSession.Read(
            Request.Cookies[OperatorSession.CookieName], _clock.GetUtcNow(), _settings.SessionSecret);

        if (signedIn is null)
            return Task.FromResult(AuthenticateResult.NoResult());

        var claims = new List<Claim>
        {
            new(EmailClaim, signedIn.Email),
            new(CompanyClaim, signedIn.Company),
            new(ExpiresClaim, signedIn.ExpiresAt.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture))
        };

        if (_settings.IsOperator(signedIn.Company, signedIn.Email))
            claims.Add(new Claim(OperatorClaim, "true"));

        var identity = new ClaimsIdentity(claims, SchemeName, EmailClaim, null);

        return Task.FromResult(AuthenticateResult.Success(
            new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    }

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    }
}
