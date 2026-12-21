using Clip.Api.Clients;
using Clip.Api.Mail;
using Clip.Cli.Clients;

namespace Clip.Api.Tests;

/// <summary>The always-deliver changes, in memory, for tests that read no database.</summary>
internal sealed class MemoryAlwaysDeliverChanges : IAlwaysDeliverStore
{
    private readonly List<AlwaysDeliverChange> _rows = [];

    public HashSet<string> Clients { get; } = new(StringComparer.Ordinal) { "mailer", "learning" };

    public Task<IReadOnlyList<AlwaysDeliverChange>> ListAsync(string? client = null, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<AlwaysDeliverChange>>(
            [.. _rows.Where(x => client is null || x.Client == client)]);

    public Task<bool> ReplaceAsync(
        string client, IReadOnlyList<(string Tag, bool IsAdded)> changes, string by, DateTime at,
        CancellationToken ct = default)
    {
        if (!Clients.Contains(client))
            return Task.FromResult(false);

        // As the table does it: a change already there keeps who made it and when.
        _rows.RemoveAll(x => x.Client == client
            && !changes.Any(n => n.Tag.Equals(x.Tag, StringComparison.OrdinalIgnoreCase) && n.IsAdded == x.IsAdded));

        foreach (var (tag, isAdded) in changes)
            if (!_rows.Any(x => x.Client == client && x.Tag.Equals(tag, StringComparison.OrdinalIgnoreCase)))
                _rows.Add(new AlwaysDeliverChange(client, tag, isAdded, by, at));

        return Task.FromResult(true);
    }
}

/// <summary>
/// How configuration's always-deliver rules and the changes made in the web app add up to what
/// applies.
/// </summary>
public sealed class AlwaysDeliverRulesTests
{
    private static readonly DateTime At = new(2026, 12, 21, 14, 32, 0, DateTimeKind.Utc);

    private readonly MemoryAlwaysDeliverChanges _changes = new();

    private readonly CourierSettings _settings = new()
    {
        Active = Couriers.Mailgun,
        AllowedRecipients = ["@example.org"],
        AlwaysDeliver =
        [
            new AlwaysDeliverRule { Client = "mailer", Tag = " Password-Reset " },
            new AlwaysDeliverRule { Client = "mailer", Tag = "email-change" },
            new AlwaysDeliverRule { Client = "learning", Tag = "enrolment" }
        ]
    };

    private AlwaysDeliverRules Rules() => new(_settings, _changes);

    private async Task<string[]> InForce(string? client = null) =>
        [.. (await Rules().InForceAsync(client)).Select(x => $"{x.Client} {x.Tag}")];

    private static CourierMessage Message(string client, string tag, int size = 1) => new()
    {
        DeliveryId = Guid.NewGuid(),
        Domain = "mg.globex.example",
        From = "Globex <no-reply@mg.globex.example>",
        To = "real.person@elsewhere.example",
        Subject = "Your link",
        Html = "<p>Hello.</p>",
        Client = client,
        Tag = tag,
        DispatchSize = size
    };

    [Fact]
    public async Task Configuration_s_rules_stand_until_someone_changes_them()
    {
        Assert.Equal(["learning enrolment", "mailer email-change", "mailer Password-Reset"], await InForce());

        var tag = (await Rules().ForClientAsync("mailer"))[1];
        Assert.True(tag.IsConfigured);
        Assert.False(tag.IsRemoved);
        Assert.Null(tag.ChangedBy);
        Assert.Null(tag.ChangedAt);
    }

    [Fact]
    public async Task A_tag_added_applies_to_its_own_client_beside_the_defaults()
    {
        Assert.True(await Rules().SetAsync(
            "mailer", ["password-reset", "email-change", " magic-link "], "operator/ben@example.org", At));

        Assert.Equal(["mailer email-change", "mailer magic-link", "mailer Password-Reset"], await InForce("mailer"));
        Assert.Equal(["learning enrolment"], await InForce("learning"));

        var added = Assert.Single(await Rules().ForClientAsync("mailer"), x => x.Tag == "magic-link");
        Assert.False(added.IsConfigured);
        Assert.Equal("operator/ben@example.org", added.ChangedBy);
        Assert.Equal(At, added.ChangedAt);
    }

    [Fact]
    public async Task A_default_taken_away_no_longer_applies_and_says_who_took_it()
    {
        await Rules().SetAsync("mailer", ["password-reset"], "operator/ben@example.org", At);

        Assert.Equal(["mailer Password-Reset"], await InForce("mailer"));

        // The page still shows it, so it can be given back.
        var removed = Assert.Single(await Rules().ForClientAsync("mailer"), x => x.IsRemoved);
        Assert.Equal("email-change", removed.Tag);
        Assert.True(removed.IsConfigured);
        Assert.Equal("operator/ben@example.org", removed.ChangedBy);
    }

