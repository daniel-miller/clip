using Clip.Api.Mail;

using Microsoft.AspNetCore.Mvc;

namespace Clip.Api.Apps;

/// <summary>
/// Tells a caller who Clip thinks it is, and what this deployment does with its mail.
/// </summary>
/// <remarks>
/// The first call to make with a new key: it proves the key works and shows which sending
/// domains it carries, before any mail is involved. An app that must not email real people
/// from a test environment reads <see cref="MeResponse.MailReaches"/> here before it hands
/// anything over.
/// </remarks>
public sealed class MeController(
    CourierSettings couriers, ActiveCourier active, AlwaysDeliverRules always) : ControllerBase
{
    [HttpGet("me")]
    [ProducesResponseType(typeof(MeResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<MeResponse>> Get(CancellationToken cancellationToken)
    {
        var app = AppIdentity.From(User);
        if (app is null)
            return Unauthorized();

        // The courier in force, which an operator may have chosen in place of configuration's,
        // so an app that asks before sending is told what will really happen to its mail.
        var courier = (await active.ReadAsync(cancellationToken)).Active;
        var reaches = couriers.Reach(courier);

        return Ok(new MeResponse
        {
            AppHandle = app.Handle,
            AppName = app.Name,
            ClientHandle = app.Handle,
            ClientName = app.Name,
            KeyPrefix = app.KeyPrefix,
            Domains = app.Domains,
            Courier = courier,
            MailReaches = reaches,
            AlwaysDelivered = await AlwaysDelivered(app.Handle, reaches, cancellationToken)
        });
    }

    /// <summary>
    /// The app's tags that go past the allow-list, when there is one: configuration's, as
    /// operators changed them.
    /// </summary>
    private async Task<List<string>> AlwaysDelivered(string handle, string reaches, CancellationToken ct) =>
        reaches != MailReach.Allowed
            ? []
            : [
                .. (await always.InForceAsync(handle, ct))
                    .Select(x => x.Tag)
                    .Order(StringComparer.Ordinal)
            ];
}

public sealed class MeResponse
{
    public string AppHandle { get; set; } = string.Empty;

    public string AppName { get; set; } = string.Empty;

    /// <summary><see cref="AppHandle"/> under its old name, for programs that still read it.</summary>
    public string ClientHandle { get; set; } = string.Empty;

    /// <summary><see cref="AppName"/> under its old name, for programs that still read it.</summary>
    public string ClientName { get; set; } = string.Empty;

    public string KeyPrefix { get; set; } = string.Empty;

    public IReadOnlyList<string> Domains { get; set; } = [];

    /// <summary>The courier that carries this deployment's mail: shredder or mailgun.</summary>
    public string Courier { get; set; } = string.Empty;

    /// <summary>
    /// Who that mail really reaches: <c>nobody</c>, <c>allowed</c> (only this deployment's
    /// allowed recipients) or <c>everyone</c>. The list itself is not shown.
    /// </summary>
    public string MailReaches { get; set; } = string.Empty;

    /// <summary>
    /// The tags of this app's mail that reach their recipient anyway when
    /// <see cref="MailReaches"/> is <c>allowed</c>, provided the mailout holds one message.
    /// Empty otherwise.
    /// </summary>
    public IReadOnlyList<string> AlwaysDelivered { get; set; } = [];
}
