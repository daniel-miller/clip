using System.Net;
using System.Text;

using Clip.Api.Mail;

namespace Clip.Api.Tests;

/// <summary>
/// Stands in for Mailgun: records what was posted and answers as it was told to.
/// </summary>
internal sealed class RecordingHandler(HttpStatusCode status, string body) : HttpMessageHandler
{
    public int Calls { get; private set; }

    public string? Url { get; private set; }

    public string? Scheme { get; private set; }

    public string? Parameter { get; private set; }

    public Dictionary<string, string> Fields { get; } = [];

    public bool IsMultipart { get; private set; }

    /// <summary>The files of a multipart request: which part, under what name, holding what.</summary>
    public List<SentFile> Files { get; } = [];

    public sealed record SentFile(string Part, string FileName, string? ContentType, byte[] Bytes);

    /// <summary>Sent as the Retry-After header, when set.</summary>
    public int? RetryAfterSeconds { get; init; }

    /// <summary>Thrown in place of an answer, to play a network failure.</summary>
    public Exception? Throws { get; init; }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Calls++;
        Url = request.RequestUri?.ToString();
        Scheme = request.Headers.Authorization?.Scheme;
        Parameter = request.Headers.Authorization?.Parameter;

        IsMultipart = request.Content is MultipartFormDataContent;

        if (request.Content is MultipartFormDataContent form)
        {
            // A part with a file name is a file; any other part is a field.
            foreach (var part in form)
            {
                var disposition = part.Headers.ContentDisposition!;
                var name = disposition.Name!.Trim('"');

                if (disposition.FileName is null && disposition.FileNameStar is null)
                    Fields[name] = await part.ReadAsStringAsync(cancellationToken);
                else
                    Files.Add(new SentFile(
                        name,
                        (disposition.FileNameStar ?? disposition.FileName)!.Trim('"'),
                        part.Headers.ContentType?.MediaType,
                        await part.ReadAsByteArrayAsync(cancellationToken)));
            }
        }
        else
        {
            var encoded = await request.Content!.ReadAsStringAsync(cancellationToken);

            foreach (var pair in encoded.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = pair.Split('=', 2);
                Fields[Uri.UnescapeDataString(parts[0].Replace('+', ' '))] =
                    Uri.UnescapeDataString(parts[1].Replace('+', ' '));
            }
        }

        if (Throws is not null)
            throw Throws;

        var response = new HttpResponseMessage(status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };

        if (RetryAfterSeconds is { } seconds)
            response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(
                TimeSpan.FromSeconds(seconds));

        return response;
    }
}

public sealed class MailgunCourierTests
{
    private static readonly MailgunDomainOptions[] Domains =
    [
        new() { Domain = "mg.globex.example", ApiKey = "key-mailer", BaseUrl = "https://api.mailgun.net/v3/" },
        new() { Domain = "mail.acme.example", ApiKey = "key-acme", BaseUrl = "https://api.eu.mailgun.net/v3" }
    ];

    private static readonly Guid DeliveryId = Guid.Parse("44444444-4444-4444-4444-444444444444");

    private static CourierMessage Message() => new()
    {
        DeliveryId = DeliveryId,
        Domain = "mg.globex.example",
        From = "\"Globex Mail\" <noreply@mg.globex.example>",
        To = "learner@example.org",
        Subject = "Your course starts Monday",
        Html = "<p>See you there.</p>"
    };

    private static RecordingHandler Accepting() =>
        new(HttpStatusCode.OK, """{"id":"<20261120.1@mg.globex.example>","message":"Queued. Thank you."}""");

    [Fact]
    public async Task Posts_to_the_messages_domain_with_that_domains_key()
    {
        var handler = Accepting();
        var courier = new MailgunCourier(new HttpClient(handler), Domains);

        var result = await courier.SendAsync(Message());

        Assert.Equal("https://api.mailgun.net/v3/mg.globex.example/messages", handler.Url);
        Assert.Equal("Basic", handler.Scheme);
        Assert.Equal("api:key-mailer", Encoding.UTF8.GetString(Convert.FromBase64String(handler.Parameter!)));

        Assert.True(result.Accepted);
        Assert.Equal("<20261120.1@mg.globex.example>", result.MessageId);
    }

    [Fact]
    public async Task A_second_domain_uses_its_own_key_and_region()
    {
        var handler = Accepting();
        var courier = new MailgunCourier(new HttpClient(handler), Domains);

        await courier.SendAsync(Message() with { Domain = "Mail.Acme.example" });

        Assert.Equal("https://api.eu.mailgun.net/v3/mail.acme.example/messages", handler.Url);
        Assert.Equal("api:key-acme", Encoding.UTF8.GetString(Convert.FromBase64String(handler.Parameter!)));
    }

