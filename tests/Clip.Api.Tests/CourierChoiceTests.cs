using System.Net;
using System.Net.Http.Json;

using Clip.Api.Clients;
using Clip.Api.Diagnostic;
using Clip.Api.Internals;
using Clip.Api.Mail;
using Clip.Api.Operators;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Clip.Api.Tests;

/// <summary>The override table, in memory, for tests that read no database.</summary>
internal sealed class MemorySettingOverrides : ISettingOverrideStore
{
    private readonly Dictionary<string, SettingOverride> _rows = new(StringComparer.Ordinal);

    public Task<SettingOverride?> FindAsync(string key, CancellationToken ct = default) =>
        Task.FromResult(_rows.GetValueOrDefault(key));

    public Task SetAsync(SettingOverride value, CancellationToken ct = default)
    {
        _rows[value.Key] = value;
        return Task.CompletedTask;
    }

    public Task<bool> RemoveAsync(string key, CancellationToken ct = default) =>
        Task.FromResult(_rows.Remove(key));
}

/// <summary>
/// The rule an operator's choice of courier follows: it may stop mail, and never start it.
/// </summary>
public sealed class ActiveCourierTests
{
    private static readonly DateTime At = new(2026, 12, 15, 9, 30, 0, DateTimeKind.Utc);

    private readonly MemorySettingOverrides _overrides = new();

    private ActiveCourier For(CourierSettings settings) => new(settings, _overrides);

    private static CourierSettings Sending(params string[] allowed) => new()
    {
        Active = Couriers.Mailgun,
        AllowedRecipients = [.. allowed],
        Mailgun = { Domains = [new() { Domain = "mg.globex.example", ApiKey = "key" }] }
    };

    [Fact]
    public async Task With_nothing_chosen_configuration_s_courier_carries_the_mail()
    {
        var choice = await For(Sending()).ReadAsync();

        Assert.Equal(Couriers.Mailgun, choice.Active);
        Assert.Equal(Couriers.Mailgun, choice.Configured);
        Assert.Null(choice.Override);
    }

    [Fact]
    public async Task The_shredder_can_be_chosen_where_configuration_sends()
    {
        var active = For(Sending());

        Assert.Equal([Couriers.Mailgun, Couriers.Shredder], active.Choices());
        Assert.Equal(
            CourierChoiceOutcome.Chosen,
            await active.ChooseAsync(" Shredder ", "operator/ana@example.org", At));

        var choice = await active.ReadAsync();
        Assert.Equal(Couriers.Shredder, choice.Active);
        Assert.Equal(Couriers.Mailgun, choice.Configured);
        Assert.Equal("operator/ana@example.org", choice.Override!.ChangedBy);
        Assert.Equal(At, choice.Override.ChangedAt);
    }

    [Fact]
    public async Task The_shredder_can_be_chosen_where_only_an_allow_list_is_reached()
    {
        var active = For(Sending("@example.org"));

        Assert.Equal(
            CourierChoiceOutcome.Chosen,
            await active.ChooseAsync(Couriers.Shredder, "operator/ana@example.org", At));
        Assert.Equal(Couriers.Shredder, (await active.ReadAsync()).Active);
    }

    [Fact]
    public async Task Mailgun_cannot_be_chosen_where_configuration_shreds()
    {
        var active = For(new CourierSettings { Active = Couriers.Shredder });

        Assert.Equal([Couriers.Shredder], active.Choices());
        Assert.Equal(
            CourierChoiceOutcome.Wider,
            await active.ChooseAsync(Couriers.Mailgun, "operator/ana@example.org", At));
        Assert.Null(await _overrides.FindAsync(ActiveCourier.Key));
    }

    [Fact]
    public async Task A_courier_that_does_not_exist_cannot_be_chosen()
    {
        Assert.Equal(
            CourierChoiceOutcome.Unknown,
            await For(Sending()).ChooseAsync("carrier-pigeon", "operator/ana@example.org", At));
    }

    [Fact]
    public async Task Choosing_configuration_s_own_courier_leaves_no_choice_behind()
    {
        var active = For(Sending());
        await active.ChooseAsync(Couriers.Shredder, "operator/ana@example.org", At);

        Assert.Equal(
            CourierChoiceOutcome.Chosen,
            await active.ChooseAsync(Couriers.Mailgun, "operator/ana@example.org", At));

        Assert.Null(await _overrides.FindAsync(ActiveCourier.Key));
        Assert.Null((await active.ReadAsync()).Override);
    }

