using Clip.Api.Internals;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Clip.Api.Operators;

/// <summary>
/// Signing a person in and out.
/// </summary>
/// <remarks>
/// Clip holds no passwords. A person proves who they are to their own company's identity
/// provider, through a SAML broker, and Clip is told an email address and which company
/// vouched for it. Whether that address may look at anything, and how much, is Clip's own
/// decision, made from the lists under <c>Clip:Operators</c>.
/// </remarks>
[ApiController]
public sealed class AuthController(
    OperatorSettings settings,
    ReleaseSettings release,
    ITicketRedeemer redeemer,
    IOperatorReader reader,
    TimeProvider clock,
    ILogger<AuthController> logger) : ControllerBase
{
    /// <summary>
    /// The companies a person can sign in with, for the sign-in page to offer. Names only.
    /// </summary>
    /// <remarks>
    /// Only the companies whose return address is on the host the page was opened at, or every
    /// company when none returns there. See <see cref="OperatorSettings.CompaniesFor"/>.
    /// </remarks>
    [AllowAnonymous]
    [HttpGet("auth/companies")]
    [ProducesResponseType(typeof(IReadOnlyList<SignInCompany>), StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<SignInCompany>> Companies() =>
        Ok(settings.CompaniesFor(Request.Host.Host)
            .Select(x => new SignInCompany { Handle = x.Handle, Name = x.Name })
            .ToList());

    /// <summary>
    /// Starts a sign-in by sending the browser to a company's broker. This is a page the
    /// browser visits, not a request the web app makes.
    /// </summary>
    /// <param name="company">
    /// The company to sign in with. May be left out when only one company is offered on this
    /// host.
    /// </param>
    [AllowAnonymous]
    [HttpGet("auth/sign-in")]
    public IActionResult SignIn([FromQuery] string? company)
    {
        if (!string.IsNullOrWhiteSpace(settings.DevOperator))
        {
            Begin(string.Empty, settings.DevOperator);
            return Redirect(settings.HomeUrl);
        }

        var companies = settings.AllCompanies();

        if (companies.Count == 0)
            return Problem(
                title: "Sign-in is not set up",
                detail: "This deployment has no identity provider to sign in with.",
                statusCode: StatusCodes.Status404NotFound);

        // The sign-in page offers only this host's companies, so a page with one button sends
        // no company, and that one is meant.
        var offered = settings.CompaniesFor(Request.Host.Host);

        var chosen = string.IsNullOrWhiteSpace(company) && offered.Count == 1
            ? offered[0]
            : settings.FindCompany(company);

        return chosen is null
            ? Problem(
                title: "Choose a company to sign in with",
                detail: $"Pass company as one of: {string.Join(", ", offered.Select(x => x.Handle))}.",
                statusCode: StatusCodes.Status400BadRequest)
            : Redirect(chosen.SignInUrl());
    }

    /// <summary>
    /// Where a broker sends the browser back to, with a single-use ticket. The company is in
    /// the path because the ticket says nothing until it is redeemed, and it is redeemed with
    /// that company's broker and no other.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("auth/ticket/{company}")]
    public Task<IActionResult> Ticket(
        string company, [FromQuery] string? ticket, CancellationToken cancellationToken) =>
        Finish(
            settings.AllCompanies().FirstOrDefault(
                x => x.ReturnsByHandle
                    && string.Equals(x.Handle, company, StringComparison.OrdinalIgnoreCase)),
            ticket,
            cancellationToken);

    /// <summary>
    /// The return address of the one company configured by the single
    /// <c>Clip:Operators:Broker</c> block.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("auth/ticket")]
    public Task<IActionResult> Ticket([FromQuery] string? ticket, CancellationToken cancellationToken) =>
        Finish(settings.AllCompanies().FirstOrDefault(x => !x.ReturnsByHandle), ticket, cancellationToken);

    private async Task<IActionResult> Finish(Company? company, string? ticket, CancellationToken cancellationToken)
    {
        if (company is null)
            return Problem(
                title: "Sign-in is not set up",
                statusCode: StatusCodes.Status404NotFound);

        if (string.IsNullOrWhiteSpace(ticket))
            return Problem(title: "A ticket is required", statusCode: StatusCodes.Status400BadRequest);

        var email = await redeemer.RedeemAsync(company, ticket, cancellationToken);

        if (email is null)
            return Problem(
                title: "This sign-in could not be completed",
                detail: "The ticket may have expired. Start again from the sign-in page.",
                statusCode: StatusCodes.Status401Unauthorized);

        // The session is given to anyone the identity provider vouches for. The web app then
        // shows a person who is on no list that they have no access, by name, which is more
        // use to them than a refusal here that cannot say who they signed in as.
        Begin(company.Handle, email);

        if (!settings.Resolve(company.Handle, email).IsAllowed)
            logger.LogWarning(
                "{Email} signed in with {Company} and is on none of its lists.", email, company.Handle);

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
    /// Who is signed in, and what they may see. 401 when nobody is; a person who is signed in
    /// and on no list gets an answer, with <c>role</c> <c>none</c>.
    /// </summary>
    [Authorize(AuthenticationSchemes = OperatorAuthenticationHandler.SchemeName)]
    [HttpGet("auth/session")]
    [ProducesResponseType(typeof(SessionResponse), StatusCodes.Status200OK)]
    public ActionResult<SessionResponse> Session()
    {
        var email = User.FindFirst(OperatorAuthenticationHandler.EmailClaim)?.Value ?? string.Empty;
        var company = User.FindFirst(OperatorAuthenticationHandler.CompanyClaim)?.Value ?? string.Empty;
        var access = settings.Resolve(company, email);

        return Ok(new SessionResponse
        {
            Email = email,
            Company = company,
            Role = access.RoleName,
            Clients = [.. access.Clients],
            IsOperator = access.IsOperator,
            Environment = release.Environment
        });
    }

    /// <summary>
    /// What the workstation's own sign-in is looking at Clip as, and the clients it could
    /// manage. 404 for anyone else, and anywhere a person signs in for real.
    /// </summary>
    [Authorize(AuthenticationSchemes = OperatorAuthenticationHandler.SchemeName)]
    [HttpGet("auth/dev-view")]
    [ProducesResponseType(typeof(DevViewResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> DevView(CancellationToken cancellationToken) =>
        IsDevOperator()
            ? Ok(new DevViewResponse
            {
                Clients = [.. (await reader.ListClientsAsync(null, cancellationToken)).Select(x => x.Handle)],
                ManagerOf = [.. settings.DevManagerOf]
            })
            : NoDevView();

    /// <summary>
    /// Makes the workstation's own sign-in a manager of the clients named, or an operator
    /// again when none is named, so a manager's view can be looked at without a restart.
    /// </summary>
    /// <remarks>
    /// This changes <see cref="OperatorSettings.DevManagerOf"/> in memory: it holds for the
    /// whole process, in every browser, until the API restarts and reads its configuration
    /// again. It exists only where <c>DevOperator</c> does, which startup refuses anywhere
    /// but the Local environment.
    /// </remarks>
    [Authorize(AuthenticationSchemes = OperatorAuthenticationHandler.SchemeName)]
    [FromTheWebApp]
    [HttpPut("auth/dev-view")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public IActionResult SetDevView([FromBody] DevViewRequest request)
    {
        if (!IsDevOperator())
            return NoDevView();

        // A new list and not a change to the old one: a request reading it meanwhile sees
        // one or the other, whole.
        settings.DevManagerOf =
        [
            .. (request.ManagerOf ?? [])
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x!.Trim().ToLowerInvariant())
                .Distinct()
        ];

        logger.LogInformation(
            "The dev sign-in now looks at Clip as {View}.",
            settings.DevManagerOf.Count == 0
                ? "an operator"
                : $"a manager of {string.Join(", ", settings.DevManagerOf)}");

        return NoContent();
    }

    // The workstation's own sign-in is the only session with no company.
    private bool IsDevOperator() =>
        !string.IsNullOrWhiteSpace(settings.DevOperator)
        && string.Equals(release.Environment, "Local", StringComparison.OrdinalIgnoreCase)
        && string.IsNullOrEmpty(User.FindFirst(OperatorAuthenticationHandler.CompanyClaim)?.Value)
        && string.Equals(
            User.FindFirst(OperatorAuthenticationHandler.EmailClaim)?.Value,
            settings.DevOperator.Trim(),
            StringComparison.OrdinalIgnoreCase);

    private ObjectResult NoDevView() => Problem(
        title: "Not found",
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

public sealed class SignInCompany
{
    public string Handle { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;
}

public sealed class DevViewResponse
{
    /// <summary>Every client's handle, for the dev sign-in to choose from.</summary>
    public List<string> Clients { get; set; } = [];

    /// <summary>The clients the dev sign-in manages now. Empty when it is an operator.</summary>
    public List<string> ManagerOf { get; set; } = [];
}

public sealed class DevViewRequest
{
    /// <summary>The clients to manage. Empty or left out is an operator.</summary>
    public List<string?>? ManagerOf { get; set; }
}

public sealed class SessionResponse
{
    public string Email { get; set; } = string.Empty;

    /// <summary>The company signed in with. Empty on a workstation's own sign-in.</summary>
    public string Company { get; set; } = string.Empty;

    /// <summary><c>operator</c>, <c>manager</c> or <c>none</c>.</summary>
    public string Role { get; set; } = string.Empty;

    /// <summary>The handles of the clients a manager sees. Empty for anyone else.</summary>
    public List<string> Clients { get; set; } = [];

    /// <summary>Whether the person sees every client and the deployment's setup.</summary>
    public bool IsOperator { get; set; }

    public string Environment { get; set; } = string.Empty;
}
