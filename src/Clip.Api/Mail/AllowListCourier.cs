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
/// The client and tag pairs whose mail reaches its recipient past the allow-list.
/// </summary>
/// <remarks>
/// A rule covers a message only when the message's dispatch holds that one message. A password
/// reset always does. A mailout that carried the tag by mistake does not, so it is shredded and
/// does not reach every real person in a copied list.
/// </remarks>
public sealed class AlwaysDeliverList
{
    private readonly List<(string Client, string Tag)> _rules;

    public AlwaysDeliverList(IEnumerable<AlwaysDeliverRule?>? rules)
    {
        _rules =
        [
            .. (rules ?? [])
                .OfType<AlwaysDeliverRule>()
                .Where(x => !string.IsNullOrWhiteSpace(x.Client))
                .Where(x => !string.IsNullOrWhiteSpace(x.Tag))
                .Select(x => (x.Client.Trim(), x.Tag.Trim()))
        ];
    }

    public bool IsEmpty => _rules.Count == 0;

    /// <summary>Whether the message reaches its recipient, allowed or not.</summary>
    public bool Covers(CourierMessage message)
    {
        if (message.DispatchSize != 1)
            return false;

        if (message.Client is not { } client || message.Tag is not { } tag)
            return false;

        return _rules.Any(x =>
            string.Equals(x.Client, client.Trim(), StringComparison.OrdinalIgnoreCase)
            && string.Equals(x.Tag, tag.Trim(), StringComparison.OrdinalIgnoreCase));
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
/// <para>
/// Some mail has to reach whoever asked for it, such as a password reset requested on the test
/// environment. A message the always-deliver list covers goes to the real courier whoever it
/// is to, with its copies filtered all the same, and its result says it went past the list.
/// </para>
/// </remarks>
public sealed class AllowListCourier(
    ICourier real, ICourier shredder, RecipientAllowList allowed, AlwaysDeliverList? always = null)
    : ICourier
{
    public string Name => real.Name;

    public bool Sends => real.Sends;

    public bool Carries(string domain) => real.Carries(domain);

    public async Task<CourierResult> SendAsync(
        CourierMessage message, CancellationToken cancellationToken = default)
    {
        var pastTheList = !allowed.Allows(message.To);

        if (pastTheList && always?.Covers(message) != true)
        {
            var shredded = await shredder.SendAsync(message, cancellationToken);
            return shredded with { CarriedBy = shredder.Name, Sent = false };
        }

        var result = await real.SendAsync(message with
        {
            Cc = [.. message.Cc.Where(allowed.Allows)],
            Bcc = [.. message.Bcc.Where(allowed.Allows)]
        }, cancellationToken);

        return result with { PastAllowList = pastTheList };
    }
}
