using Clip.Api.Internals;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Clip.Api.Operators;

/// <summary>
/// Signing a person in and out.
/// </summary>
/// <remarks>
/// Clip holds no passwords. A person proves who they are to their company's identity provider,
/// through a SAML broker, and Clip is told an email address. Whether that address may look at
/// anything is Clip's own decision, made from the list at <c>Clip:Operators:Allowed</c>.
/// </remarks>
[ApiController]
public sealed class AuthController(
    OperatorSettings settings,
    ReleaseSettings release,
    ITicketRedeemer redeemer,
    TimeProvider clock,
    ILogger<AuthController> logger) : ControllerBase
{
    /// <summary>
    /// Starts a sign-in by sending the browser to the broker. This is a page the browser
    /// visits, not a request the web app makes.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("auth/sign-in")]
    public IActionResult SignIn()
    {
        if (!string.IsNullOrWhiteSpace(settings.DevOperator))
        {
            Begin(string.Empty, settings.DevOperator);
            return Redirect(settings.HomeUrl);
        }

        return settings.Broker.Configured
            ? Redirect(settings.Broker.SignInUrl())
            : NotSetUp("This deployment has no identity provider to sign in with.");
    }

    /// <summary>Where the broker sends the browser back to, with a single-use ticket.</summary>
    [AllowAnonymous]
    [HttpGet("auth/ticket")]
    public async Task<IActionResult> Ticket([FromQuery] string? ticket, CancellationToken cancellationToken)
    {
        if (!settings.Broker.Configured)
            return NotSetUp();

        if (string.IsNullOrWhiteSpace(ticket))
            return Problem(title: "A ticket is required", statusCode: StatusCodes.Status400BadRequest);

        var email = await redeemer.RedeemAsync(ticket, cancellationToken);

        if (email is null)
            return Problem(
                title: "This sign-in could not be completed",
                detail: "The ticket may have expired. Start again from the sign-in page.",
                statusCode: StatusCodes.Status401Unauthorized);

        // The session is given to anyone the identity provider vouches for. The web app then
        // shows a person who is not on the list that they have no access, by name, which is more
        // use to them than a refusal here that cannot say who they signed in as.
        Begin(settings.Broker.Company, email);

        if (!settings.IsOperator(settings.Broker.Company, email))
            logger.LogWarning("{Email} signed in and is not on the list of operators.", email);

        return Redirect(settings.HomeUrl);
    }

    [AllowAnonymous]
    [HttpPost("auth/sign-out")]
    public IActionResult SignOutOperator()
    {
        Response.Cookies.Delete(OperatorSession.CookieName, Cookie(clock.GetUtcNow()));
        return NoContent();
    }

    /// <summary>
    /// Who is signed in, and whether they are an operator. 401 when nobody is; a person who is
    /// signed in and not on the list gets an answer, with <c>isOperator</c> false.
    /// </summary>
    [Authorize(AuthenticationSchemes = OperatorAuthenticationHandler.SchemeName)]
    [HttpGet("auth/session")]
    [ProducesResponseType(typeof(SessionResponse), StatusCodes.Status200OK)]
    public ActionResult<SessionResponse> Session()
    {
        var email = User.FindFirst(OperatorAuthenticationHandler.EmailClaim)?.Value ?? string.Empty;
        var company = User.FindFirst(OperatorAuthenticationHandler.CompanyClaim)?.Value ?? string.Empty;

        return Ok(new SessionResponse
        {
            Email = email,
            Company = company,
            IsOperator = settings.IsOperator(company, email),
            Environment = release.Environment
        });
    }

    private ObjectResult NotSetUp(string? detail = null) => Problem(
        title: "Sign-in is not set up",
        detail: detail,
        statusCode: StatusCodes.Status404NotFound);

    private void Begin(string company, string email)
    {
        var now = clock.GetUtcNow();
        var expires = now.AddHours(settings.SessionHours);

        Response.Cookies.Append(
            OperatorSession.CookieName,
            OperatorSession.Create(company, email, expires, settings.SessionSecret),
            Cookie(expires));

        logger.LogInformation("{Email} signed in.", email);
    }

    // Lax, so the cookie comes back with the redirect that ends a sign-in and with nothing
    // another site submits. Not readable by script. Sent over https only, except on a
    // workstation, where there is no certificate.
    private CookieOptions Cookie(DateTimeOffset expires) => new()
    {
        HttpOnly = true,
        Secure = !string.Equals(release.Environment, "Local", StringComparison.OrdinalIgnoreCase),
        SameSite = SameSiteMode.Lax,
        Path = "/",
        Expires = expires
    };
}

public sealed class SessionResponse
{
    public string Email { get; set; } = string.Empty;

    /// <summary>The company signed in with. Empty on a workstation's own sign-in.</summary>
    public string Company { get; set; } = string.Empty;

    /// <summary>Whether the person is on the list, and so sees everything. No access otherwise.</summary>
    public bool IsOperator { get; set; }

    public string Environment { get; set; } = string.Empty;
}
