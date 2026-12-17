using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Clip.Api.Dispatches;
using Clip.Api.Mail;

namespace Clip.Api.Tests;

/// <summary>Builds what Mailgun posts, signed the way Mailgun signs it.</summary>
internal static class MailgunWebhook
{
    public const string Key = "test-webhook-signing-key";

    public static string Sign(string timestamp, string token, string key = Key) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(timestamp + token)));

    public static string Body(
        string type,
        DateTimeOffset signedAt,
        Guid? deliveryId = null,
        string? recipient = "person1@example.org",
        string? severity = null,
        string? messageId = null,
        string? token = null,
        string key = Key,
        object? deliveryStatus = null,
        string? reason = null,
        string? account = null,
        string? domain = null,
        string? queue = null,
        string? credential = null)
    {
        token ??= Guid.NewGuid().ToString("N");
        var timestamp = signedAt.ToUnixTimeSeconds().ToString();

        var data = new Dictionary<string, object?>
        {
            ["event"] = type,
            ["timestamp"] = signedAt.ToUnixTimeMilliseconds() / 1000.0,
            ["recipient"] = recipient,
            ["user-variables"] = deliveryId is null
                ? new Dictionary<string, string>()
                : new Dictionary<string, string> { ["clip-delivery-id"] = deliveryId.Value.ToString() }
        };

        if (queue is not null)
            ((Dictionary<string, string>)data["user-variables"]!)["queue-name"] = queue;
        if (credential is not null) data["api-key-id"] = credential;
        if (account is not null) data["account"] = new { id = account };
        if (domain is not null) data["domain"] = new { name = domain };
        if (severity is not null) data["severity"] = severity;
        if (reason is not null) data["reason"] = reason;
        if (deliveryStatus is not null) data["delivery-status"] = deliveryStatus;
        if (messageId is not null)
            data["message"] = new { headers = new Dictionary<string, string> { ["message-id"] = messageId } };

        return JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["signature"] = new { timestamp, token, signature = Sign(timestamp, token, key) },
            ["event-data"] = data
        });
    }
}

/// <summary>
/// Reading and verifying a Mailgun event, with no server and no database.
/// </summary>
public sealed class CourierEventTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 23, 16, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_signed_event_is_read()
    {
        var deliveryId = Guid.NewGuid();
        var body = MailgunWebhook.Body(
            "failed", Now, deliveryId, severity: "permanent", messageId: "abc@mg.example.org",
            token: "token-1", reason: "bounce",
            deliveryStatus: new { code = 550, message = "5.1.1 No such user" },
            account: "acct-1", domain: "MG.Example.org", queue: "prod-a1", credential: "postmaster@mg.example.org");

        var refusal = CourierEvents.Read(body, MailgunWebhook.Key, Now, out var read);

        Assert.Equal(EventRefusal.None, refusal);
        Assert.NotNull(read);
        Assert.Equal("failed", read.Type);
        Assert.Equal("permanent", read.Severity);
        Assert.Equal("abc@mg.example.org", read.CourierMessageId);
        Assert.Equal("person1@example.org", read.Recipient);
        Assert.Equal("5.1.1 No such user", read.Reason);
        Assert.Equal("550", read.Code);
        Assert.Equal("token-1", read.Token);
        Assert.Equal(deliveryId, read.DeliveryId);
        Assert.Equal("acct-1", read.Account);
        Assert.Equal("mg.example.org", read.Domain);
        Assert.Equal("postmaster@mg.example.org", read.Credential);
        using (var variables = JsonDocument.Parse(read.Variables!))
            Assert.Equal("prod-a1", variables.RootElement.GetProperty("queue-name").GetString());
        Assert.Equal(Now, read.OccurredAt);
        Assert.Equal(body, read.Payload);
        Assert.Equal("550 5.1.1 No such user", CourierEvents.Error(read));
    }

    [Fact]
    public void An_event_that_names_no_account_or_domain_is_read_without_them()
    {
        Assert.Equal(EventRefusal.None, CourierEvents.Read(
            MailgunWebhook.Body("delivered", Now), MailgunWebhook.Key, Now, out var read));

        Assert.Null(read!.Account);
        Assert.Null(read.Domain);
        Assert.Null(read.Credential);
    }

    [Fact]
    public void An_event_signed_with_another_key_is_unsigned()
    {
        var body = MailgunWebhook.Body("delivered", Now, key: "somebody-elses-key");

        Assert.Equal(EventRefusal.Unsigned, CourierEvents.Read(body, MailgunWebhook.Key, Now, out var read));
        Assert.Null(read);
    }

    [Fact]
    public void No_signing_key_means_nothing_is_signed()
    {
        var body = MailgunWebhook.Body("delivered", Now, key: "");

        Assert.Equal(EventRefusal.Unsigned, CourierEvents.Read(body, "", Now, out _));
    }

    [Theory]
    [InlineData("not hex at all")]
    [InlineData("abc")]
    [InlineData("")]
    public void A_signature_that_is_not_a_signature_fails_without_throwing(string signature)
    {
        Assert.False(CourierEvents.Signed("1700000000", "token", signature, MailgunWebhook.Key));
    }

    [Theory]
    [InlineData(-16)]
    [InlineData(16)]
    public void A_signed_event_outside_the_window_is_stale(int minutes)
    {
        var body = MailgunWebhook.Body("delivered", Now.AddMinutes(minutes));

        Assert.Equal(EventRefusal.Stale, CourierEvents.Read(body, MailgunWebhook.Key, Now, out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"signature":{"timestamp":"1","token":"t","signature":"00"}}""")]
    [InlineData("""{"event-data":{"event":"delivered"}}""")]
    [InlineData("""{"signature":"x","event-data":{}}""")]
    public void Anything_without_the_shape_of_a_webhook_is_unreadable(string body)
    {
        Assert.Equal(EventRefusal.Unreadable, CourierEvents.Read(body, MailgunWebhook.Key, Now, out _));
    }

    [Theory]
    [InlineData("delivered", null, DeliveryStatus.Delivered)]
    [InlineData("failed", "permanent", DeliveryStatus.Failed)]
    [InlineData("failed", "temporary", null)]
    [InlineData("rejected", null, DeliveryStatus.Rejected)]
    [InlineData("accepted", null, null)]
    [InlineData("opened", null, null)]
    [InlineData("clicked", null, null)]
    [InlineData("unsubscribed", null, null)]
    [InlineData("complained", null, null)]
    public void Only_the_couriers_final_word_settles_a_delivery(string type, string? severity, string? expected)
    {
        var body = MailgunWebhook.Body(type, Now, severity: severity);
        CourierEvents.Read(body, MailgunWebhook.Key, Now, out var read);

        Assert.Equal(expected, CourierEvents.Settles(read!));
    }

    [Theory]
    [InlineData("<abc@mg.example.org>", "abc@mg.example.org")]
    [InlineData(" abc@mg.example.org ", "abc@mg.example.org")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void A_message_id_is_compared_without_its_angle_brackets(string? given, string? expected)
    {
        Assert.Equal(expected, CourierEvents.Bare(given));
    }
}
