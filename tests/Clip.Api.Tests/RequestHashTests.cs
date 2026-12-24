using Clip.Api.Mailouts;

namespace Clip.Api.Tests;

/// <summary>
/// The hash a repeated request is recognized by. Clip stores it with every mailout, so a change to
/// how it is taken refuses the repeat of any request made before the change.
/// </summary>
public class RequestHashTests
{
    private static NewMailout Mailout(string? priority = null) => new()
    {
        MailoutId = Guid.Parse("0198d9a0-0000-7000-8000-000000000001"),
        Label = "Fire drill",
        Domain = "mg.example.org",
        FromName = "Example",
        FromAddress = "noreply@mg.example.org",
        Priority = priority,
        Variables = new SortedDictionary<string, string>(StringComparer.Ordinal) { ["site"] = "north" },
        Subject = "Drill at noon",
        Html = "<p>Leave by the east door.</p>",
        SendAt = new DateTime(2026, 12, 1, 16, 0, 0, DateTimeKind.Utc),
        Deliveries =
        [
            new NewDelivery
            {
                DeliveryId = Guid.Parse("0198d9a0-0000-7000-8000-000000000002"),
                Address = "tester@example.org",
                Cc = [],
                Bcc = []
            }
        ]
    };

    // Both values were taken by the version that still called a mailout a dispatch.
    [Theory]
    [InlineData(null, "b5ee56e61b7737a5a352f8ad0bffa2f809cad5269e83c3921291864366bf06df")]
    [InlineData("high", "403d83701d9f0ce22bacbe344335a82eb3ec0808fcbed80ae9458145af5a6dea")]
    public void It_is_the_one_stored_before_the_rename(string? priority, string stored) =>
        Assert.Equal(stored, Convert.ToHexStringLower(Mailout(priority).Hash()));
}
