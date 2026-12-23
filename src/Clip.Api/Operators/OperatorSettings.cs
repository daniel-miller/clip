namespace Clip.Api.Operators;

/// <summary>
/// The <c>Clip:Operators</c> configuration section: who may look at Clip, and how they sign in.
/// </summary>
/// <remarks>
/// People sign in through one company's identity provider, by way of its SAML broker. An
/// address on the list is an operator, who sees every client's mail and how the deployment is
/// set up. Anyone else has no access at all: there is nothing in between.
/// </remarks>
public sealed class OperatorSettings
{
    /// <summary>The addresses that may look at Clip. Each sees everything.</summary>
    public List<string> Allowed { get; set; } = [];

    /// <summary>
    /// The key the session cookie is signed with. Each environment has its own, so a session
    /// from one is worth nothing in another.
    /// </summary>
    public string SessionSecret { get; set; } = string.Empty;

    /// <summary>How long a session lasts before the person signs in again.</summary>
    public int SessionHours { get; set; } = 12;

    /// <summary>Where the browser is sent once it is signed in: the web app.</summary>
    public string HomeUrl { get; set; } = "/";

    /// <summary>
    /// An address signed in without asking, for a workstation with no identity provider.
    /// Refused at startup anywhere but the Local environment.
    /// </summary>
    public string DevOperator { get; set; } = string.Empty;

    /// <summary>The broker that signs people in, and the company they belong to.</summary>
    public BrokerSettings Broker { get; set; } = new();

    private bool HasDevOperator => !string.IsNullOrWhiteSpace(DevOperator);

    /// <summary>Whether anyone can sign in at all.</summary>
    public bool CanSignIn => HasDevOperator || Broker.Configured;

    /// <summary>
    /// Whether a signed-in person is an operator. Read from the configuration on every request,
    /// so taking an address off the list ends its access at once and not when the session runs
    /// out.
    /// </summary>
    /// <param name="company">
    /// The company whose identity provider vouched for the address. It is believed only from
    /// the company configured now. Empty for the workstation's own sign-in.
    /// </param>
    /// <param name="email">The address signed in with.</param>
    public bool IsOperator(string? company, string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
            return false;

        if (string.IsNullOrWhiteSpace(company))
            return HasDevOperator && Same(DevOperator, email);

        return Broker.Configured
            && Same(Broker.Company, company)
            && Allowed.Any(address => Same(address, email));
    }

    private static bool Same(string? listed, string offered) =>
        string.Equals(listed?.Trim(), offered.Trim(), StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<string> Problems(string environment)
    {
        var problems = new List<string>();

        problems.AddRange(Broker.Problems());

        if (HasDevOperator && !string.Equals(environment, "Local", StringComparison.OrdinalIgnoreCase))
            problems.Add(
                "Clip:Operators:DevOperator signs someone in without asking, so it is only "
                + $"allowed in the Local environment. This is {environment}.");

        // Shorter than this and the signature is the weakest part of the session.
        if (CanSignIn && SessionSecret.Length < 32)
            problems.Add("Clip:Operators:SessionSecret must be at least 32 characters.");

        if (SessionHours < 1)
            problems.Add("Clip:Operators:SessionHours must be at least 1.");

        return problems;
    }
}

/// <summary>
/// How this environment reaches a SAML broker, which signs people in on its behalf.
/// </summary>
public sealed class BrokerSettings
{
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>
    /// The company whose identity provider the people belong to, by its handle in the broker.
    /// </summary>
    public string Company { get; set; } = string.Empty;

    /// <summary>This environment's name in the broker's list of audiences.</summary>
    public string Audience { get; set; } = string.Empty;

    public string ClientSecret { get; set; } = string.Empty;

    /// <summary>
    /// This environment's own ticket endpoint, absolute, as the broker is asked to return to
    /// it: <c>https://clip.example.org/api/auth/ticket</c>. Stated and not derived, because it
    /// has to sit under the prefix the broker holds for this audience, and the API does not
    /// know where it is mounted.
    /// </summary>
    public string ReturnUrl { get; set; } = string.Empty;

    private string[] Values => [BaseUrl, Company, Audience, ClientSecret, ReturnUrl];

    /// <summary>Whether there is enough here to sign anyone in.</summary>
    public bool Configured => Values.All(x => !string.IsNullOrWhiteSpace(x));

    /// <summary>Where the browser goes to sign in.</summary>
    public string SignInUrl() =>
        $"{BaseUrl.TrimEnd('/')}/saml/{Uri.EscapeDataString(Company.Trim().ToLowerInvariant())}/login"
        + $"?return={Uri.EscapeDataString(ReturnUrl)}";

    public IReadOnlyList<string> Problems()
    {
        const string at = "Clip:Operators:Broker";

        var problems = new List<string>();

        // All blank is a deployment without a broker. Some blank is a mistake.
        if (Values.All(string.IsNullOrWhiteSpace))
            return problems;

        if (Values.Any(string.IsNullOrWhiteSpace))
            problems.Add(
                $"{at} is partly set. It needs BaseUrl, Company, Audience, ClientSecret and "
                + "ReturnUrl, or none of them.");

        // The client secret and the redeemed identity both travel on this connection.
        if (!string.IsNullOrWhiteSpace(BaseUrl) && !IsHttps(BaseUrl))
            problems.Add($"{at}:BaseUrl must be an absolute https URL.");

        if (!string.IsNullOrWhiteSpace(ReturnUrl) && !IsHttps(ReturnUrl))
            problems.Add($"{at}:ReturnUrl must be an absolute https URL.");

        return problems;
    }

    private static bool IsHttps(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps;
}
