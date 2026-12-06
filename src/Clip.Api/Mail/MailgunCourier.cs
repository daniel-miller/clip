using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Serialization;

namespace Clip.Api.Mail;

/// <summary>One Mailgun sending domain and the key that sends from it.</summary>
public sealed record MailgunDomainOptions
{
    public required string Domain { get; init; }

    public required string ApiKey { get; init; }

    /// <summary>The API root, which differs for Mailgun's EU region.</summary>
    public string BaseUrl { get; init; } = MailgunCourier.DefaultBaseUrl;
}

/// <summary>
/// Mailgun over HttpClient, for any number of sending domains.
/// </summary>
/// <remarks>
/// <para>
/// Each domain has its own API key in Mailgun, so the message's domain picks the credentials.
/// A domain Clip holds no key for is refused here and never falls back to another domain's:
/// mail sent from the wrong domain is delivered, which is what makes it worse than mail that
/// fails.
/// </para>
/// <para>
/// The message is never given a delivery time. Holding mail until it is due is Clip's own job,
/// because a message handed to Mailgun early can no longer be cancelled one at a time.
/// </para>
/// <para>
/// Mailgun's send endpoint takes form encoding, not JSON, so the request is built by hand. The
/// response is JSON.
/// </para>
/// </remarks>
public sealed class MailgunCourier : ICourier
{
    public const string DefaultBaseUrl = "https://api.mailgun.net/v3";

    /// <summary>The variable that ties a delivery event back to its delivery row.</summary>
    public const string DeliveryVariable = "clip-delivery-id";

    private readonly HttpClient _client;
    private readonly Dictionary<string, MailgunDomainOptions> _domains;

    public MailgunCourier(HttpClient client, IEnumerable<MailgunDomainOptions> domains)
    {
        _client = client;
        _domains = domains.ToDictionary(x => x.Domain.Trim(), StringComparer.OrdinalIgnoreCase);
    }

    public string Name => "mailgun";

    public bool Sends => true;

    public bool Carries(string domain) => _domains.ContainsKey(domain.Trim());

    public async Task<CourierResult> SendAsync(
        CourierMessage message, CancellationToken cancellationToken = default)
    {
        if (!_domains.TryGetValue(message.Domain.Trim(), out var domain))
            return CourierResult.Refused($"No Mailgun credentials are configured for {message.Domain}.");

        var url = $"{domain.BaseUrl.TrimEnd('/')}/{domain.Domain}/messages";

        // A file missing from disk is refused here, and for good: sending the message without
        // it would deliver something the client did not write.
        var missing = message.Attachments.FirstOrDefault(x => !File.Exists(x.Path));
        if (missing is not null)
            return CourierResult.Refused($"The file '{missing.Name}' is no longer on disk.");

        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = Content(message)
        };

        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"api:{domain.ApiKey}")));

        HttpResponseMessage response;
        try
        {
            response = await _client.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            return CourierResult.Unavailable($"Mailgun could not be reached: {ex.Message}");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // HttpClient reports its own timeout as a cancellation. The caller did not cancel,
            // so this is Mailgun being slow.
            return CourierResult.Unavailable("Mailgun did not answer in time.");
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                // Mailgun explains a rejection in the body. Keeping only the status code is
                // what makes a delivery failure hard to diagnose a week later.
                var detail = await response.Content.ReadAsStringAsync(cancellationToken);
                var error = $"{(int)response.StatusCode} {response.ReasonPhrase}: {detail.Trim()}";

                if (response.StatusCode == HttpStatusCode.TooManyRequests)
                    return CourierResult.TooFast(error, RetryAfter(response));

                return TryLater(response.StatusCode)
                    ? CourierResult.Unavailable(error)
                    : CourierResult.Refused(error);
            }

            var queued = await response.Content.ReadFromJsonAsync<MailgunAccepted>(cancellationToken);

            return CourierResult.Queued(queued?.Id);
        }
    }

    /// <summary>
    /// How long Mailgun asked to be left alone, from the Retry-After header, as seconds or as
    /// a date. Null when it did not say.
    /// </summary>
    private static TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        if (header is null)
            return null;

        var wait = header.Delta ?? (header.Date is { } date ? date - DateTimeOffset.UtcNow : null);
        return wait > TimeSpan.Zero ? wait : null;
    }

    /// <summary>
    /// Too many requests, a timeout, or a fault on Mailgun's side: the message itself was not
    /// judged, so it is worth sending again. Any other refusal is about the message.
    /// </summary>
    private static bool TryLater(HttpStatusCode status) =>
        status is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout || (int)status >= 500;

    /// <summary>
    /// Form encoding for a message with no files, which is nearly all of them, and multipart
    /// when there are files to carry.
    /// </summary>
    private static HttpContent Content(CourierMessage message)
    {
        if (message.Attachments.Count == 0)
            return new FormUrlEncodedContent(Fields(message));

        var form = new MultipartFormDataContent();

        foreach (var field in Fields(message))
            form.Add(new StringContent(field.Value, Encoding.UTF8), field.Key);

        foreach (var attachment in message.Attachments)
        {
            // Read from disk as the request is written, so a batch of sends never holds the
            // same file in memory eight times over.
            var file = new StreamContent(new FileStream(
                attachment.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true));

            if (MediaTypeHeaderValue.TryParse(attachment.ContentType, out var contentType))
                file.Headers.ContentType = contentType;

            // Mailgun matches an inline image to the html's cid: by the part's file name, so
            // an inline part is named by its content id and not by the file it came from.
            if (attachment.IsInline)
                form.Add(file, "inline", attachment.ContentId!);
            else
                form.Add(file, "attachment", attachment.Name);
        }

        return form;
    }

    private static IEnumerable<KeyValuePair<string, string>> Fields(CourierMessage message)
    {
        yield return new("from", message.From);
        yield return new("to", message.To);

        if (message.Cc.Count > 0)
            yield return new("cc", string.Join(",", message.Cc));

        // Mailgun strips the bcc field from the delivered message, so these addresses are
        // copied and never disclosed to the recipient.
        if (message.Bcc.Count > 0)
            yield return new("bcc", string.Join(",", message.Bcc));

        if (!string.IsNullOrWhiteSpace(message.Sender))
            yield return new("h:Sender", message.Sender);

        if (!string.IsNullOrWhiteSpace(message.ReplyTo))
            yield return new("h:Reply-To", message.ReplyTo);

        yield return new("subject", message.Subject);

        if (!string.IsNullOrWhiteSpace(message.Text))
            yield return new("text", message.Text);

        if (!string.IsNullOrWhiteSpace(message.Html))
            yield return new("html", message.Html);

        if (!string.IsNullOrWhiteSpace(message.Tag))
            yield return new("o:tag", message.Tag);

        if (!string.IsNullOrWhiteSpace(message.Priority))
            yield return new("h:X-Priority", message.Priority);

        // The caller's variables go out as they came in. An application that already reads
        // Mailgun's delivery events finds its own names in them, unchanged.
        foreach (var variable in message.Variables)
            if (!string.Equals(variable.Key, DeliveryVariable, StringComparison.OrdinalIgnoreCase))
                yield return new($"v:{variable.Key}", variable.Value);

        yield return new($"v:{DeliveryVariable}", message.DeliveryId.ToString());
    }

    private sealed record MailgunAccepted
    {
        [JsonPropertyName("id")]
        public string? Id { get; init; }
    }
}
