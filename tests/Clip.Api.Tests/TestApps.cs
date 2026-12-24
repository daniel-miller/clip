using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;

using Clip.Api.Apps;

namespace Clip.Api.Tests;

/// <summary>
/// Fixed ids for readable names. A test calls a mailout "stored" and its recipients 1, 2 and
/// 3, and sends the same ids every time it uses the same names, as an app that retries does.
/// </summary>
/// <remarks>
/// A delivery id is unique across every mailout, so each recipient's id includes the name of
/// its mailout. Two mailouts can both have a recipient 1 without sharing an id.
/// </remarks>
internal static class TestIds
{
    public static Guid Mailout(string name) => From($"mailout/{name}");

    public static Guid Delivery(string mailout, int recipient) =>
        Delivery(Mailout(mailout), recipient);

    public static Guid Delivery(Guid mailout, int recipient) =>
        From($"delivery/{mailout}/{recipient}");

    private static Guid From(string text) => new(MD5.HashData(Encoding.UTF8.GetBytes(text)));
}

/// <summary>
/// The key table, in memory. Counts what the handler asked of it.
/// </summary>
internal sealed class FakeAppKeyStore : IAppKeyStore
{
    private readonly AppKeyRecord[] _records;

    public FakeAppKeyStore(params AppKeyRecord[] records) => _records = records;

    public int Lookups { get; private set; }

    public int Touches { get; private set; }

    public Task<AppKeyRecord?> FindAsync(string prefix, CancellationToken ct = default)
    {
        Lookups++;
        return Task.FromResult(_records.FirstOrDefault(record => record.Prefix == prefix));
    }

    public Task TouchAsync(Guid keyId, CancellationToken ct = default)
    {
        Touches++;
        return Task.CompletedTask;
    }
}

/// <summary>
/// One app every HTTP test can sign in as: Mailer, with two sending domains.
/// </summary>
internal static class TestApps
{
    public const string Prefix = "0a1b2c3d4e5f";

    public static readonly string Secret = new('a', 64);

    public static readonly string Key = $"clip_local_{Prefix}_{Secret}";

    public static AppKeyRecord Mailer() => new()
    {
        KeyId = Guid.NewGuid(),
        Prefix = Prefix,
        Hash = AppKey.Hash(Secret),
        AppId = Guid.NewGuid(),
        AppHandle = "mailer",
        AppName = "Globex Mail",
        AppIsEnabled = true,
        Domains = ["globexmail.example", "mg.globex.example"],
    };

    public static AuthenticationHeaderValue Bearer(string? key = null) => new("Bearer", key ?? Key);
}