    [Fact]
    public async Task A_choice_wider_than_configuration_is_ignored_after_configuration_closes()
    {
        // Chosen where configuration sent, then configuration was changed to the shredder:
        // the row is still there, and mail must not follow it out.
        await _overrides.SetAsync(new SettingOverride(
            ActiveCourier.Key, Couriers.Mailgun, "operator/ana@example.org", At));

        var choice = await For(new CourierSettings { Active = Couriers.Shredder }).ReadAsync();

        Assert.Equal(Couriers.Shredder, choice.Active);
        Assert.Null(choice.Override);
    }

    [Fact]
    public async Task A_choice_configuration_has_since_made_its_own_is_no_choice()
    {
        // Chosen where configuration sent, then configuration was changed to the same courier.
        await _overrides.SetAsync(new SettingOverride(
            ActiveCourier.Key, Couriers.Shredder, "operator/ana@example.org", At));

        var choice = await For(new CourierSettings { Active = Couriers.Shredder }).ReadAsync();

        Assert.Equal(Couriers.Shredder, choice.Active);
        Assert.Null(choice.Override);
    }

    [Fact]
    public async Task A_choice_naming_no_courier_is_ignored()
    {
        await _overrides.SetAsync(new SettingOverride(
            ActiveCourier.Key, "carrier-pigeon", "operator/ana@example.org", At));

        Assert.Equal(Couriers.Mailgun, (await For(Sending()).ReadAsync()).Active);
    }

    [Fact]
    public async Task Going_back_to_configuration_removes_the_choice()
    {
        var active = For(Sending());
        await active.ChooseAsync(Couriers.Shredder, "operator/ana@example.org", At);

        Assert.True(await active.ResetAsync());
        Assert.False(await active.ResetAsync());
        Assert.Equal(Couriers.Mailgun, (await active.ReadAsync()).Active);
    }
}

/// <summary>
/// Choosing the courier from the web app: the real endpoints and the real override table, and
/// what a client and the worker see after a change. Each test is a no-op on a machine without
/// Postgres.
/// </summary>
/// <remarks>
/// Ana is an operator, listed under acme. Ben manages the mailer client, listed under globex.
/// </remarks>
public sealed class CourierChoiceEndpointTests : IClassFixture<ClipApiFactory>, IClassFixture<DispatchDatabase>
{
    private const string Path = "operator/couriers/active";

    private readonly DispatchDatabase _database;
    private readonly TestClock _clock = new();
    private readonly OperatorSettings _operators = OperatorSessionTests.TwoCompanies();
    private readonly CourierSettings _couriers = new()
    {
        Active = Couriers.Mailgun,
        Mailgun = { Domains = [new MailgunDomainSettings { Domain = "mg.globex.example", ApiKey = "key" }] }
    };
    private readonly WebApplicationFactory<Program>? _app;

