using Clip.Api.Dispatches;

namespace Clip.Api.Tests;

public sealed class DispatchValidatorTests
{
    /// <summary>
    /// A dispatch with nothing wrong with it: one body, two recipients. The name decides its
    /// id and its recipients' ids, so the same name always gives the same request.
    /// </summary>
    internal static DispatchRequest Valid(string name = "mailout-001") => new()
    {
        DispatchId = TestIds.Dispatch(name),
        Label = "November newsletter",
        Sender = new SenderRequest
        {
            Domain = "mg.globex.example",
            FromName = "Globex Mail",
            FromAddress = "noreply@mg.globex.example"
        },
        Tag = "Post Office",
        Variables = new Dictionary<string, string>
        {
            ["mailout-id"] = "mailout-001",
            ["queue-name"] = "mailgun-webhooks-dev-e03"
        },
        Subject = "November news",
        Html = "<p>Hello.</p>",
        Recipients =
        [
            new() { DeliveryId = TestIds.Delivery(name, 1), To = "ana@example.org", Name = "Ana" },
            new()
            {
                DeliveryId = TestIds.Delivery(name, 2), To = "ben@example.org", Cc = ["boss@example.org"]
            }
        ]
    };

    private static Dictionary<string, List<string>> ErrorsFor(Action<DispatchRequest> change)
    {
        var request = Valid();
        change(request);

        var (dispatch, errors) = DispatchValidator.Validate(request);

        Assert.Null(dispatch);
        return errors;
    }

    [Fact]
    public void A_valid_dispatch_is_tidied()
    {
        var request = Valid();
        request.Sender!.Domain = " MG.Globex.example ";
        request.Label = "   ";
        request.Html = "  <p>Hello.</p>\n";
        request.Recipients![0].To = " ana@example.org ";
        request.Recipients[1].Cc = ["boss@example.org", " ", ""];

        var (dispatch, errors) = DispatchValidator.Validate(request);

        Assert.Empty(errors);
        Assert.NotNull(dispatch);
        Assert.Equal(TestIds.Dispatch("mailout-001"), dispatch.DispatchId);
        Assert.Equal(TestIds.Delivery("mailout-001", 2), dispatch.Deliveries[1].DeliveryId);
        Assert.Equal("mg.globex.example", dispatch.Domain);
        Assert.Null(dispatch.Label);

        // A body is kept exactly as it was sent.
        Assert.Equal("  <p>Hello.</p>\n", dispatch.Html);

        Assert.Equal("ana@example.org", dispatch.Deliveries[0].Address);
        Assert.Equal(["boss@example.org"], dispatch.Deliveries[1].Cc);
        Assert.Empty(dispatch.Deliveries[0].Cc);
    }

    [Fact]
    public void Everything_wrong_is_reported_at_once()
    {
        var errors = ErrorsFor(request =>
        {
            request.DispatchId = null;
            request.Sender!.FromAddress = "not-an-address";
            request.Recipients![1].To = "ben at example.org";
        });

        Assert.Equal(["dispatchId", "recipients[1].to", "sender.fromAddress"], errors.Keys.Order());
    }

    [Fact]
    public void A_dispatch_and_each_recipient_need_an_id()
    {
        var errors = ErrorsFor(request =>
        {
            request.DispatchId = Guid.Empty;
            request.Recipients![0].DeliveryId = null;
            request.Recipients[1].DeliveryId = Guid.Empty;
        });

        Assert.Equal(
            ["dispatchId", "recipients[0].deliveryId", "recipients[1].deliveryId"],
            errors.Keys.Order());
    }

    [Fact]
    public void The_sender_must_be_on_the_sending_domain()
    {
        var errors = ErrorsFor(request => request.Sender!.FromAddress = "ceo@example.org");

        Assert.Contains("must be at mg.globex.example", Assert.Single(errors["sender.fromAddress"]));
    }

    [Fact]
    public void A_missing_sender_names_both_fields()
    {
        var errors = ErrorsFor(request => request.Sender = null);

        Assert.Contains("sender.domain", errors.Keys);
        Assert.Contains("sender.fromAddress", errors.Keys);
    }

    [Fact]
    public void A_dispatch_needs_a_recipient()
    {
        Assert.Contains("recipients", ErrorsFor(request => request.Recipients = []).Keys);
        Assert.Contains("recipients", ErrorsFor(request => request.Recipients = null).Keys);
    }

    [Fact]
    public void A_request_carries_at_most_500_recipients()
    {
        var errors = ErrorsFor(request => request.Recipients =
        [
            .. Enumerable.Range(0, 501).Select(i => new RecipientRequest
            {
                DeliveryId = TestIds.Delivery("mailout-001", i),
                To = $"person{i}@example.org"
            })
        ]);

        Assert.Contains("this one has 501", Assert.Single(errors["recipients"]));
    }

