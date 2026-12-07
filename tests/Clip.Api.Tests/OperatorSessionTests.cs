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
        var settings = new OperatorSettings
        {
            Allowed = ["Ana@Example.org"],
            Broker =
            {
                BaseUrl = "https://idp.example.org", Company = "Acme", Audience = "clip-live",
                ClientSecret = "x", ReturnUrl = "https://clip.example.org/api/auth/ticket"
            }
        };

        Assert.True(settings.Resolve("ACME", "ana@example.ORG ").IsOperator);
        Assert.False(settings.Resolve("acme", "ben@example.org").IsAllowed);
        Assert.False(settings.Resolve("acme", null).IsAllowed);
    }

    [Fact]
    public void An_address_is_believed_only_from_the_company_it_is_listed_under()
    {
        var settings = TwoCompanies();

        Assert.True(settings.Resolve("acme", "ana@example.org").IsOperator);
        Assert.Equal(Role.None, settings.Resolve("globex", "ana@example.org").Role);
        Assert.Equal(Role.None, settings.Resolve("nowhere", "ana@example.org").Role);

        // No company at all is the workstation's own sign-in, and there is none here.
        Assert.Equal(Role.None, settings.Resolve("", "ana@example.org").Role);
    }

    [Fact]
    public void A_manager_sees_the_clients_named_beside_their_address()
    {
        var settings = TwoCompanies();

        var ben = settings.Resolve("globex", "Ben@example.org");
        Assert.Equal(Role.Manager, ben.Role);
        Assert.Equal(["mailer"], ben.Clients);

        var cho = settings.Resolve("globex", "cho@example.org");
        Assert.Equal(["learning", "mailer"], cho.Clients);

        // On both lists, the wider one wins.
        settings.Companies["globex"].Operators.Add("ben@example.org");
        Assert.True(settings.Resolve("globex", "ben@example.org").IsOperator);
    }

    [Fact]
    public void A_listed_company_returns_to_a_path_that_names_it()
    {
        var globex = TwoCompanies().FindCompany("GLOBEX")!;

        Assert.Equal("Globex Mail", globex.Name);
        Assert.Equal("https://clip.example.org/api/auth/ticket/globex", globex.ReturnUrl);
        Assert.Equal(
            "https://sso.example.org/saml/globex/login?return="
            + Uri.EscapeDataString("https://clip.example.org/api/auth/ticket/globex"),
            globex.SignInUrl());
    }

    [Fact]
    public void A_page_offers_only_the_companies_whose_people_come_back_to_its_host()
    {
        var settings = TwoCompanies();
        settings.Companies["globex"].Broker.ReturnUrl = "https://clip.example.com/api/auth/ticket";

        Assert.Equal(["acme"], settings.CompaniesFor("clip.example.org").Select(x => x.Handle));
        Assert.Equal(["globex"], settings.CompaniesFor("CLIP.example.com").Select(x => x.Handle));

        // A host no company returns to, such as a workstation's, is offered every company.
        Assert.Equal(["acme", "globex"], settings.CompaniesFor("localhost").Select(x => x.Handle));
        Assert.Equal(["acme", "globex"], settings.CompaniesFor(null).Select(x => x.Handle));
    }

    [Fact]
    public void A_dev_operator_can_be_made_a_manager()
    {
        var settings = new OperatorSettings { DevOperator = "dev@localhost", DevManagerOf = ["Mailer"] };

        var access = settings.Resolve("", "dev@localhost");
        Assert.Equal(Role.Manager, access.Role);
        Assert.Equal(["mailer"], access.Clients);

        settings.DevManagerOf.Clear();
        Assert.True(settings.Resolve("", "dev@localhost").IsOperator);
        Assert.False(settings.Resolve("acme", "dev@localhost").IsAllowed);
    }

    [Fact]
    public void The_settings_file_the_server_script_writes_is_read_as_two_companies()
    {
        const string json = """
            {
              "Clip": {
                "Operators": {
                  "Allowed": [],
                  "SessionSecret": "0123456789012345678901234567890123456789",
                  "Broker": { "BaseUrl": "", "Company": "", "Audience": "", "ClientSecret": "", "ReturnUrl": "" },
                  "Companies": {
                    "acme": {
                      "Name": "Acme",
                      "Operators": [ "ana@acme.example" ],
                      "Managers": {},
                      "Broker": {
                        "BaseUrl": "https://idp.example.org", "Audience": "clip-test",
                        "ClientSecret": "one", "ReturnUrl": "https://clip.example.org/api/auth/ticket"
                      }
                    },
                    "globex": {
                      "Name": "Globex Mail",
                      "Operators": [],
                      "Managers": { "mailer": [ "ben@globex.example", "cho@globex.example" ] },
                      "Broker": {
                        "BaseUrl": "https://sso.example.org", "Audience": "clip-test",
                        "ClientSecret": "two", "ReturnUrl": "https://clip.example.org/api/auth/ticket"
                      }
                    }
                  }
                }
              }
            }
            """;

        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json));
        var settings = new ConfigurationBuilder().AddJsonStream(stream).Build()
            .GetSection("Clip:Operators").Get<OperatorSettings>()!;

        Assert.Empty(settings.Problems("test"));
        Assert.Equal(["acme", "globex"], settings.AllCompanies().Select(x => x.Handle));
        Assert.True(settings.Resolve("acme", "ana@acme.example").IsOperator);
        Assert.Equal(["mailer"], settings.Resolve("Globex", "BEN@globex.example").Clients);
        Assert.False(settings.Resolve("acme", "ben@globex.example").IsAllowed);
        Assert.Equal(
            "https://clip.example.org/api/auth/ticket/globex", settings.FindCompany("globex")!.ReturnUrl);
    }

    internal static OperatorSettings TwoCompanies() => new()
    {
        SessionSecret = Secret,
        HomeUrl = "/home",
        Companies =
        {
            ["acme"] = new CompanySettings
            {
                Broker =
                {
                    BaseUrl = "https://idp.example.org", Audience = "clip-test",
                    ClientSecret = "acme-secret", ReturnUrl = "https://clip.example.org/api/auth/ticket"
                },
                Operators = ["ana@example.org"]
            },
            ["globex"] = new CompanySettings
            {
                Name = "Globex Mail",
                Broker =
                {
                    BaseUrl = "https://sso.example.org", Audience = "clip-test",
                    ClientSecret = "globex-secret", ReturnUrl = "https://clip.example.org/api/auth/ticket/"
                },
                Managers =
                {
                    ["mailer"] = ["ben@example.org", "cho@example.org"],
                    ["learning"] = ["cho@example.org"]
                }
            }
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
                BaseUrl = "https://idp.example.org/", Company = "acme", Audience = "clip-live",
                ClientSecret = "x", ReturnUrl = "https://clip.example.org/api/auth/ticket"
            }
        };

        Assert.Equal(
            "https://idp.example.org/saml/acme/login?return=https%3A%2F%2Fclip.example.org%2Fapi%2Fauth%2Fticket",
            Assert.Single(settings.AllCompanies()).SignInUrl());
    }
}