    [Fact]
    public async Task Setting_the_defaults_leaves_no_change_behind()
    {
        await Rules().SetAsync("mailer", ["magic-link"], "operator/ben@example.org", At);
        Assert.NotEmpty(await _changes.ListAsync("mailer"));

        await Rules().SetAsync("mailer", ["PASSWORD-RESET", "email-change"], "operator/ana@example.org", At);

        Assert.Empty(await _changes.ListAsync("mailer"));
        Assert.Equal(["mailer email-change", "mailer Password-Reset"], await InForce("mailer"));
    }

    [Fact]
    public async Task A_change_configuration_has_made_pointless_does_nothing()
    {
        await Rules().SetAsync("mailer", ["password-reset", "magic-link"], "operator/ben@example.org", At);

        // Configuration now names the tag that was added and drops the one that was taken away.
        _settings.AlwaysDeliver =
        [
            new AlwaysDeliverRule { Client = "mailer", Tag = "password-reset" },
            new AlwaysDeliverRule { Client = "mailer", Tag = "Magic-Link" }
        ];

        var tags = await Rules().ForClientAsync("mailer");

        Assert.Equal(["Magic-Link", "password-reset"], tags.Select(x => x.Tag));
        Assert.All(tags, x => Assert.True(x.IsConfigured));
        Assert.All(tags, x => Assert.False(x.IsRemoved));
    }

    [Fact]
    public async Task The_courier_measures_mail_against_the_rules_as_changed()
    {
        await Rules().SetAsync("mailer", ["password-reset", "magic-link"], "operator/ben@example.org", At);

        var rules = await Rules().ReadAsync();

        Assert.True(rules.Covers(Message("mailer", "magic-link")));
        Assert.True(rules.Covers(Message("mailer", "password-reset")));
        Assert.False(rules.Covers(Message("mailer", "email-change")));
        Assert.False(rules.Covers(Message("learning", "magic-link")));

        // A mailout carrying the tag is still shredded.
        Assert.False(rules.Covers(Message("mailer", "magic-link", size: 2)));
    }

    [Fact]
    public async Task No_client_by_that_handle_changes_nothing()
    {
        Assert.False(await Rules().SetAsync("nobody", ["magic-link"], "operator/ana@example.org", At));
        Assert.Empty(await _changes.ListAsync());
    }
}

/// <summary>The <c>client_always_deliver</c> table, on a real database.</summary>
public sealed class AlwaysDeliverStoreTests
{
    private static readonly DateTime First = new(2026, 12, 21, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Later = new(2026, 12, 21, 15, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task A_change_kept_keeps_who_made_it_and_one_that_flips_is_made_again()
    {
        using var database = ThrowawayDatabase.TryCreate();
        if (database is null) return;
        database.Migrate();
        new ClientAdmin(database.ConnectionString).AddClient("mailer", "Globex Mail");
        await using var source = Npgsql.NpgsqlDataSource.Create(database.ConnectionString);
        var store = new AlwaysDeliverStore(source);

        Assert.True(await store.ReplaceAsync(
            "mailer", [("magic-link", true), ("email-change", false)], "operator/ben@example.org", First));

        // One kept as it is, written in another case; one flipped; one new; one dropped.
        Assert.True(await store.ReplaceAsync(
            "mailer", [("Magic-Link", true), ("invite", true)], "operator/ana@example.org", Later));

        var rows = await store.ListAsync("mailer");

        Assert.Equal(["invite", "magic-link"], rows.Select(x => x.Tag));
        Assert.Equal(("operator/ana@example.org", Later), (rows[0].ChangedBy, rows[0].ChangedAt));
        Assert.Equal(("operator/ben@example.org", First), (rows[1].ChangedBy, rows[1].ChangedAt));
        Assert.All(rows, x => Assert.True(x.IsAdded));

        Assert.True(await store.ReplaceAsync("mailer", [("invite", false)], "operator/ana@example.org", Later));
        Assert.False(Assert.Single(await store.ListAsync("mailer")).IsAdded);

        Assert.True(await store.ReplaceAsync("mailer", [], "operator/ana@example.org", Later));
        Assert.Empty(await store.ListAsync());
    }

    [Fact]
    public async Task A_change_follows_its_client_to_a_new_handle()
    {
        using var database = ThrowawayDatabase.TryCreate();
        if (database is null) return;
        database.Migrate();
        new ClientAdmin(database.ConnectionString).AddClient("mailer", "Globex Mail");
        await using var source = Npgsql.NpgsqlDataSource.Create(database.ConnectionString);
        var store = new AlwaysDeliverStore(source);

        await store.ReplaceAsync("mailer", [("magic-link", true)], "operator/ben@example.org", First);

        var editor = new ClientEditor(source);
        Assert.Equal(
            ClientEditOutcome.Changed,
            await editor.EditAsync("mailer", new ClientEdit("globex", "Globex Mail", [], GrantsDomains: true)));

        Assert.Equal("globex", Assert.Single(await store.ListAsync()).Client);
        Assert.Empty(await store.ListAsync("mailer"));
        Assert.False(await store.ReplaceAsync("mailer", [], "operator/ben@example.org", Later));
    }
}
