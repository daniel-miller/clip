using Clip.Api.Internals;

namespace Clip.Api.Tests;

public sealed class ClipSettingsTests
{
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_missing_connection_string_is_named(string value)
    {
        var settings = new ClipSettings { Database = { ConnectionString = value } };

        var problem = Assert.Single(settings.Problems());
        Assert.Contains("Clip:Database:ConnectionString", problem);
    }

    [Fact]
    public void Complete_settings_have_no_problems()
    {
        var settings = new ClipSettings
        {
            Database = { ConnectionString = "Host=localhost;Database=clip" },
        };

        Assert.Empty(settings.Problems());
    }
}
