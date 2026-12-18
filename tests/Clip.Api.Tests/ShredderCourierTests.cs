using System.Text.RegularExpressions;

using Clip.Api.Mail;

using Microsoft.Extensions.Logging.Abstractions;

namespace Clip.Api.Tests;

/// <summary>
/// A folder for one test, removed afterwards.
/// </summary>
internal sealed class TemporaryFolder : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(
        System.IO.Path.GetTempPath(), "clip-tests-" + Guid.NewGuid().ToString("N"));

    public string[] Files() => Directory.Exists(Path) ? Directory.GetFiles(Path, "*.html") : [];

    public void Dispose()
    {
        if (Directory.Exists(Path))
            Directory.Delete(Path, recursive: true);
    }
}

public sealed class ShredderCourierTests
{
    private static readonly Guid DeliveryId = Guid.Parse("44444444-4444-4444-4444-444444444444");

    private static CourierMessage Message() => new()
    {
        DeliveryId = DeliveryId,
        Domain = "mg.globex.example",
        From = "\"Globex Mail\" <noreply@mg.globex.example>",
        To = "learner@example.org",
        Cc = ["supervisor@example.org"],
        Subject = "Fees -- due <soon>",
        Html = "<p>See you there.</p>",
        Tag = "Post Office",
        Variables = new Dictionary<string, string> { ["mailout-id"] = "7f0c2a" }
    };

    private static ShredderCourier Courier(string? path, int keep = 500) =>
        new(new ShredderOptions { Path = path, Keep = keep }, NullLogger<ShredderCourier>.Instance);

    [Fact]
    public async Task It_accepts_the_message_and_says_it_does_not_send()
    {
        using var folder = new TemporaryFolder();
        var courier = Courier(folder.Path);

        var result = await courier.SendAsync(Message());

        Assert.False(courier.Sends);
        Assert.True(courier.Carries("any-domain.example"));
        Assert.True(result.Accepted);
        Assert.EndsWith("@shredder.invalid>", result.MessageId);
    }

    [Fact]
    public async Task The_message_is_written_as_one_file_named_by_two_identifiers()
    {
        using var folder = new TemporaryFolder();

        await Courier(folder.Path).SendAsync(Message());

        var file = Assert.Single(folder.Files());
        Assert.Matches(
            new Regex("^44444444444444444444444444444444-[0-9a-f]{32}\\.html$"), Path.GetFileName(file));

        var lines = File.ReadAllLines(file);

        // The first line is the header a listing reads. It is a single comment that nothing
        // in the message can close early.
        Assert.StartsWith(ShredderCourier.HeaderPrefix, lines[0]);
        Assert.EndsWith(" -->", lines[0]);
        Assert.Contains("\"to\":\"learner@example.org\"", lines[0]);
        Assert.Contains("\"domain\":\"mg.globex.example\"", lines[0]);
        Assert.DoesNotContain("--", lines[0][ShredderCourier.HeaderPrefix.Length..^4]);

        var document = string.Join('\n', lines);
        Assert.Contains("Subject:  Fees -- due &lt;soon&gt;", document);
        Assert.Contains("Cc:       supervisor@example.org", document);
        Assert.Contains("v:mailout-id = 7f0c2a", document);
        Assert.Contains("<p>See you there.</p>", document);
    }

    [Fact]
    public async Task A_listing_says_why_each_message_was_shredded()
    {
        using var folder = new TemporaryFolder();
        var settings = new CourierSettings { Shredder = { Path = folder.Path } };
        var mail = new ShreddedMail(settings);

        // Nobody else decided it, so it is the shredder being the courier in force.
        var result = await Courier(folder.Path).SendAsync(Message());
        Assert.Equal(new DeliveryReason(DeliveryReason.Shredder), result.Reason);
        Assert.Equal(DeliveryReason.Shredder, Assert.Single(mail.Recent(10)).Reason);

        await Courier(folder.Path).SendAsync(Message() with
        {
            Subject = "Passed on",
            ShreddedBecause = new DeliveryReason(DeliveryReason.NotAllowed, "Post Office")
        });

        var passedOn = Assert.Single(mail.Recent(10), x => x.Subject == "Passed on");
        Assert.Equal(DeliveryReason.NotAllowed, passedOn.Reason);
        Assert.Equal("Post Office", passedOn.ReasonDetail);
    }

