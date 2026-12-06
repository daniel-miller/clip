using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Clip.Api.Operators;

public interface ITicketRedeemer
{
    /// <summary>
    /// The email address of the person that company's broker signed in, or null when the
    /// ticket is not good or the broker could not be asked.
    /// </summary>
    Task<string?> RedeemAsync(Company company, string ticket, CancellationToken ct = default);
}

/// <summary>
/// The back-channel half of signing in through the SAML broker.
/// </summary>
/// <remarks>
/// The browser carries an opaque, single-use ticket. Who it stands for travels on this
/// server-to-server call, which Clip authenticates itself on, so a ticket seen in a redirect
/// is worth nothing without the client secret.
/// </remarks>
public sealed class TicketRedeemer(IHttpClientFactory clients, ILogger<TicketRedeemer> logger)
    : ITicketRedeemer
{
    public const string HttpClientName = "broker";

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    public async Task<string?> RedeemAsync(
        Company company, string ticket, CancellationToken ct = default)
    {
        var broker = company.Broker;

        using var request = new HttpRequestMessage(
            HttpMethod.Post, $"{broker.BaseUrl.TrimEnd('/')}/tickets/redeem")
        {
            Content = JsonContent.Create(new { ticket })
        };

        request.Headers.TryAddWithoutValidation("X-Audience", broker.Audience);
        request.Headers.TryAddWithoutValidation("X-Api-Key", broker.ClientSecret);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        try
        {
            using var response = await clients.CreateClient(HttpClientName).SendAsync(request, ct);

            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "The SAML broker refused a ticket with {StatusCode}.", (int)response.StatusCode);
                return null;
            }

            var redeemed = await response.Content.ReadFromJsonAsync<Redeemed>(Json, ct);

            // The broker vouches for a person within a company. A ticket for any other
            // company's sign-in is not one Clip asked for, and believing it would let one
            // identity provider speak for another's people.
            if (!string.Equals(redeemed?.Company, company.Handle, StringComparison.OrdinalIgnoreCase))
            {
                logger.LogWarning("The SAML broker redeemed a ticket for another company.");
                return null;
            }

            return string.IsNullOrWhiteSpace(redeemed?.User?.Email) ? null : redeemed.User.Email.Trim();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            // Logged without the ticket: a ticket in a log outlives its 60 seconds.
            logger.LogError(ex, "The SAML broker could not be asked at {BaseUrl}.", broker.BaseUrl);
            return null;
        }
    }

    private sealed class Redeemed
    {
        public string? Company { get; set; }

        public RedeemedUser? User { get; set; }
    }

    private sealed class RedeemedUser
    {
        public string? Email { get; set; }
    }
}