    public CourierChoiceEndpointTests(ClipApiFactory factory, DispatchDatabase database)
    {
        _database = database;
        if (database.DataSource is null) return;

        // The class shares one database, and a choice left by one test would be the next one's
        // starting point.
        using (var clean = database.DataSource.CreateCommand("delete from public.setting_override"))
            clean.ExecuteNonQuery();

        _app = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IClientKeyStore>(new FakeClientKeyStore(TestClients.Mailer()));
            services.AddSingleton(database.DataSource);
            services.AddSingleton<TimeProvider>(_clock);
            services.AddSingleton(_operators);
            services.AddSingleton(_couriers);
        }));
    }

    private bool NoDatabase => _database.DataSource is null;

    [Fact]
    public async Task An_operator_switches_to_the_shredder_and_everything_follows()
    {
        if (NoDatabase) return;
        var ana = Browser("acme", "ana@example.org");

        var before = (await ana.GetFromJsonAsync<ActiveCourierResponse>(Path))!;
        Assert.Equal("mailgun", before.Active);
        Assert.Equal("mailgun", before.Configured);
        Assert.Equal(["mailgun", "shredder"], before.Choices);
        Assert.Null(before.ChangedBy);

        var response = await ana.PutAsJsonAsync(Path, new ChooseCourierRequest { Courier = "shredder" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var after = (await response.Content.ReadFromJsonAsync<ActiveCourierResponse>())!;
        Assert.Equal("shredder", after.Active);
        Assert.Equal("mailgun", after.Configured);
        Assert.Equal("operator/ana@example.org", after.ChangedBy);
        Assert.Equal(_clock.Now.UtcDateTime, after.ChangedAt!.Value, TimeSpan.FromMilliseconds(1));

        // The couriers page, a client asking before it sends, the worker and the settings.
        var couriers = (await ana.GetFromJsonAsync<CouriersResponse>("operator/couriers"))!;
        Assert.Equal("shredder", couriers.Active);
        Assert.Equal("mailgun", couriers.Configured);

        var me = await Me();
        Assert.Equal("shredder", me.Courier);
        Assert.Equal(MailReach.Nobody, me.MailReaches);

        Assert.IsType<ShredderCourier>(await _app!.Services.GetRequiredService<Couriers>().ActiveAsync());

        var settings = (await ana.GetFromJsonAsync<SettingsResponse>("diagnostic/settings"))!;
        var row = settings.Settings.Single(x => x.Key == ActiveCourier.Key);
        Assert.Equal("shredder", row.Override!.Value);
        Assert.Equal("operator/ana@example.org", row.Override.ChangedBy);
    }

    [Fact]
    public async Task Going_back_to_configuration_sends_with_mailgun_again()
    {
        if (NoDatabase) return;
        var ana = Browser("acme", "ana@example.org");
        await ana.PutAsJsonAsync(Path, new ChooseCourierRequest { Courier = "shredder" });

        var response = await ana.DeleteAsync(Path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var after = (await response.Content.ReadFromJsonAsync<ActiveCourierResponse>())!;
        Assert.Equal("mailgun", after.Active);
        Assert.Null(after.ChangedBy);
        Assert.Null(after.ChangedAt);

        Assert.Equal("mailgun", (await Me()).Courier);
        Assert.Equal(MailReach.Everyone, (await Me()).MailReaches);
        Assert.IsType<MailgunCourier>(await _app!.Services.GetRequiredService<Couriers>().ActiveAsync());

        var settings = (await ana.GetFromJsonAsync<SettingsResponse>("diagnostic/settings"))!;
        Assert.All(settings.Settings, x => Assert.Null(x.Override));
    }

    [Fact]
    public async Task Choosing_configuration_s_courier_by_name_leaves_no_row_behind()
    {
        if (NoDatabase) return;
        var ana = Browser("acme", "ana@example.org");
        await ana.PutAsJsonAsync(Path, new ChooseCourierRequest { Courier = "shredder" });

        var response = await ana.PutAsJsonAsync(Path, new ChooseCourierRequest { Courier = "mailgun" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null((await response.Content.ReadFromJsonAsync<ActiveCourierResponse>())!.ChangedBy);

        await using var count = _database.DataSource!.CreateCommand("select count(*) from public.setting_override");
        Assert.Equal(0L, await count.ExecuteScalarAsync());
    }

    [Fact]
    public async Task Mailgun_is_refused_where_configuration_shreds()
    {
        if (NoDatabase) return;
        _couriers.Active = Couriers.Shredder;
        var ana = Browser("acme", "ana@example.org");

        Assert.Equal(["shredder"], (await ana.GetFromJsonAsync<ActiveCourierResponse>(Path))!.Choices);

        var response = await ana.PutAsJsonAsync(Path, new ChooseCourierRequest { Courier = "mailgun" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("shredder", (await Me()).Courier);
    }

    [Fact]
    public async Task A_courier_that_is_not_one_is_refused()
    {
        if (NoDatabase) return;
        var ana = Browser("acme", "ana@example.org");

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await ana.PutAsJsonAsync(Path, new ChooseCourierRequest { Courier = "carrier-pigeon" })).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await ana.PutAsJsonAsync(Path, new ChooseCourierRequest { Courier = " " })).StatusCode);
    }

    [Fact]
    public async Task Only_an_operator_from_the_web_app_changes_the_courier()
    {
        if (NoDatabase) return;

        // A manager sees their own clients' mail and not how the deployment is set up.
        var ben = Browser("globex", "ben@example.org");
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.GetAsync(Path)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await ben.PutAsJsonAsync(Path, new ChooseCourierRequest { Courier = "shredder" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.DeleteAsync(Path)).StatusCode);

        // An operator's cookie on a request some other page started carries no header.
        var borrowed = Browser("acme", "ana@example.org", fromTheWebApp: false);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await borrowed.PutAsJsonAsync(Path, new ChooseCourierRequest { Courier = "shredder" })).StatusCode);

        Assert.Equal("mailgun", (await Me()).Courier);
    }

    private async Task<MeResponse> Me()
    {
        var client = _app!.CreateClient();
        client.DefaultRequestHeaders.Authorization = TestClients.Bearer();

        return (await client.GetFromJsonAsync<MeResponse>("me"))!;
    }

    private HttpClient Browser(string company, string email, bool fromTheWebApp = true)
    {
        var client = _app!.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var token = OperatorSession.Create(
            company, email, DateTimeOffset.UtcNow.AddHours(3), _operators.SessionSecret);
        client.DefaultRequestHeaders.Add("Cookie", $"{OperatorSession.CookieName}={token}");

        if (fromTheWebApp)
            client.DefaultRequestHeaders.Add(FromTheWebAppAttribute.Header, "1");

        return client;
    }
}
