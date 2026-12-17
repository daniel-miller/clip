namespace Clip.Api.Operators;

/// <summary>
/// The <c>Clip:Operators</c> configuration section: who may look at Clip, how much of it, and
/// how they sign in.
/// </summary>
/// <remarks>
/// <para>
/// People sign in through a company's identity provider, and there can be more than one
/// company. Each has its own broker and its own lists, and an address is believed only from
/// the company it is listed under: one company's identity provider cannot vouch for a person
/// who belongs to another.
/// </para>
/// <para>
/// There are two kinds of access. An operator sees every client's mail and how the deployment
/// is set up. A manager is tied to the clients named beside their address and sees only those
/// clients' dispatches.
/// </para>
/// </remarks>
public sealed class OperatorSettings
{
    /// <summary>
    /// The operators of the company the single <see cref="Broker"/> block describes. The older
    /// way to configure one company; <see cref="Companies"/> is the way to configure several.
    /// </summary>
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

    /// <summary>
    /// The clients the <see cref="DevOperator"/> manages. Empty makes them an operator; a
    /// handle or two makes them a manager, which is how a manager's view is looked at on a
    /// workstation.
    /// </summary>
    public List<string> DevManagerOf { get; set; } = [];

    /// <summary>One company, configured the older way, with <see cref="Allowed"/>.</summary>
    public BrokerSettings Broker { get; set; } = new();

    /// <summary>The companies people sign in with, by handle.</summary>
    public Dictionary<string, CompanySettings> Companies { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    private bool HasDevOperator => !string.IsNullOrWhiteSpace(DevOperator);

    /// <summary>Whether anyone can sign in at all.</summary>
    public bool CanSignIn => HasDevOperator || AllCompanies().Count > 0;

    /// <summary>
    /// Every company a person can sign in with: the listed ones, and the one the single
    /// <see cref="Broker"/> block describes when it is filled in.
    /// </summary>
    public IReadOnlyList<Company> AllCompanies()
    {
        var companies = Companies
            .Where(x => !string.IsNullOrWhiteSpace(x.Key) && x.Value.Broker.Configured)
            .Select(x => new Company(
                x.Key.Trim().ToLowerInvariant(),
                string.IsNullOrWhiteSpace(x.Value.Name) ? x.Key.Trim() : x.Value.Name.Trim(),
                x.Value.Broker,
                x.Value.Operators,
                x.Value.Managers,
                ReturnsByHandle: true))
            .ToList();

        if (Broker.Configured && !string.IsNullOrWhiteSpace(Broker.Company) && companies.All(x => x.Handle != Broker.Company.Trim().ToLowerInvariant()))
            companies.Add(new Company(
                Broker.Company.Trim().ToLowerInvariant(),
                Broker.Company.Trim(),
                Broker,
                Allowed,
                new Dictionary<string, List<string>>(),
                ReturnsByHandle: false));

        return [.. companies.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)];
    }

