using Clip.Api.Operators;

using Microsoft.Extensions.Configuration;

namespace Clip.Api.Tests;

/// <summary>
/// The session cookie's value and the operator settings, with no server.
/// </summary>
public sealed class OperatorSessionTests
{
    private const string Secret = "a-session-secret-of-at-least-32-characters";

    private static readonly DateTimeOffset Now = new(2026, 11, 23, 16, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_session_reads_back_as_the_address_company_and_expiry_it_was_made_for()
    {
        var token = OperatorSession.Create("Acme", "Ana@Example.org", Now.AddHours(12), Secret);

        Assert.Equal(
            new SignedIn("acme", "Ana@Example.org", Now.AddHours(12)), OperatorSession.Read(token, Now, Secret));
    }

    [Fact]
    public void A_session_from_before_companies_were_in_it_is_nobody()
    {
        // The same signature and expiry as a real one, with no company between them.
        var real = OperatorSession.Create("acme", "ana@example.org", Now.AddHours(12), Secret);
        var old = OperatorSession.Create("ana@example.org", "", Now.AddHours(12), Secret);

        Assert.NotNull(OperatorSession.Read(real, Now, Secret));
        Assert.Null(OperatorSession.Read(old, Now, Secret));
    }

    [Fact]
    public void A_session_ends_at_its_expiry()
    {
        var token = OperatorSession.Create("acme", "ana@example.org", Now.AddHours(12), Secret);

        Assert.NotNull(OperatorSession.Read(token, Now.AddHours(12).AddSeconds(-1), Secret));
        Assert.Null(OperatorSession.Read(token, Now.AddHours(12), Secret));
    }

    [Fact]
    public void A_session_signed_with_another_secret_is_nobody()
    {
        var token = OperatorSession.Create(
            "acme", "ana@example.org", Now.AddHours(12), "another-environments-secret-of-32-chars");

        Assert.Null(OperatorSession.Read(token, Now, Secret));
    }

    [Fact]
    public void A_session_whose_address_was_changed_is_nobody()
    {
        var token = OperatorSession.Create("acme", "ana@example.org", Now.AddHours(12), Secret);
        var forged = OperatorSession.Create(
            "acme", "root@example.org", Now.AddHours(12), "a-guess-at-the-secret-of-32-chars!!");

        // Somebody else's body with the real signature.
        var spliced = forged[..forged.IndexOf('.')] + token[token.IndexOf('.')..];

        Assert.Null(OperatorSession.Read(spliced, Now, Secret));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("no-dot")]
    [InlineData(".")]
    [InlineData("abc.")]
    [InlineData("not base64!.not base64!")]
    public void Anything_that_is_not_a_session_is_nobody(string? token)
    {
        Assert.Null(OperatorSession.Read(token, Now, Secret));
    }

    [Fact]
    public void An_operator_is_matched_without_regard_to_case()
    {
        var settings = OneCompany();
        settings.Allowed = [" Ana@Example.org"];

        Assert.True(settings.IsOperator("ACME", "ana@example.ORG "));
        Assert.False(settings.IsOperator("acme", "ben@example.org"));
        Assert.False(settings.IsOperator("acme", null));
    }

    [Fact]
    public void An_address_is_believed_only_from_the_company_configured()
    {
        var settings = OneCompany();

        Assert.True(settings.IsOperator("acme", "ana@example.org"));
        Assert.False(settings.IsOperator("globex", "ana@example.org"));

        // No company at all is the workstation's own sign-in, and there is none here.
        Assert.False(settings.IsOperator("", "ana@example.org"));

        // Without its broker a company signs nobody in, so nothing it said earlier counts.
        settings.Broker = new BrokerSettings();
        Assert.False(settings.IsOperator("acme", "ana@example.org"));
        Assert.False(settings.IsOperator("", "ana@example.org"));
    }

    [Fact]
    public void A_dev_operator_is_one_only_by_the_workstations_own_sign_in()
    {
        var settings = OneCompany();
        settings.DevOperator = "dev@localhost";

        Assert.True(settings.IsOperator("", "dev@localhost"));
        Assert.False(settings.IsOperator("", "ana@example.org"));
        Assert.False(settings.IsOperator("acme", "dev@localhost"));
    }

    [Fact]
    public void The_list_is_read_from_the_settings_file()
    {
        const string json = """
            {
              "Clip": {
                "Operators": {
                  "Allowed": [ "ana@acme.example", "ben@acme.example" ],
                  "SessionSecret": "0123456789012345678901234567890123456789",
                  "Broker": {
                    "BaseUrl": "https://idp.example.org", "Company": "acme", "Audience": "clip-test",
                    "ClientSecret": "one", "ReturnUrl": "https://clip.example.org/api/auth/ticket"
                  }
                }
              }
            }
            """;

        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json));
        var settings = new ConfigurationBuilder().AddJsonStream(stream).Build()
            .GetSection("Clip:Operators").Get<OperatorSettings>()!;

