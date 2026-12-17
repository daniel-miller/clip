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
    IHttpClientFactory clients,
    ILoggerFactory loggers) : ICourierSource
{
    public const string Shredder = "shredder";
    public const string Mailgun = "mailgun";

    public const string HttpClientName = "mailgun";

    public static readonly IReadOnlyList<string> Names = [Shredder, Mailgun];

    /// <summary>The one a dispatch uses.</summary>
    public async Task<ICourier> ActiveAsync(CancellationToken ct = default) =>
        Build((await active.ReadAsync(ct)).Active)!;

    /// <summary>Builds a courier by name, or null when there is no courier by that name.</summary>
    public ICourier? Build(string name) => name.Trim().ToLowerInvariant() switch
    {
        Shredder => new ShredderCourier(settings.Shredder.ToOptions(), loggers.CreateLogger<ShredderCourier>()),
        Mailgun => Guarded(new MailgunCourier(clients.CreateClient(HttpClientName), settings.Mailgun.ToOptions())),
        _ => null
    };

    /// <summary>
    /// A courier that sends, wrapped so it only reaches the allowed recipients when this
    /// deployment has a list of them.
    /// </summary>
    private ICourier Guarded(ICourier real)
    {
        var allowed = new RecipientAllowList(settings.AllowedRecipients);

        return allowed.IsOpen
            ? real
            : new AllowListCourier(
                real, Build(Shredder)!, allowed, new AlwaysDeliverList(settings.AlwaysDeliver));
    }
}
