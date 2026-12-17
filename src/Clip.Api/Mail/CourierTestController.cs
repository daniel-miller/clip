using Clip.Api.Clients;

using Microsoft.AspNetCore.Mvc;

namespace Clip.Api.Mail;

/// <summary>
/// A way for a client to prove a courier works from one of its domains.
/// </summary>
[ApiController]
public sealed class CourierTestController(Couriers couriers) : ControllerBase
{
    /// <summary>
    /// Sends one fixed message to one address through the named courier.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Nothing is recorded: this proves a courier and a domain's credentials work, and it is
    /// not a dispatch. The wording is fixed, so the endpoint cannot be used to send anything
    /// but a message that says it is a test.
    /// </para>
    /// <para>
    /// The courier tested does not have to be the active one. That is the case worth having:
    /// checking a Mailgun key from an environment whose active courier destroys mail, without
    /// switching that environment over to Mailgun to do it.
    /// </para>
    /// <para>
    /// The allow-list still applies, so on a test environment a message to an address it does
    /// not hold is shredded. The answer says what happened to this message, and why, rather
    /// than what the courier can do, since a test that was shredded proves nothing about a key.
    /// </para>
    /// </remarks>
    [HttpPost("couriers/{name}/test")]
    [ProducesResponseType(typeof(CourierTestResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Test(
        string name, [FromBody] CourierTestRequest request, CancellationToken cancellationToken)
    {
        var client = ClientIdentity.From(User);
        if (client is null)
            return Unauthorized();

        var courier = couriers.Build(name);
        if (courier is null)
            return Problem(
                title: "Unknown courier",
                statusCode: StatusCodes.Status404NotFound,
                detail: $"There is no courier called '{name}'. There is "
                    + $"{string.Join(" and ", Couriers.Names)}.");

        var to = request.To?.Trim() ?? string.Empty;
        if (!MailAddresses.LooksLikeOne(to))
            return Problem(
                title: "That is not an address.",
                statusCode: StatusCodes.Status400BadRequest,
                detail: "Send one email address in 'to', for example you@example.org.");

        var domain = request.Domain?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!client.MayUse(domain))
            return Problem(
                title: "That domain is not yours to send from.",
                statusCode: StatusCodes.Status403Forbidden,
                detail: $"The client '{client.Handle}' has not been granted '{domain}'. "
                    + "GET /me lists the domains it may use.");

        var fromAddress = string.IsNullOrWhiteSpace(request.FromAddress)
            ? $"postmaster@{domain}"
            : request.FromAddress.Trim();

        if (!MailAddresses.LooksLikeOne(fromAddress) || !MailAddresses.IsAt(fromAddress, domain))
            return Problem(
                title: "The sender is not on the sending domain.",
                statusCode: StatusCodes.Status422UnprocessableEntity,
                detail: $"'fromAddress' must be an address at {domain}.");

        if (!courier.Carries(domain))
            return Problem(
                title: $"The {courier.Name} courier cannot send from that domain.",
                statusCode: StatusCodes.Status422UnprocessableEntity,
                detail: $"Clip holds no {courier.Name} credentials for {domain}.");

        var result = await courier.SendAsync(new CourierMessage
        {
            DeliveryId = Guid.Empty,
            Domain = domain,
            From = CourierMessage.FormatFrom($"Clip test ({client.Name})", fromAddress),
            To = to,
            Subject = "Clip courier test",
            Text = Wording(courier, client, domain),
            Html = $"<p>{Wording(courier, client, domain)}</p>",
            Tag = "clip-test",
            // Without it the shredder would say the environment shreds all mail, which is not
            // so when the shredder was only asked for by name.
            ShreddedBecause = courier.Name == Couriers.Shredder
                ? new DeliveryReason(DeliveryReason.ShredderTest)
                : null
        }, cancellationToken);

        return Ok(new CourierTestResponse
        {
            Courier = courier.Name,
            Sends = result.Sent ?? courier.Sends,
            Reason = result.Reason?.Code,
            ReasonDetail = result.Reason?.Detail,
            Domain = domain,
            To = to,
            Accepted = result.Accepted,
            Retryable = result.Retryable,
            MessageId = result.MessageId,
            Error = result.Error
        });
    }

    private static string Wording(ICourier courier, ClientIdentity client, string domain) =>
        $"This is a test of the {courier.Name} courier, sent through Clip from {domain} at the "
        + $"request of {client.Name}. Nobody is due a message because of it, and nothing about "
        + "it was recorded as sent.";

}

public sealed class CourierTestRequest
{
    /// <summary>The sending domain, which the client must have been granted.</summary>
    public string? Domain { get; set; }

    /// <summary>The sender's address on that domain. Defaults to postmaster.</summary>
    public string? FromAddress { get; set; }

    public string? To { get; set; }
}

public sealed class CourierTestResponse
{
    public string Courier { get; set; } = string.Empty;

    /// <summary>
    /// Whether the message really left Clip. False when the courier destroys mail, or when the
    /// allow-list does not hold the address, so an accepted message went nowhere.
    /// </summary>
    public bool Sends { get; set; }

    /// <summary>
    /// Why the message was sent or shredded, as a delivery would record it. Null where the
    /// courier sends to everyone.
    /// </summary>
    public string? Reason { get; set; }

    /// <summary>What the reason turned on, such as the allow-list entry.</summary>
    public string? ReasonDetail { get; set; }

    public string Domain { get; set; } = string.Empty;

    public string To { get; set; } = string.Empty;

    public bool Accepted { get; set; }

    public bool Retryable { get; set; }

    public string? MessageId { get; set; }

    public string? Error { get; set; }
}
