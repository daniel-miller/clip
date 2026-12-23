using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Clip.Api.Operators;

/// <summary>
/// The signed value an operator's browser carries between requests.
/// </summary>
/// <remarks>
/// <para>
/// It holds an email address, the company whose identity provider vouched for it, and an
/// expiry, with a signature over all three made with this environment's own secret. Nothing is
/// stored on the server: the signature is what makes the value believable, and the expiry is
/// what ends it.
/// </para>
/// <para>
/// Whether the person is an operator is not in the cookie. It is read from the configured list
/// on every request, so removing someone ends their access at once and not when their session
/// runs out.
/// </para>
/// </remarks>
public static class OperatorSession
{
    public const string CookieName = "clip_operator";

    /// <param name="company">
    /// The handle of the company signed in with. Empty for the workstation's own sign-in.
    /// </param>
    /// <param name="email">The address the identity provider reported.</param>
    /// <param name="expiresAt">When the session stops being believed.</param>
    /// <param name="secret">This environment's signing key.</param>
    public static string Create(string company, string email, DateTimeOffset expiresAt, string secret)
    {
        var payload =
            $"{expiresAt.ToUnixTimeSeconds()}|{company.Trim().ToLowerInvariant()}|{email.Trim()}";
        var body = Base64Url.EncodeToString(Encoding.UTF8.GetBytes(payload));

        return $"{body}.{Base64Url.EncodeToString(Sign(body, secret))}";
    }

    /// <summary>
    /// Who a session stands for, when it is correctly signed and has not expired, or null.
    /// </summary>
    public static SignedIn? Read(string? token, DateTimeOffset now, string secret)
    {
        if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(secret))
            return null;

        var dot = token.IndexOf('.');
        if (dot <= 0 || dot == token.Length - 1)
            return null;

        var body = token[..dot];

        byte[] offered;
        string payload;

        try
        {
            offered = Base64Url.DecodeFromChars(token[(dot + 1)..]);

            // The signature is checked before anything is read out of the value it covers.
            if (!CryptographicOperations.FixedTimeEquals(Sign(body, secret), offered))
                return null;

            payload = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(body));
        }
        catch (FormatException)
        {
            return null;
        }

        // A session made before companies were in it has two parts and is not believed: it
        // does not say who vouched for the address.
        var parts = payload.Split('|', 3);
        if (parts.Length != 3 || !long.TryParse(parts[0], out var seconds))
            return null;

        if (DateTimeOffset.FromUnixTimeSeconds(seconds) <= now)
            return null;

        return parts[2].Length == 0
            ? null
            : new SignedIn(parts[1], parts[2], DateTimeOffset.FromUnixTimeSeconds(seconds));
    }

    private static byte[] Sign(string body, string secret) =>
        HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body));
}

/// <summary>Who a session stands for.</summary>
/// <param name="Company">The company signed in with. Empty for the workstation's own sign-in.</param>
/// <param name="Email">The address its identity provider reported.</param>
/// <param name="ExpiresAt">When the session stops being believed.</param>
public sealed record SignedIn(string Company, string Email, DateTimeOffset ExpiresAt);
