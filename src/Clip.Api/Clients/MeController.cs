using Microsoft.AspNetCore.Mvc;

namespace Clip.Api.Clients;

/// <summary>
/// Tells a caller who Clip thinks it is.
/// </summary>
/// <remarks>
/// The first call to make with a new key: it proves the key works and shows which sending
/// domains it carries, before any mail is involved.
/// </remarks>
public sealed class MeController : ControllerBase
{
    [HttpGet("me")]
    [ProducesResponseType(typeof(MeResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public ActionResult<MeResponse> Get()
    {
        var client = ClientIdentity.From(User);
        if (client is null)
            return Unauthorized();

        return Ok(new MeResponse
        {
            ClientHandle = client.Handle,
            ClientName = client.Name,
            KeyPrefix = client.KeyPrefix,
            Domains = client.Domains,
        });
    }
}

public sealed class MeResponse
{
    public string ClientHandle { get; set; } = string.Empty;

    public string ClientName { get; set; } = string.Empty;

    public string KeyPrefix { get; set; } = string.Empty;

    public IReadOnlyList<string> Domains { get; set; } = [];
}