        Assert.Empty(settings.Problems("test"));
        Assert.True(settings.CanSignIn);
        Assert.True(settings.IsOperator("acme", "ana@acme.example"));
        Assert.True(settings.IsOperator("acme", "BEN@acme.example"));
        Assert.False(settings.IsOperator("acme", "cho@acme.example"));
    }

    /// <summary>One company, acme, with Ana and Ben on its list of operators.</summary>
    internal static OperatorSettings OneCompany() => new()
    {
        Allowed = ["ana@example.org", "ben@example.org"],
        SessionSecret = Secret,
        HomeUrl = "/home",
        Broker =
        {
            BaseUrl = "https://idp.example.org", Company = "acme", Audience = "clip-test",
            ClientSecret = "acme-secret", ReturnUrl = "https://clip.example.org/api/auth/ticket"
        }
    };

    [Fact]
    public void Empty_settings_have_no_problems_and_nobody_can_sign_in()
    {
        var settings = new OperatorSettings();

        Assert.Empty(settings.Problems("Live"));
        Assert.False(settings.CanSignIn);
    }

    [Fact]
    public void A_dev_operator_is_refused_outside_the_local_environment()
    {
        var settings = new OperatorSettings { DevOperator = "ana@example.org", SessionSecret = Secret };

        Assert.Empty(settings.Problems("Local"));
        Assert.Contains("only allowed in the Local environment", Assert.Single(settings.Problems("Test")));
    }

    [Fact]
    public void A_broker_set_in_part_is_a_problem()
    {
        var settings = new OperatorSettings
        {
            SessionSecret = Secret,
            Broker = { BaseUrl = "https://idp.example.org", Company = "acme" }
        };

        Assert.Contains("partly set", Assert.Single(settings.Problems("Live")));
    }

    [Fact]
    public void A_broker_needs_https_and_a_long_session_secret()
    {
        var settings = new OperatorSettings
        {
            SessionSecret = "short",
            Broker =
            {
                BaseUrl = "http://idp.example.org", Company = "acme", Audience = "clip-live",
                ClientSecret = "x", ReturnUrl = "/api/auth/ticket"
            }
        };

        var problems = settings.Problems("Live");

        Assert.Equal(3, problems.Count);
        Assert.Contains(problems, x => x.Contains("BaseUrl must be an absolute https URL"));
        Assert.Contains(problems, x => x.Contains("ReturnUrl must be an absolute https URL"));
        Assert.Contains(problems, x => x.Contains("SessionSecret must be at least 32 characters"));
    }

    [Fact]
    public void The_sign_in_address_names_the_company_and_where_to_come_back_to()
    {
        var settings = new OperatorSettings
        {
            Broker =
            {
                BaseUrl = "https://idp.example.org/", Company = "Acme", Audience = "clip-live",
                ClientSecret = "x", ReturnUrl = "https://clip.example.org/api/auth/ticket"
            }
        };

        Assert.Equal(
            "https://idp.example.org/saml/acme/login?return=https%3A%2F%2Fclip.example.org%2Fapi%2Fauth%2Fticket",
            settings.Broker.SignInUrl());
    }
}
