using System.Text.Json;

using Clip.Api.Mail;

namespace Clip.Api.Tests;

public sealed class CourierSettingsTests
{
    [Theory]
    [InlineData("")]
    [InlineData("shredder")]
    [InlineData(" Shredder ")]
    public void The_shredder_needs_nothing(string active)
    {
        var settings = new CourierSettings { Active = active };

        Assert.Empty(settings.Problems());
        Assert.Equal(Couriers.Shredder, settings.ConfiguredName());
    }

    [Theory]
    [InlineData("mailer", "")]
    [InlineData("", "password-reset")]
    [InlineData(" ", " ")]
    public void An_always_deliver_rule_needs_both_a_client_and_a_tag(string client, string tag)
    {
        var settings = new CourierSettings
        {
            AlwaysDeliver =
            [
                new AlwaysDeliverRule { Client = "mailer", Tag = "password-reset" },
                new AlwaysDeliverRule { Client = client, Tag = tag }
            ]
        };

        Assert.Equal(
            "Clip:Couriers:AlwaysDeliver:1 needs both a Client and a Tag.",
            Assert.Single(settings.Problems()));
    }

    [Fact]
    public void The_committed_settings_declare_every_courier_setting_for_octopus_to_fill()
    {
        // Octopus writes a server's settings only into keys this file declares, so a setting
        // missing from it cannot be set on a server at all.
        var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        var options = new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true
        };
        using var file = JsonDocument.Parse(File.ReadAllText(path), options);
        var couriers = file.RootElement.GetProperty("Clip").GetProperty("Couriers");

        foreach (var property in typeof(CourierSettings).GetProperties().Where(x => x.CanWrite))
            Assert.True(
                couriers.TryGetProperty(property.Name, out _),
                $"config/appsettings.json does not declare Clip:Couriers:{property.Name}.");
    }

    [Fact]
    public void A_misspelled_courier_is_a_problem_and_not_a_quiet_shredder()
    {
        var settings = new CourierSettings { Active = "mailgum" };

        var problem = Assert.Single(settings.Problems());
        Assert.Contains("mailgum", problem);
        Assert.Contains("shredder or mailgun", problem);
    }

    [Fact]
    public void Mailgun_with_no_domains_has_nothing_to_send_from()
    {
        var settings = new CourierSettings { Active = "mailgun" };

        Assert.Contains("Domains is empty", Assert.Single(settings.Problems()));
    }

    [Fact]
    public void Each_incomplete_domain_is_named_by_its_position()
    {
        var settings = new CourierSettings
        {
            Active = "mailgun",
            Mailgun =
            {
                Domains =
                [
                    new() { Domain = "mg.globex.example", ApiKey = "key-1" },
                    new() { Domain = "globexmail.example", ApiKey = "" },
                    new() { Domain = "", ApiKey = "key-3" }
                ]
            }
        };

        Assert.Equal(
            [
                "Clip:Couriers:Mailgun:Domains:1:ApiKey is not set.",
                "Clip:Couriers:Mailgun:Domains:2:Domain is not set."
            ],
            settings.Problems());
    }

    [Fact]
    public void A_domain_listed_twice_is_a_problem_even_under_the_shredder()
    {
        var settings = new CourierSettings
        {
            Mailgun =
            {
                Domains =
                [
                    new() { Domain = "mg.globex.example", ApiKey = "key-1" },
                    new() { Domain = "MG.Globex.example", ApiKey = "key-2" }
                ]
            }
        };

        Assert.Contains("more than once", Assert.Single(settings.Problems()));
    }

    [Fact]
    public void A_domain_takes_the_shared_base_url_unless_it_names_its_own()
    {
        var settings = new MailgunSettings
        {
            BaseUrl = "https://api.mailgun.net/v3",
            Domains =
            [
                new() { Domain = " mg.globex.example ", ApiKey = "key-1" },
                new() { Domain = "mail.acme.example", ApiKey = "key-2", BaseUrl = "https://api.eu.mailgun.net/v3" }
            ]
        };

        var options = settings.ToOptions();

        Assert.Equal("mg.globex.example", options[0].Domain);
        Assert.Equal("https://api.mailgun.net/v3", options[0].BaseUrl);
        Assert.Equal("https://api.eu.mailgun.net/v3", options[1].BaseUrl);
    }
}
