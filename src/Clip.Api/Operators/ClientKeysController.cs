using Clip.Api.Clients;
using Clip.Api.Internals;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Clip.Api.Operators;

/// <summary>
/// A client's keys: listing them, issuing one, revoking one, deleting a revoked one.
/// </summary>
/// <remarks>
/// A key is what lets a program send mail as a client, so only an operator issues or revokes
/// one. A manager sees the list for a client they manage, which holds prefixes, labels and
/// dates and never a secret, and deletes a key from it once an operator has revoked it, which
/// changes nothing about who can send; any other client's answers 404. The secret of a new key is in
/// one response and nowhere else: not stored, not logged, and not cached by the browser.
/// </remarks>
[ApiController]
[Authorize(Policy = OperatorAuthenticationHandler.StaffPolicy)]
public sealed class ClientKeysController(
    IClientKeyAdmin keys,
    ReleaseSettings release,
    ILogger<ClientKeysController> logger) : ControllerBase
{
    private const int MaxLabel = 100;

    /// <summary>A client's keys, live ones first. The secrets are never returned.</summary>
    [HttpGet("operator/clients/{handle}/keys")]
    [ProducesResponseType(typeof(IReadOnlyList<ClientKeySummary>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(string handle, CancellationToken cancellationToken)
    {
        if (!Sees(handle))
            return NoSuchClient();

        var list = await keys.ListAsync(handle, cancellationToken);

        return list is null ? NoSuchClient() : Ok(list);
    }

    /// <summary>
    /// Issues a key. The answer holds the whole key, once: Clip keeps only a hash of it.
    /// </summary>
    [Authorize(Policy = OperatorAuthenticationHandler.Policy)]
    [FromTheWebApp]
    [HttpPost("operator/clients/{handle}/keys")]
    [ProducesResponseType(typeof(IssuedKeyResponse), StatusCodes.Status201Created)]
    public async Task<IActionResult> Issue(
        string handle, [FromBody] IssueKeyRequest request, CancellationToken cancellationToken)
    {
        var label = request.Label?.Trim() ?? string.Empty;

        if (label.Length is 0 or > MaxLabel || label.Any(char.IsControl))
            return Problem(
                title: "The key needs a label.",
                detail: $"Say where the key will be used, in at most {MaxLabel} characters.",
                statusCode: StatusCodes.Status400BadRequest);

        var issued = await keys.IssueAsync(handle, label, release.Environment, cancellationToken);

        if (issued is null)
            return NoSuchClient();

        var (key, summary) = issued.Value;

        logger.LogInformation(
            "Operator {Operator} issued key {Prefix} for {Client}, labelled {Label}.",
            Email(), summary.Prefix, handle, label);

        Response.Headers.CacheControl = "no-store";

        return StatusCode(StatusCodes.Status201Created, new IssuedKeyResponse
        {
            Key = key.Value,
            Summary = summary
        });
    }

    /// <summary>Revokes a key. Programs using it are refused from their next request.</summary>
    [Authorize(Policy = OperatorAuthenticationHandler.Policy)]
    [FromTheWebApp]
    [HttpPost("operator/clients/{handle}/keys/{prefix}/revoke")]
    [ProducesResponseType(typeof(ClientKeySummary), StatusCodes.Status200OK)]
    public async Task<IActionResult> Revoke(string handle, string prefix, CancellationToken cancellationToken)
    {
        var (outcome, summary) = await keys.RevokeAsync(handle, prefix, cancellationToken);

        if (outcome == RevokeOutcome.NotFound)
            return Problem(
                title: "No such key",
                detail: $"The client '{handle}' has no key {prefix}.",
                statusCode: StatusCodes.Status404NotFound);

        if (outcome == RevokeOutcome.AlreadyRevoked)
            return Problem(
                title: "That key is already revoked.",
                statusCode: StatusCodes.Status409Conflict);

        logger.LogInformation(
            "Operator {Operator} revoked key {Prefix} of {Client}.", Email(), prefix, handle);

        return Ok(summary);
    }

    /// <summary>
    /// Deletes a revoked key for good, and with it the record of when it was issued, used
    /// and revoked. A key that is still live is refused: revoke it first. An operator deletes
    /// any client's, a manager their own clients'.
    /// </summary>
    [FromTheWebApp]
    [HttpDelete("operator/clients/{handle}/keys/{prefix}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(string handle, string prefix, CancellationToken cancellationToken)
    {
        if (!Sees(handle))
            return NoSuchClient();

        var outcome = await keys.DeleteAsync(handle, prefix, cancellationToken);

        if (outcome == DeleteKeyOutcome.NotFound)
            return Problem(
                title: "No such key",
                detail: $"The client '{handle}' has no key {prefix}.",
                statusCode: StatusCodes.Status404NotFound);

        if (outcome == DeleteKeyOutcome.StillLive)
            return Problem(
                title: "That key is still live.",
                detail: "Revoke the key before deleting it.",
                statusCode: StatusCodes.Status409Conflict);

        logger.LogInformation(
            "{Role} {Operator} deleted revoked key {Prefix} of {Client}.",
            User.FindFirst(OperatorAuthenticationHandler.RoleClaim)?.Value, Email(), prefix, handle);

        return NoContent();
    }

    /// <summary>Whether this person sees the client: an operator any, a manager their own.</summary>
    private bool Sees(string handle) =>
        User.HasClaim(OperatorAuthenticationHandler.RoleClaim, OperatorAuthenticationHandler.OperatorRole)
        || User.FindAll(OperatorAuthenticationHandler.ClientClaim)
            .Any(x => string.Equals(x.Value, handle, StringComparison.OrdinalIgnoreCase));

    private string Email() =>
        User.FindFirst(OperatorAuthenticationHandler.EmailClaim)?.Value ?? "unknown";

    private ObjectResult NoSuchClient() => Problem(
        title: "No such client",
        statusCode: StatusCodes.Status404NotFound);
}

public sealed class IssueKeyRequest
{
    /// <summary>Where the key will be used, so it can be told apart later.</summary>
    public string? Label { get; set; }
}

public sealed class IssuedKeyResponse
{
    /// <summary>The whole key. This is the only time it is shown.</summary>
    public string Key { get; set; } = string.Empty;

    public ClientKeySummary Summary { get; set; } = new();
}
