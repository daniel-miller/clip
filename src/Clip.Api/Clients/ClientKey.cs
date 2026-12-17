using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Clip.Api.Clients;

/// <summary>
/// The format of a client key and the check that a presented secret matches a stored hash.
/// </summary>
/// <remarks>
/// A key is <c>clip_{environment}_{prefix}_{secret}</c>: the environment is a label for the
/// person holding the key, the prefix (12 hex characters) finds the row, and the secret (64 hex
/// characters, 32 random bytes) is the part that authenticates. Only the secret's SHA-256 is
/// stored. Keys are issued here, for the web app, and by Clip.Cli, which shares this format and
/// no code; <c>ClientKeyDatabaseTests</c> holds the two together.
/// </remarks>
public static partial class ClientKey
{
    [GeneratedRegex("^clip_[a-z0-9]+_(?<prefix>[0-9a-f]{12})_(?<secret>[0-9a-f]{64})$")]
    private static partial Regex Format();

    /// <summary>
    /// Splits a presented key into its prefix and secret. False when it is not shaped like a
    /// Clip key at all, which is refused without a database read.
    /// </summary>
    public static bool TryParse(string? presented, out string prefix, out string secret)
    {
        prefix = string.Empty;
        secret = string.Empty;

        if (string.IsNullOrEmpty(presented))
            return false;

        var match = Format().Match(presented);
        if (!match.Success)
            return false;

        prefix = match.Groups["prefix"].Value;
        secret = match.Groups["secret"].Value;
        return true;
    }

    public static byte[] Hash(string secret) => SHA256.HashData(Encoding.UTF8.GetBytes(secret));

    /// <summary>
    /// A new key for an environment. <see cref="NewKey.Value"/> is the only copy of the secret
    /// there will ever be: what is stored is the prefix and the hash.
    /// </summary>
    /// <param name="environment">
    /// The environment the key is for, written into it so a key pasted into the wrong place
    /// is visibly wrong. Reduced to lower-case letters and digits.
    /// </param>
    public static NewKey Issue(string environment)
    {
        var label = new string([.. (environment ?? string.Empty).ToLowerInvariant().Where(char.IsAsciiLetterOrDigit)]);
        if (label.Length == 0) label = "local";

        var prefix = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6));
        var secret = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

        return new NewKey($"clip_{label}_{prefix}_{secret}", prefix, Hash(secret));
    }

    /// <summary>
    /// Whether the secret hashes to the stored value, compared in constant time so the
    /// response time says nothing about how many leading bytes were right.
    /// </summary>
    public static bool Matches(string secret, byte[] storedHash) =>
        CryptographicOperations.FixedTimeEquals(Hash(secret), storedHash);
}

/// <summary>A key as it is made: the whole value once, and what is kept of it.</summary>
public sealed record NewKey(string Value, string Prefix, byte[] Hash);