    [Fact]
    public async Task A_domain_without_credentials_is_refused_and_nothing_is_posted()
    {
        var handler = Accepting();
        var courier = new MailgunCourier(new HttpClient(handler), Domains);

        var result = await courier.SendAsync(Message() with { Domain = "acmemail.example" });

        Assert.False(result.Accepted);
        Assert.False(result.Retryable);
        Assert.Contains("acmemail.example", result.Error);
        Assert.Equal(0, handler.Calls);
        Assert.False(courier.Carries("acmemail.example"));
        Assert.True(courier.Carries("MG.globex.example"));
    }

    [Fact]
    public async Task Sends_the_fields_mailgun_expects()
    {
        var handler = Accepting();
        var courier = new MailgunCourier(new HttpClient(handler), Domains);

        await courier.SendAsync(Message() with
        {
            Sender = "system@mg.globex.example",
            ReplyTo = "registrar@example.org",
            Cc = ["supervisor@example.org", "manager@example.org"],
            Bcc = ["boss@example.org"],
            Text = "See you there.",
            Tag = "Post Office",
            Priority = "High",
            Variables = new Dictionary<string, string>
            {
                ["mailout-id"] = "7f0c2a",
                ["queue-name"] = "mailgun-webhooks-dev-e03",
                ["sender-domain"] = "mg.globex.example"
            }
        });

        var fields = handler.Fields;

        Assert.Equal("\"Globex Mail\" <noreply@mg.globex.example>", fields["from"]);
        Assert.Equal("learner@example.org", fields["to"]);
        Assert.Equal("supervisor@example.org,manager@example.org", fields["cc"]);
        Assert.Equal("boss@example.org", fields["bcc"]);
        Assert.Equal("system@mg.globex.example", fields["h:Sender"]);
        Assert.Equal("registrar@example.org", fields["h:Reply-To"]);
        Assert.Equal("Your course starts Monday", fields["subject"]);
        Assert.Equal("See you there.", fields["text"]);
        Assert.Equal("<p>See you there.</p>", fields["html"]);
        Assert.Equal("Post Office", fields["o:tag"]);
        Assert.Equal("High", fields["h:X-Priority"]);

        // The caller's variables go out under the caller's names: Mailer's webhook pipeline
        // requires these three and routes on them.
        Assert.Equal("7f0c2a", fields["v:mailout-id"]);
        Assert.Equal("mailgun-webhooks-dev-e03", fields["v:queue-name"]);
        Assert.Equal("mg.globex.example", fields["v:sender-domain"]);

        // And Clip's own, which is how an event finds its delivery row.
        Assert.Equal(DeliveryId.ToString(), fields["v:clip-delivery-id"]);
    }

    [Fact]
    public async Task Optional_fields_are_omitted_and_no_delivery_time_is_ever_sent()
    {
        var handler = Accepting();
        var courier = new MailgunCourier(new HttpClient(handler), Domains);

        await courier.SendAsync(Message());

        foreach (var absent in new[] { "cc", "bcc", "text", "h:Sender", "h:Reply-To", "h:X-Priority", "o:tag", "o:deliverytime" })
            Assert.False(handler.Fields.ContainsKey(absent), $"{absent} should not be sent");
    }

    [Fact]
    public async Task Files_travel_as_multipart_with_an_inline_image_named_by_its_content_id()
    {
        using var folder = new TemporaryFolder();
        Directory.CreateDirectory(folder.Path);
        var pdf = Path.Combine(folder.Path, "a");
        var png = Path.Combine(folder.Path, "b");
        File.WriteAllBytes(pdf, [1, 2, 3, 4]);
        File.WriteAllBytes(png, [9, 8, 7]);

        var handler = Accepting();
        var courier = new MailgunCourier(new HttpClient(handler), Domains);

        var result = await courier.SendAsync(Message() with
        {
            Tag = "Post Office",
            Attachments =
            [
                new() { Name = "Agenda (final).pdf", ContentType = "application/pdf", Path = pdf },
                new() { Name = "company logo.png", ContentType = "image/png", ContentId = "logo", Path = png }
            ]
        });

        Assert.True(result.Accepted);
        Assert.True(handler.IsMultipart);

        // The ordinary fields are all still there.
        Assert.Equal("learner@example.org", handler.Fields["to"]);
        Assert.Equal("<p>See you there.</p>", handler.Fields["html"]);
        Assert.Equal("Post Office", handler.Fields["o:tag"]);
        Assert.Equal(DeliveryId.ToString(), handler.Fields["v:clip-delivery-id"]);

        var attached = Assert.Single(handler.Files, x => x.Part == "attachment");
        Assert.Equal("Agenda (final).pdf", attached.FileName);
        Assert.Equal("application/pdf", attached.ContentType);
        Assert.Equal([1, 2, 3, 4], attached.Bytes);

        // The html says cid:logo, and Mailgun matches that to the part's file name.
        var inline = Assert.Single(handler.Files, x => x.Part == "inline");
        Assert.Equal("logo", inline.FileName);
        Assert.Equal("image/png", inline.ContentType);
        Assert.Equal([9, 8, 7], inline.Bytes);
    }

