namespace Clip.Api.Mail;

/// <summary>
/// The <c>Clip:Couriers</c> configuration section: which courier carries the mail, and what
/// each one needs.
/// </summary>
public sealed class CourierSettings
{
    /// <summary>
    /// <c>shredder</c> or <c>mailgun</c>. Blank means the shredder, so an environment nobody
    /// configured sends nothing.
    /// </summary>
    public string Active { get; set; } = Couriers.Shredder;

    public ShredderSettings Shredder { get; set; } = new();

    public MailgunSettings Mailgun { get; set; } = new();

    /// <summary>
    /// The only recipients mail is really sent to: addresses (<c>tester@example.org</c>) and
    /// whole domains (<c>@example.org</c>). Mail to anyone else is shredded. Empty, which is
    /// what production has, sends to everyone.
    /// </summary>
    public List<string> AllowedRecipients { get; set; } = [];

    /// <summary>
    /// Mail that reaches its recipient whether or not the recipient is allowed: one client's
    /// dispatches carrying one tag, when the dispatch holds a single message. A test environment
    /// uses it for mail a real person asks for, such as a password reset. It changes nothing
    /// while <see cref="AllowedRecipients"/> is empty, because then everyone is reached anyway.
    /// </summary>
    public List<AlwaysDeliverRule> AlwaysDeliver { get; set; } = [];

    /// <summary>The active courier's name, normalized.</summary>
    public string ActiveName() =>
        string.IsNullOrWhiteSpace(Active) ? Couriers.Shredder : Active.Trim().ToLowerInvariant();

    /// <summary>Who mail handed to this deployment really reaches. One of <see cref="MailReach"/>.</summary>
    public string Reach() =>
        ActiveName() == Couriers.Shredder ? MailReach.Nobody
        : new RecipientAllowList(AllowedRecipients).IsOpen ? MailReach.Everyone
        : MailReach.Allowed;

    public IReadOnlyList<string> Problems()
    {
        var problems = new List<string>();
        var active = ActiveName();

        // A misspelled courier is an error and not a quiet fall back to the shredder: in
        // production that fallback would accept every dispatch and deliver none of them.
        if (!Couriers.Names.Contains(active))
            problems.Add(
                $"Clip:Couriers:Active is '{Active}', which is not a courier. "
                + $"Use {string.Join(" or ", Couriers.Names)}.");

        problems.AddRange(Mailgun.Problems());

        if (active == Couriers.Mailgun && Mailgun.Domains.Count == 0)
            problems.Add(
                "Clip:Couriers:Active is mailgun but Clip:Couriers:Mailgun:Domains is empty, "
                + "so there is nothing to send from.");

        // A rule with no tag, or no client, would be read as covering more mail than whoever
        // wrote it meant, so it stops the API instead of being skipped.
        for (var i = 0; i < AlwaysDeliver.Count; i++)
            if (string.IsNullOrWhiteSpace(AlwaysDeliver[i]?.Client)
                || string.IsNullOrWhiteSpace(AlwaysDeliver[i]?.Tag))
                problems.Add(
                    $"Clip:Couriers:AlwaysDeliver:{i} needs both a Client and a Tag.");

        return problems;
    }
}

/// <summary>One client's tag, whose mail reaches its recipient past the allow-list.</summary>
public sealed class AlwaysDeliverRule
{
    /// <summary>The client's handle, for example <c>mailer</c>.</summary>
    public string Client { get; set; } = string.Empty;

    /// <summary>The tag the client puts on the dispatch, as the client sends it.</summary>
    public string Tag { get; set; } = string.Empty;
}

/// <summary>Who mail handed to a deployment really reaches.</summary>
public static class MailReach
{
    /// <summary>The shredder carries it, so nothing leaves.</summary>
    public const string Nobody = "nobody";

    /// <summary>Only the deployment's allowed recipients. Mail to anyone else is shredded.</summary>
    public const string Allowed = "allowed";

    /// <summary>Everyone it is addressed to.</summary>
    public const string Everyone = "everyone";
}

public sealed class ShredderSettings
{
    public string Path { get; set; } = string.Empty;

    public int Keep { get; set; } = 200;

    public ShredderOptions ToOptions() => new() { Path = Path, Keep = Keep };
}

public sealed class MailgunSettings
{
    /// <summary>The API root for a domain that does not name its own.</summary>
    public string BaseUrl { get; set; } = MailgunCourier.DefaultBaseUrl;

    public List<MailgunDomainSettings> Domains { get; set; } = [];

    /// <summary>
    /// The key Mailgun signs its delivery events with, from the account's webhook settings.
    /// It is the key of the account most of the domains belong to; a domain in another account
    /// names its own. With no key here or on any domain every event is refused, so nothing
    /// unsigned is ever recorded.
    /// </summary>
    public string WebhookSigningKey { get; set; } = string.Empty;

    /// <summary>
    /// Every key an event may be signed with: this account's, and that of each domain that
    /// names one. Mailgun signs per account, and the domains here can be in more than one.
    /// </summary>
    public IReadOnlyList<string> SigningKeys() =>
    [
        .. Domains
            .Select(x => x.WebhookSigningKey)
            .Prepend(WebhookSigningKey)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x!.Trim())
            .Distinct(StringComparer.Ordinal)
    ];

    public IReadOnlyList<string> Problems()
    {
        var problems = new List<string>();

        for (var i = 0; i < Domains.Count; i++)
        {
            var at = $"Clip:Couriers:Mailgun:Domains:{i}";

            if (string.IsNullOrWhiteSpace(Domains[i].Domain))
                problems.Add($"{at}:Domain is not set.");

            if (string.IsNullOrWhiteSpace(Domains[i].ApiKey))
                problems.Add($"{at}:ApiKey is not set.");
        }

        var repeated = Domains
            .Where(x => !string.IsNullOrWhiteSpace(x.Domain))
            .GroupBy(x => x.Domain.Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(x => x.Count() > 1)
            .Select(x => x.Key);

        foreach (var domain in repeated)
            problems.Add($"Clip:Couriers:Mailgun:Domains lists {domain} more than once.");

        return problems;
    }

    public IReadOnlyList<MailgunDomainOptions> ToOptions() =>
    [
        .. Domains.Select(x => new MailgunDomainOptions
        {
            Domain = x.Domain.Trim(),
            ApiKey = x.ApiKey,
            BaseUrl = string.IsNullOrWhiteSpace(x.BaseUrl) ? BaseUrl : x.BaseUrl
        })
    ];
}

public sealed class MailgunDomainSettings
{
    public string Domain { get; set; } = string.Empty;

    public string ApiKey { get; set; } = string.Empty;

    /// <summary>Only for a domain in a different Mailgun region from the rest.</summary>
    public string? BaseUrl { get; set; }

    /// <summary>
    /// Only for a domain in a different Mailgun account from the rest: that account's HTTP
    /// webhook signing key. The domain's <see cref="ApiKey"/> is already its own account's.
    /// </summary>
    public string? WebhookSigningKey { get; set; }
}
