namespace Clip.Api.Mail;

/// <summary>
/// The addresses a non-production Clip may really send to.
/// </summary>
/// <remarks>
/// An entry is one address (<c>tester@example.org</c>) or a whole domain
/// (<c>@example.org</c>). An empty list allows everyone, which is production.
/// </remarks>
public sealed class RecipientAllowList
{
    private readonly HashSet<string> _addresses = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _domains = new(StringComparer.OrdinalIgnoreCase);

    public RecipientAllowList(IEnumerable<string>? entries)
    {
        foreach (var entry in entries ?? [])
        {
            var value = entry?.Trim();
            if (string.IsNullOrEmpty(value))
                continue;

            if (value.StartsWith('@'))
                _domains.Add(value[1..]);
            else
                _addresses.Add(value);
        }
    }

    /// <summary>Whether the list restricts anything at all.</summary>
    public bool IsOpen => _addresses.Count == 0 && _domains.Count == 0;

    /// <summary>
    /// Whether mail may go to this recipient, given as a bare address or as
    /// <c>"Name" &lt;address&gt;</c>.
    /// </summary>
    public bool Allows(string recipient)
    {
        if (IsOpen)
            return true;

        var address = Bare(recipient);
        var at = address.LastIndexOf('@');

        return _addresses.Contains(address) || (at >= 0 && _domains.Contains(address[(at + 1)..]));
    }

    private static string Bare(string recipient)
    {
        var open = recipient.LastIndexOf('<');
        var close = recipient.LastIndexOf('>');

        return open >= 0 && close > open ? recipient[(open + 1)..close].Trim() : recipient.Trim();
    }
}

/// <summary>
/// A courier for environments that send for real but must not reach real people.
/// </summary>
/// <remarks>
/// <para>
/// The shredder protects an environment that should send nothing. This protects one that has
/// to prove real delivery - a test environment exercising Mailgun and its webhooks - while it
/// holds a copy of production's recipients. A message to an allowed address goes to the real
/// courier. A message to anyone else goes to the shredder, and is recorded as shredded, so
/// the dispatch still runs to the end and every recipient still gets an outcome.
/// </para>
/// <para>
/// Copies are filtered too: an allowed recipient's cc and bcc lose any address that is not on
/// the list. Otherwise one tester's message would carry a real manager along with it.
/// </para>
/// </remarks>
public sealed class AllowListCourier(ICourier real, ICourier shredder, RecipientAllowList allowed) : ICourier
{
    public string Name => real.Name;

    public bool Sends => real.Sends;

    public bool Carries(string domain) => real.Carries(domain);

    public async Task<CourierResult> SendAsync(
        CourierMessage message, CancellationToken cancellationToken = default)
    {
        if (!allowed.Allows(message.To))
        {
            var shredded = await shredder.SendAsync(message, cancellationToken);
            return shredded with { CarriedBy = shredder.Name, Sent = false };
        }

        return await real.SendAsync(message with
        {
            Cc = [.. message.Cc.Where(allowed.Allows)],
            Bcc = [.. message.Bcc.Where(allowed.Allows)]
        }, cancellationToken);
    }
}