    [Fact]
    public async Task A_message_without_files_is_not_multipart()
    {
        var handler = Accepting();

        await new MailgunCourier(new HttpClient(handler), Domains).SendAsync(Message());

        Assert.False(handler.IsMultipart);
    }

    [Fact]
    public async Task A_file_gone_from_disk_refuses_the_message_and_nothing_is_posted()
    {
        var handler = Accepting();
        var courier = new MailgunCourier(new HttpClient(handler), Domains);

        var result = await courier.SendAsync(Message() with
        {
            Attachments =
            [
                new()
                {
                    Name = "Agenda.pdf",
                    ContentType = "application/pdf",
                    Path = Path.Combine(Path.GetTempPath(), "clip-no-such-file-" + Guid.NewGuid().ToString("N"))
                }
            ]
        });

        Assert.False(result.Accepted);
        Assert.False(result.Retryable);
        Assert.Contains("Agenda.pdf", result.Error);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task A_caller_cannot_overwrite_the_delivery_variable()
    {
        var handler = Accepting();
        var courier = new MailgunCourier(new HttpClient(handler), Domains);

        await courier.SendAsync(Message() with
        {
            Variables = new Dictionary<string, string> { ["clip-delivery-id"] = "forged" }
        });

        Assert.Equal(DeliveryId.ToString(), handler.Fields["v:clip-delivery-id"]);
    }

    [Fact]
    public async Task A_rejection_keeps_mailguns_explanation_and_is_not_retried()
    {
        var handler = new RecordingHandler(HttpStatusCode.BadRequest, """{"message":"to parameter is not a valid address"}""");
        var courier = new MailgunCourier(new HttpClient(handler), Domains);

        var result = await courier.SendAsync(Message());

        Assert.False(result.Accepted);
        Assert.False(result.Retryable);
        Assert.Null(result.MessageId);
        Assert.Contains("400", result.Error);
        Assert.Contains("not a valid address", result.Error);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task A_busy_or_broken_mailgun_is_worth_trying_again(HttpStatusCode status)
    {
        var handler = new RecordingHandler(status, "try later");
        var courier = new MailgunCourier(new HttpClient(handler), Domains);

        var result = await courier.SendAsync(Message());

        Assert.False(result.Accepted);
        Assert.True(result.Retryable);
        Assert.Contains(((int)status).ToString(), result.Error);
    }

    [Fact]
    public async Task Too_many_requests_is_about_the_domain_and_says_how_long_to_wait()
    {
        var handler = new RecordingHandler(HttpStatusCode.TooManyRequests, "rate limit exceeded")
        {
            RetryAfterSeconds = 120
        };

        var result = await new MailgunCourier(new HttpClient(handler), Domains).SendAsync(Message());

        Assert.False(result.Accepted);
        Assert.True(result.Retryable);
        Assert.True(result.Throttled);
        Assert.Equal(TimeSpan.FromSeconds(120), result.RetryAfter);
        Assert.Contains("rate limit exceeded", result.Error);

        // Without the header the caller decides how long; a server fault is not a throttle.
        var silent = await new MailgunCourier(
            new HttpClient(new RecordingHandler(HttpStatusCode.TooManyRequests, "slow down")), Domains)
            .SendAsync(Message());
        Assert.True(silent.Throttled);
        Assert.Null(silent.RetryAfter);

        var broken = await new MailgunCourier(
            new HttpClient(new RecordingHandler(HttpStatusCode.InternalServerError, "oops")), Domains)
            .SendAsync(Message());
        Assert.True(broken.Retryable);
        Assert.False(broken.Throttled);
    }

    [Fact]
    public async Task A_network_failure_is_worth_trying_again()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK, "{}")
        {
            Throws = new HttpRequestException("No such host is known.")
        };
        var courier = new MailgunCourier(new HttpClient(handler), Domains);

        var result = await courier.SendAsync(Message());

        Assert.False(result.Accepted);
        Assert.True(result.Retryable);
        Assert.Contains("No such host", result.Error);
    }

    [Fact]
    public async Task A_timeout_is_worth_trying_again()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK, "{}") { Throws = new TaskCanceledException() };
        var courier = new MailgunCourier(new HttpClient(handler), Domains);

        var result = await courier.SendAsync(Message());

        Assert.False(result.Accepted);
        Assert.True(result.Retryable);
    }

    [Theory]
    [InlineData(null, "a@b.org", "a@b.org")]
    [InlineData("  ", "a@b.org", "a@b.org")]
    [InlineData("Globex Mail", "a@b.org", "\"Globex Mail\" <a@b.org>")]
    [InlineData("Smith, Jo <admin>", "a@b.org", "\"Smith, Jo <admin>\" <a@b.org>")]
    [InlineData("The \"Best\" School", "a@b.org", "\"The \\\"Best\\\" School\" <a@b.org>")]
    public void A_display_name_is_quoted_in_the_from_header(string? name, string address, string expected)
    {
        Assert.Equal(expected, CourierMessage.FormatFrom(name, address));
    }
}