    public Company? FindCompany(string? handle) =>
        string.IsNullOrWhiteSpace(handle)
            ? null
            : AllCompanies().FirstOrDefault(
                x => string.Equals(x.Handle, handle.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The companies to offer a person on a page opened at <paramref name="host"/>: the ones
    /// whose return address is on that host.
    /// </summary>
    /// <remarks>
    /// A company's broker always sends the browser back to the company's own return address.
    /// A button for that company on a page at another host would start a sign-in on one host
    /// and finish it on the other, so the button is left off. When no company returns to the
    /// host, as on a workstation, every company is offered.
    /// </remarks>
    public IReadOnlyList<Company> CompaniesFor(string? host)
    {
        var all = AllCompanies();
        if (string.IsNullOrWhiteSpace(host))
            return all;

        var here = all.Where(x => x.ReturnsToHost(host)).ToList();
        return here.Count == 0 ? all : here;
    }

    /// <summary>
    /// What a signed-in person may see. Read from the configuration on every request, so
    /// taking an address off a list ends its access at once and not when the session runs out.
    /// </summary>
    public Access Resolve(string? company, string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
            return Access.None;

        // The workstation's own sign-in carries no company.
        if (string.IsNullOrWhiteSpace(company))
            return HasDevOperator && Same(DevOperator, email)
                ? Granted(isOperator: DevManagerOf.Count == 0, DevManagerOf)
                : Access.None;

        var found = FindCompany(company);
        if (found is null)
            return Access.None;

        var managed = found.Managers
            .Where(x => x.Value.Any(address => Same(address, email)))
            .Select(x => x.Key);

        return Granted(found.Operators.Any(address => Same(address, email)), managed);
    }

    private static Access Granted(bool isOperator, IEnumerable<string> managed)
    {
        if (isOperator)
            return Access.Everything;

        var clients = managed
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim().ToLowerInvariant())
            .Distinct()
            .Order()
            .ToList();

        return clients.Count == 0 ? Access.None : new Access(Role.Manager, clients);
    }

    private static bool Same(string? listed, string email) =>
        string.Equals(listed?.Trim(), email.Trim(), StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<string> Problems(string environment)
    {
        var problems = new List<string>();

        problems.AddRange(Broker.Problems("Clip:Operators:Broker", needsCompany: true));

        foreach (var (handle, company) in Companies)
            problems.AddRange(company.Broker.Problems(
                $"Clip:Operators:Companies:{handle}:Broker", needsCompany: false));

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

/// <summary>One company's entry under <c>Clip:Operators:Companies</c>.</summary>
public sealed class CompanySettings
{
    /// <summary>What the sign-in page calls the company. Its handle when blank.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// The broker that signs this company's people in. <c>Company</c> is not needed here: the
    /// entry's own key is the company.
    /// </summary>
    public BrokerSettings Broker { get; set; } = new();

    /// <summary>The addresses that see everything.</summary>
    public List<string> Operators { get; set; } = [];

    /// <summary>The addresses that see one client's mail, by the client's handle.</summary>
    public Dictionary<string, List<string>> Managers { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>A company as sign-in uses it.</summary>
/// <param name="Handle">The company's name in the broker, lower case.</param>
/// <param name="Name">What a person is shown.</param>
/// <param name="Broker">Where its people sign in.</param>
/// <param name="Operators">The addresses that see everything.</param>
/// <param name="Managers">The addresses that see one client's mail, by client handle.</param>
/// <param name="ReturnsByHandle">
/// Whether the broker returns to a path ending in the company's handle. A company from the
/// single <c>Broker</c> block returns to its <c>ReturnUrl</c> exactly as written.
/// </param>
public sealed record Company(
    string Handle,
    string Name,
    BrokerSettings Broker,
    IReadOnlyList<string> Operators,
    IReadOnlyDictionary<string, List<string>> Managers,
    bool ReturnsByHandle)
{
    /// <summary>The address the broker sends the browser back to.</summary>
    public string ReturnUrl => ReturnsByHandle
        ? $"{Broker.ReturnUrl.TrimEnd('/')}/{Uri.EscapeDataString(Handle)}"
        : Broker.ReturnUrl;

    /// <summary>Where the browser goes to sign in with this company.</summary>
    public string SignInUrl() =>
        $"{Broker.BaseUrl.TrimEnd('/')}/saml/{Uri.EscapeDataString(Handle)}/login"
        + $"?return={Uri.EscapeDataString(ReturnUrl)}";

    /// <summary>
    /// Whether the broker sends this company's people back to <paramref name="host"/>.
    /// </summary>
    public bool ReturnsToHost(string host) =>
        Uri.TryCreate(ReturnUrl, UriKind.Absolute, out var url)
        && string.Equals(url.Host, host.Trim(), StringComparison.OrdinalIgnoreCase);
}

public enum Role
{
    None,
    Manager,
    Operator
}

/// <summary>What one person may see.</summary>
/// <param name="Role">Operator, manager, or neither.</param>
/// <param name="Clients">The handles of the clients a manager sees. Empty for anyone else.</param>
public sealed record Access(Role Role, IReadOnlyList<string> Clients)
{
    public static readonly Access None = new(Role.None, []);

    public static readonly Access Everything = new(Role.Operator, []);

    public bool IsOperator => Role == Role.Operator;

    public bool IsAllowed => Role != Role.None;

    public string RoleName => Role.ToString().ToLowerInvariant();
}

/// <summary>
/// How this environment reaches a SAML broker, which signs people in on its behalf.
/// </summary>
public sealed class BrokerSettings
{
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>
    /// The company whose identity provider the people belong to. Only for the single
    /// <c>Clip:Operators:Broker</c> block; a company under <c>Companies</c> is named by its key.
    /// </summary>
    public string Company { get; set; } = string.Empty;

    /// <summary>This environment's name in the broker's list of audiences.</summary>
    public string Audience { get; set; } = string.Empty;

    public string ClientSecret { get; set; } = string.Empty;

    /// <summary>
    /// This environment's own ticket endpoint, absolute, as the broker is asked to return to
    /// it: <c>https://clip.example.org/api/auth/ticket</c>. Stated and not derived, because it
    /// has to sit under the prefix the broker holds for this audience, and the API does not
    /// know where it is mounted. A company under <c>Companies</c> is returned to this address
    /// with its handle added as one more segment.
    /// </summary>
    public string ReturnUrl { get; set; } = string.Empty;

    private string[] Required => [BaseUrl, Audience, ClientSecret, ReturnUrl];

    /// <summary>Whether there is enough here to sign anyone in.</summary>
    public bool Configured => Required.All(x => !string.IsNullOrWhiteSpace(x));

    public IReadOnlyList<string> Problems(string at, bool needsCompany)
    {
        var problems = new List<string>();
        var values = needsCompany ? [.. Required, Company] : Required;

        // All blank is a deployment without a broker. Some blank is a mistake.
        if (values.All(string.IsNullOrWhiteSpace))
            return problems;

        if (values.Any(string.IsNullOrWhiteSpace))
            problems.Add(
                $"{at} is partly set. It needs BaseUrl, {(needsCompany ? "Company, " : "")}Audience, "
                + "ClientSecret and ReturnUrl, or none of them.");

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