    [Fact]
    public void A_delivery_id_cannot_be_used_twice()
    {
        var errors = ErrorsFor(request =>
            request.Recipients![1].DeliveryId = request.Recipients[0].DeliveryId);

        Assert.Contains("used by an earlier recipient", Assert.Single(errors["recipients[1].deliveryId"]));
    }

    [Fact]
    public void A_bad_copy_address_is_named()
    {
        var errors = ErrorsFor(request => request.Recipients![1].Bcc = ["a@example.org, b@example.org"]);

        Assert.Contains("recipients[1].bcc", errors.Keys);
    }

    [Fact]
    public void A_recipient_with_no_wording_anywhere_is_refused()
    {
        var errors = ErrorsFor(request =>
        {
            request.Subject = null;
            request.Html = null;
            request.Recipients![0].Subject = "Just for Ana";
            request.Recipients[0].Text = "Hello Ana.";
        });

        // Ana carries her own; Ben has nothing to fall back on.
        Assert.Equal(["recipients[1].html", "recipients[1].subject"], errors.Keys.Order());
    }

    [Fact]
    public void A_recipient_may_carry_all_its_own_wording()
    {
        var request = Valid();
        request.Subject = null;
        request.Html = null;
        foreach (var recipient in request.Recipients!)
        {
            recipient.Subject = $"Hello {recipient.To}";
            recipient.Html = "<p>Yours alone.</p>";
        }

        var (dispatch, errors) = DispatchValidator.Validate(request);

        Assert.Empty(errors);
        Assert.Equal("Hello ben@example.org", dispatch!.Deliveries[1].Subject);
    }

    [Theory]
    [InlineData("has space")]
    [InlineData("")]
    [InlineData("clip-delivery-id")]
    [InlineData("Clip-Delivery-Id")]
    public void A_variable_name_must_be_plain_and_not_clips_own(string name)
    {
        var errors = ErrorsFor(request => request.Variables = new() { [name] = "x" });

        Assert.Contains("variables", errors.Keys);
    }

    [Fact]
    public void The_hash_ignores_the_order_things_were_sent_in()
    {
        var first = Valid();

        var second = Valid();
        second.Variables = new Dictionary<string, string>
        {
            ["queue-name"] = "mailgun-webhooks-dev-e03",
            ["mailout-id"] = "mailout-001"
        };
        second.Recipients!.Reverse();

        Assert.Equal(Hash(first), Hash(second));
    }

    [Fact]
    public void The_hash_changes_with_any_content()
    {
        var original = Hash(Valid());

        Assert.NotEqual(original, Hash(Changed(x => x.DispatchId = Guid.NewGuid())));
        Assert.NotEqual(original, Hash(Changed(x => x.Recipients![0].DeliveryId = Guid.NewGuid())));
        Assert.NotEqual(original, Hash(Changed(x => x.Html = "<p>Hello!</p>")));
        Assert.NotEqual(original, Hash(Changed(x => x.Recipients![1].To = "bea@example.org")));
        Assert.NotEqual(original, Hash(Changed(x => x.Recipients!.RemoveAt(1))));
        Assert.NotEqual(original, Hash(Changed(x => x.Variables!["mailout-id"] = "mailout-002")));
        Assert.NotEqual(original, Hash(Changed(x => x.Sender!.FromName = "Mailer")));
    }

    [Fact]
    public void A_send_time_is_kept_as_an_instant_whatever_offset_it_was_written_in()
    {
        var mountain = Valid();
        mountain.SendAt = "2026-12-01T09:00:00-07:00";

        var (dispatch, errors) = DispatchValidator.Validate(mountain);

        Assert.Empty(errors);
        Assert.Equal(new DateTime(2026, 12, 1, 16, 0, 0, DateTimeKind.Utc), dispatch!.SendAt);

        // The same moment written in UTC is the same dispatch; an hour later is not.
        var utc = Valid();
        utc.SendAt = "2026-12-01T16:00:00Z";
        var later = Valid();
        later.SendAt = "2026-12-01T17:00:00Z";

        Assert.Equal(Hash(mountain), Hash(utc));
        Assert.NotEqual(Hash(mountain), Hash(later));
        Assert.NotEqual(Hash(mountain), Hash(Valid()));
    }

    [Theory]
    [InlineData("2026-12-01T09:00:00")]
    [InlineData("2026-12-01")]
    [InlineData("soon")]
    [InlineData("2026-13-45T09:00:00Z")]
    public void A_send_time_without_an_offset_or_a_real_date_is_refused(string sendAt)
    {
        var errors = ErrorsFor(request => request.SendAt = sendAt);

        Assert.Contains("with an offset or Z", Assert.Single(errors["sendAt"]));
    }

    private static DispatchRequest Changed(Action<DispatchRequest> change)
    {
        var request = Valid();
        change(request);
        return request;
    }

    private static string Hash(DispatchRequest request)
    {
        var (dispatch, errors) = DispatchValidator.Validate(request);
        Assert.Empty(errors);
        return Convert.ToHexString(dispatch!.Hash());
    }
}
