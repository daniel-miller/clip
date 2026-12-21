namespace Clip.Api.Mail;

/// <summary>
/// One tag of one client's that is always delivered, or was until someone took it away.
/// </summary>
public sealed class AlwaysDeliverTag
{
    /// <summary>The client's handle.</summary>
    public string Client { get; set; } = string.Empty;

    /// <summary>The tag the client puts on the dispatch.</summary>
    public string Tag { get; set; } = string.Empty;

    /// <summary>
    /// Whether configuration names it, so it is one of the client's defaults. False when it was
    /// added in the web app.
    /// </summary>
    public bool IsConfigured { get; set; }

    /// <summary>
    /// Whether it is one of configuration's that was taken away in the web app, so it does not
    /// apply.
    /// </summary>
    public bool IsRemoved { get; set; }

    /// <summary>
    /// Who added it, or who took it away, as <c>operator/address</c>. Null for a default that
    /// stands as configuration has it.
    /// </summary>
    public string? ChangedBy { get; set; }

    /// <summary>When it was added or taken away. Null for a default that stands.</summary>
    public DateTime? ChangedAt { get; set; }
}

/// <summary>
/// The tags of each client's mail that reach their recipient past the allow-list: the ones
/// configuration names, as a manager or an operator changed them in the web app.
/// </summary>
/// <remarks>
/// <para>
/// Configuration's <see cref="CourierSettings.AlwaysDeliver"/> holds the defaults. The changes
/// are kept in the database: a tag added to a client, or one of configuration's taken away. What
/// applies is the defaults, less what was taken away, with what was added. A rule added to
/// configuration later still applies to a client someone has changed, and a change that
/// configuration has since made pointless, such as taking away a tag it no longer names, is
/// left alone and does nothing.
/// </para>
/// <para>
/// Unlike the courier choice, this can let mail reach more people: a tag added here reaches a
/// real person in the copied list. The dispatch still has to hold one message, and copies are
/// still filtered, so a mailout carrying the tag by mistake is shredded. Every change is read
/// from the database when it is needed, by the worker on each pass, so it holds from the next
/// one, through a restart, on every instance.
/// </para>
/// </remarks>
public sealed class AlwaysDeliverRules(CourierSettings settings, IAlwaysDeliverStore store)
{
    /// <summary>The rules every client's mail is measured against now.</summary>
    public async Task<AlwaysDeliverList> ReadAsync(CancellationToken ct = default) =>
        new([
            .. (await InForceAsync(ct: ct))
                .Select(x => new AlwaysDeliverRule { Client = x.Client, Tag = x.Tag })
        ]);

    /// <summary>
    /// The tags that apply now, every client's or one client's, by client and then tag.
    /// </summary>
    public async Task<IReadOnlyList<AlwaysDeliverTag>> InForceAsync(
        string? client = null, CancellationToken ct = default) =>
        [.. Merge(Configured(client), await store.ListAsync(client, ct)).Where(x => !x.IsRemoved)];

    /// <summary>
    /// One client's tags as a page shows them: every one that applies, and each default that was
    /// taken away.
    /// </summary>
    public async Task<IReadOnlyList<AlwaysDeliverTag>> ForClientAsync(
        string client, CancellationToken ct = default) =>
        Merge(Configured(client), await store.ListAsync(client, ct));

    /// <summary>
    /// Makes these the client's tags: a tag configuration does not name is added, and one it
    /// names that is not here is taken away. The defaults alone leave no change behind. False
    /// when no client has the handle.
    /// </summary>
    public Task<bool> SetAsync(
        string client, IReadOnlyList<string> tags, string by, DateTime at, CancellationToken ct = default)
    {
        var wanted = Distinct(tags);
        var configured = Distinct(Configured(client).Select(x => x.Tag));

        var changes = wanted
            .Where(x => !configured.Contains(x, StringComparer.OrdinalIgnoreCase))
            .Select(x => (x, true))
            .Concat(configured
                .Where(x => !wanted.Contains(x, StringComparer.OrdinalIgnoreCase))
                .Select(x => (x, false)))
            .ToList();

        return store.ReplaceAsync(client, changes, by, at, ct);
    }

    /// <summary>
    /// Configuration's rules and the changes, put together, by client and then tag. A change is
    /// matched to a rule without regard to case.
    /// </summary>
    public static IReadOnlyList<AlwaysDeliverTag> Merge(
        IEnumerable<AlwaysDeliverRule> configured, IEnumerable<AlwaysDeliverChange> changes)
    {
        var byKey = changes
            .GroupBy(x => Key(x.Client, x.Tag))
            .ToDictionary(x => x.Key, x => x.Last());

        var defaults = configured
            .Where(x => !string.IsNullOrWhiteSpace(x.Client) && !string.IsNullOrWhiteSpace(x.Tag))
            .Select(x => (Client: x.Client.Trim(), Tag: x.Tag.Trim()))
            .DistinctBy(x => Key(x.Client, x.Tag))
            .ToList();

        var tags = defaults.Select(x =>
        {
            // A tag added that configuration has named since is one of its defaults now.
            var removed = byKey.TryGetValue(Key(x.Client, x.Tag), out var change) && !change.IsAdded;

            return new AlwaysDeliverTag
            {
                Client = x.Client,
                Tag = x.Tag,
                IsConfigured = true,
                IsRemoved = removed,
                ChangedBy = removed ? change!.ChangedBy : null,
                ChangedAt = removed ? change!.ChangedAt : null
            };
        });

        var named = defaults.Select(x => Key(x.Client, x.Tag)).ToHashSet();

        var added = byKey.Values
            .Where(x => x.IsAdded && !named.Contains(Key(x.Client, x.Tag)))
            .Select(x => new AlwaysDeliverTag
            {
                Client = x.Client,
                Tag = x.Tag,
                ChangedBy = x.ChangedBy,
                ChangedAt = x.ChangedAt
            });

        return
        [
            .. tags.Concat(added)
                .OrderBy(x => x.Client, StringComparer.Ordinal)
                .ThenBy(x => x.Tag, StringComparer.OrdinalIgnoreCase)
        ];
    }

    private IEnumerable<AlwaysDeliverRule> Configured(string? client) =>
        settings.AlwaysDeliver
            .Where(x => x is not null)
            .Where(x => client is null || x.Client.Trim().Equals(client, StringComparison.OrdinalIgnoreCase));

    private static List<string> Distinct(IEnumerable<string> tags) =>
    [
        .. tags
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
    ];

    private static (string, string) Key(string client, string tag) =>
        (client.Trim().ToLowerInvariant(), tag.Trim().ToLowerInvariant());
}
