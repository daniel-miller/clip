using Clip.Api.Clients;

namespace Clip.Api.Tests;

public sealed class ClientKeyTests
{
    private const string Prefix = "0a1b2c3d4e5f";
    private static readonly string Secret = new('a', 64);

    [Fact]
    public void A_well_formed_key_splits_into_prefix_and_secret()
    {
        Assert.True(ClientKey.TryParse($"clip_live_{Prefix}_{Secret}", out var prefix, out var secret));
        Assert.Equal(Prefix, prefix);
        Assert.Equal(Secret, secret);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-key")]
    [InlineData("clip_live_0a1b2c3d4e5f")]                      // no secret
    [InlineData("clip_live_0a1b2c3d4e5f_abc")]                  // secret too short
    [InlineData("vsk_live_0a1b2c3d4e5f_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("clip_live_0A1B2C3D4E5F_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("clip_live_0a1b2c3d4e5f_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa ")]
    public void Anything_else_is_not_a_key(string? presented)
    {
        Assert.False(ClientKey.TryParse(presented, out _, out _));
    }

    [Fact]
    public void A_secret_matches_only_its_own_hash()
    {
        var hash = ClientKey.Hash(Secret);

        Assert.Equal(32, hash.Length);
        Assert.True(ClientKey.Matches(Secret, hash));
        Assert.False(ClientKey.Matches(new string('b', 64), hash));
    }
}

public sealed class ClientIdentityTests
{
    private static readonly ClientIdentity Mailer = new(
        Guid.NewGuid(), "mailer", "Globex Mail", "0a1b2c3d4e5f", ["mg.globex.example", "globexmail.example"]);

    [Theory]
    [InlineData("mg.globex.example", true)]
    [InlineData("MG.Globex.example", true)]
    [InlineData(" globexmail.example ", true)]
    [InlineData("acmemail.example", false)]
    [InlineData("globex.example", false)]      // the parent of an allowed domain is not allowed
    [InlineData("", false)]
    [InlineData(null, false)]
    public void A_client_may_use_only_the_domains_it_was_granted(string? domain, bool expected)
    {
        Assert.Equal(expected, Mailer.MayUse(domain));
    }

    [Fact]
    public void An_identity_survives_the_trip_through_claims()
    {
        var principal = new System.Security.Claims.ClaimsPrincipal(
            new System.Security.Claims.ClaimsIdentity(Mailer.ToClaims(), "test"));

        var restored = ClientIdentity.From(principal);

        Assert.NotNull(restored);
        Assert.Equal(Mailer.Id, restored.Id);
        Assert.Equal(Mailer.Handle, restored.Handle);
        Assert.Equal(Mailer.Name, restored.Name);
        Assert.Equal(Mailer.KeyPrefix, restored.KeyPrefix);
        Assert.Equal(Mailer.Domains, restored.Domains);
    }
}
