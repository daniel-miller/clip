using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;

using Clip.Api.Clients;

namespace Clip.Api.Tests;

/// <summary>
/// Fixed ids for readable names. A test calls a dispatch "stored" and its recipients 1, 2 and
/// 3, and sends the same ids every time it uses the same names, as a client that retries does.
/// </summary>
/// <remarks>
/// A delivery id is unique across every dispatch, so each recipient's id includes the name of
/// its dispatch. Two dispatches can both have a recipient 1 without sharing an id.
/// </remarks>
internal static class TestIds
{
    public static Guid Dispatch(string name) => From($"dispatch/{name}");

    public static Guid Delivery(string dispatch, int recipient) =>
        Delivery(Dispatch(dispatch), recipient);

    public static Guid Delivery(Guid dispatch, int recipient) =>
        From($"delivery/{dispatch}/{recipient}");

    private static Guid From(string text) => new(MD5.HashData(Encoding.UTF8.GetBytes(text)));
}

/// <summary>
/// The key table, in memory. Counts what the handler asked of it.
/// </summary>
internal sealed class FakeClientKeyStore : IClientKeyStore
{
    private readonly ClientKeyRecord[] _records;

    public FakeClientKeyStore(params ClientKeyRecord[] records) => _records = records;

    public int Lookups { get; private set; }

    public int Touches { get; private set; }

    public Task<ClientKeyRecord?> FindAsync(string prefix, CancellationToken ct = default)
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
/// One client every HTTP test can sign in as: Mailer, with two sending domains.
/// </summary>
internal static class TestClients
{
    public const string Prefix = "0a1b2c3d4e5f";

    public static readonly string Secret = new('a', 64);

    public static readonly string Key = $"clip_local_{Prefix}_{Secret}";

    public static ClientKeyRecord Mailer() => new()
    {
        KeyId = Guid.NewGuid(),
        Prefix = Prefix,
        Hash = ClientKey.Hash(Secret),
        ClientId = Guid.NewGuid(),
        ClientHandle = "mailer",
        ClientName = "Globex Mail",
        ClientIsEnabled = true,
        Domains = ["globexmail.example", "mg.globex.example"],
    };

    public static AuthenticationHeaderValue Bearer(string? key = null) => new("Bearer", key ?? Key);
}
