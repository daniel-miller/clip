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
    /// Mail that reaches its recipient whether or not the recipient is allowed: one app's
    /// mailouts carrying one tag, when the mailout holds a single message. A test environment
    /// uses it for mail a real person asks for, such as a password reset. It changes nothing
    /// while <see cref="AllowedRecipients"/> is empty, because then everyone is reached anyway.
    /// These are the defaults: operators add tags and take these away in the web app,
    /// and <see cref="AlwaysDeliverRules"/> says what applies.
    /// </summary>
    public List<AlwaysDeliverRule> AlwaysDeliver { get; set; } = [];

    /// <summary>
    /// The courier configuration names, normalized. An operator can put one that reaches fewer
    /// people in its place, so what carries the mail is <see cref="ActiveCourier"/>'s answer.
    /// </summary>
    public string ConfiguredName() =>
        string.IsNullOrWhiteSpace(Active) ? Couriers.Shredder : Active.Trim().ToLowerInvariant();

    /// <summary>
    /// Who mail handed to this deployment would really reach with this courier carrying it.
    /// One of <see cref="MailReach"/>.
    /// </summary>
    public string Reach(string courier) =>
        courier == Couriers.Shredder ? MailReach.Nobody
        : new RecipientAllowList(AllowedRecipients).IsOpen ? MailReach.Everyone
        : MailReach.Allowed;

    public IReadOnlyList<string> Problems()
    {
        var problems = new List<string>();
        var active = ConfiguredName();

        // A misspelled courier is an error and not a quiet fall back to the shredder: in
        // production that fallback would accept every mailout and deliver none of them.
        if (!Couriers.Names.Contains(active))
            problems.Add(
                $"Clip:Couriers:Active is '{Active}', which is not a courier. "
                + $"Use {string.Join(" or ", Couriers.Names)}.");

        problems.AddRange(Mailgun.Problems());

        if (active == Couriers.Mailgun && Mailgun.Domains.Count == 0)
            problems.Add(
                "Clip:Couriers:Active is mailgun but Clip:Couriers:Mailgun:Domains is empty, "
                + "so there is nothing to send from.");

        // A rule with no tag, or no app, would be read as covering more mail than whoever
        // wrote it meant, so it stops the API instead of being skipped.
        for (var i = 0; i < AlwaysDeliver.Count; i++)
            if (string.IsNullOrWhiteSpace(AlwaysDeliver[i]?.App)
                || string.IsNullOrWhiteSpace(AlwaysDeliver[i]?.Tag))
                problems.Add(
                    $"Clip:Couriers:AlwaysDeliver:{i} needs both an App and a Tag.");

        return problems;
    }
}

/// <summary>One app's tag, whose mail reaches its recipient past the allow-list.</summary>
public sealed class AlwaysDeliverRule
{
    /// <summary>The app's handle, for example <c>mailer</c>.</summary>
    public string App { get; set; } = string.Empty;

    /// <summary>
    /// <see cref="App"/> under its old name, so configuration written before the rename still
    /// names its app. <see cref="App"/> wins when a rule gives both.
    /// </summary>
    public string? Client
    {
        get => null;
        set
        {
            if (string.IsNullOrWhiteSpace(App))
                App = value ?? string.Empty;
        }
    }

    /// <summary>The tag the app puts on the mailout, as the app sends it.</summary>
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

    /// <summary>How many people a reach lets mail through to, as a number to compare.</summary>
    public static int Breadth(string reach) => reach switch
    {
        Nobody => 0,
        Allowed => 1,
        _ => 2
    };
}

public sealed class ShredderSettings
{
    public string Path { get; set; } = string.Empty;

    public int Keep { get; set; } = 500;

    public ShredderOptions ToOptions() => new() { Path = Path, Keep = Keep };
}

public sealed class MailgunSettings
{
    /// <summary>The API root for a domain that does not name its own.</summary>
    public string BaseUrl { get; set; } = MailgunCourier.DefaultBaseUrl;

    public List<MailgunDomainSettings> Domains { get; set; } = [];

    /// <summary>
    /// The key Mailgun signs its delivery events with, from the account's webhook settings.
    /// A deployment works with one Mailgun account, so there is one key. Without it every event
    /// is refused, so nothing unsigned is ever recorded.
    /// </summary>
    public string WebhookSigningKey { get; set; } = string.Empty;

    /// <summary>
    /// The variable, among those a sender attaches to its own messages, that says which of the
    /// sender's queues or environments a message came from. Its value is shown with each event
    /// as the queue. Empty shows none.
    /// </summary>
    public string QueueVariable { get; set; } = string.Empty;

    /// <summary>
    /// What divides a queue's name into parts, when the sender builds it from more than one
    /// fact. A hyphen unless said otherwise.
    /// </summary>
    public string QueueSeparator { get; set; } = "-";

    /// <summary>
    /// What to call the parts of a queue's name, in order: the first is what comes before the
    /// separator and the second is the rest. The events page offers a filter for each. Empty
    /// offers none, and a third name is ignored.
    /// </summary>
    public List<string> QueueParts { get; set; } = [];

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
}
