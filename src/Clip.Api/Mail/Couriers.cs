namespace Clip.Api.Mail;

/// <summary>Where the worker gets the courier that carries the mail.</summary>
public interface ICourierSource
{
    Task<ICourier> ActiveAsync(CancellationToken ct = default);
}

/// <summary>
/// The couriers this deployment knows about, and which one carries the mail.
/// </summary>
/// <remarks>
/// Which one is active is <see cref="ActiveCourier"/>'s answer: configuration's courier, or
/// one an operator chose that reaches fewer people. Nothing at run time can make it reach more.
/// </remarks>
public sealed class Couriers(
    CourierSettings settings,
    ActiveCourier active,
    AlwaysDeliverRules always,
    IHttpClientFactory clients,
    ILoggerFactory loggers) : ICourierSource
{
    public const string Shredder = "shredder";
    public const string Mailgun = "mailgun";

    public const string HttpClientName = "mailgun";

    public static readonly IReadOnlyList<string> Names = [Shredder, Mailgun];

    /// <summary>
    /// The one a dispatch uses, measured against the always-deliver rules as they stand now.
    /// </summary>
    public async Task<ICourier> ActiveAsync(CancellationToken ct = default)
    {
        var name = (await active.ReadAsync(ct)).Active;

        // The rules only matter to a courier that sends past an allow-list, so an environment
        // that reaches everyone, or nobody, never reads them.
        var rules = settings.Reach(name) == MailReach.Allowed ? await always.ReadAsync(ct) : null;

        return Build(name, rules)!;
    }

    /// <summary>
    /// Builds a courier by name, or null when there is no courier by that name. Without rules,
    /// nothing goes past the allow-list.
    /// </summary>
    public ICourier? Build(string name, AlwaysDeliverList? rules = null) => name.Trim().ToLowerInvariant() switch
    {
        Shredder => new ShredderCourier(settings.Shredder.ToOptions(), loggers.CreateLogger<ShredderCourier>()),
        Mailgun => Guarded(new MailgunCourier(clients.CreateClient(HttpClientName), settings.Mailgun.ToOptions()), rules),
        _ => null
    };

    /// <summary>
    /// A courier that sends, wrapped so it only reaches the allowed recipients when this
    /// deployment has a list of them.
    /// </summary>
    private ICourier Guarded(ICourier real, AlwaysDeliverList? rules)
    {
        var allowed = new RecipientAllowList(settings.AllowedRecipients);

        return allowed.IsOpen ? real : new AllowListCourier(real, Build(Shredder)!, allowed, rules);
    }
}