    [Fact]
    public async Task A_file_from_before_reasons_were_kept_is_listed_without_one()
    {
        using var folder = new TemporaryFolder();
        await Courier(folder.Path).SendAsync(Message());

        var file = Assert.Single(folder.Files());
        File.WriteAllText(
            file,
            Regex.Replace(File.ReadAllText(file), ",\"reason\":.*?,\"reasonDetail\":null", string.Empty));

        var listed = Assert.Single(
            new ShreddedMail(new CourierSettings { Shredder = { Path = folder.Path } }).Recent(10));

        Assert.Equal("learner@example.org", listed.To);
        Assert.Null(listed.Reason);
    }

    [Fact]
    public async Task A_listing_says_which_of_the_senders_queues_each_message_came_from()
    {
        using var folder = new TemporaryFolder();
        await Courier(folder.Path).SendAsync(Message() with
        {
            Variables = new Dictionary<string, string>
            {
                ["mailout-id"] = "7f0c2a",
                ["queue-name"] = "dev-east-2"
            }
        });

        Assert.Contains("\"variables\":{", File.ReadAllLines(Assert.Single(folder.Files()))[0]);

        // Which variable names the queue is the deployment's to say, when the mail is listed.
        var settings = new CourierSettings { Shredder = { Path = folder.Path } };
        Assert.Null(Assert.Single(new ShreddedMail(settings).Recent(10)).Queue);

        settings.Mailgun.QueueVariable = "queue-name";
        Assert.Equal("dev-east-2", Assert.Single(new ShreddedMail(settings).Recent(10)).Queue);

        settings.Mailgun.QueueVariable = "mailout-id";
        Assert.Equal("7f0c2a", Assert.Single(new ShreddedMail(settings).Recent(10)).Queue);
    }

    [Fact]
    public async Task Text_stands_in_when_there_is_no_html()
    {
        using var folder = new TemporaryFolder();

        await Courier(folder.Path).SendAsync(Message() with { Html = null, Text = "Plain <words>" });

        Assert.Contains("<pre>Plain &lt;words&gt;</pre>", File.ReadAllText(Assert.Single(folder.Files())));
    }

    [Fact]
    public async Task An_inline_image_is_shown_and_an_attachment_is_listed()
    {
        using var folder = new TemporaryFolder();
        using var files = new TemporaryFolder();
        Directory.CreateDirectory(files.Path);
        var png = Path.Combine(files.Path, "logo");
        var pdf = Path.Combine(files.Path, "agenda");
        File.WriteAllBytes(png, [1, 2, 3]);
        File.WriteAllBytes(pdf, new byte[1500]);

        await Courier(folder.Path).SendAsync(Message() with
        {
            Html = "<p><img src=\"cid:logo\"> and again <img src=\"cid:logo\"> but not cid:other</p>",
            Attachments =
            [
                new() { Name = "logo.png", ContentType = "image/png", ContentId = "logo", Path = png },
                new() { Name = "Agenda <draft>.pdf", ContentType = "application/pdf", Path = pdf }
            ]
        });

        var document = File.ReadAllText(Assert.Single(folder.Files()));

        // Every reference to the image is replaced by the image, so a browser shows it.
        Assert.Equal(2, document.Split("src=\"data:image/png;base64,AQID\"").Length - 1);
        Assert.DoesNotContain("cid:logo\"", document);
        Assert.Contains("cid:other", document);

        Assert.Contains("Inline:   logo.png as cid:logo (3 bytes)", document);
        Assert.Contains("Attached: Agenda &lt;draft&gt;.pdf (1,500 bytes)", document);
    }

    [Fact]
    public async Task Without_a_path_nothing_is_written_and_the_message_is_still_accepted()
    {
        var result = await Courier(path: "").SendAsync(Message());

        Assert.True(result.Accepted);
    }

    [Fact]
    public async Task Only_the_newest_files_are_kept()
    {
        using var folder = new TemporaryFolder();
        var courier = Courier(folder.Path, keep: 3);

        for (var i = 0; i < 5; i++)
            await courier.SendAsync(Message());

        Assert.Equal(3, folder.Files().Length);
    }
}
