using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;

using Clip.Api.Attachments;
using Clip.Api.Clients;
using Clip.Api.Delivering;
using Clip.Api.Dispatches;
using Clip.Api.Mail;

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Clip.Api.Tests;

/// <summary>
/// Files uploaded to a dispatch and sent with its mail: the real endpoints, store, disk and
/// pump, against a real database. Each test is a no-op on a machine without Postgres.
/// </summary>
public sealed class AttachmentEndpointTests
    : IClassFixture<ClipApiFactory>, IClassFixture<DispatchDatabase>, IDisposable
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4];
    private static readonly byte[] Pdf = [0x25, 0x50, 0x44, 0x46, 5, 6, 7, 8, 9];

    private readonly DispatchDatabase _database;
    private readonly TemporaryFolder _disk = new();
    private readonly TestClock _clock = new();
    private readonly FakeCourier _courier = new();
    private readonly AttachmentSettings _settings;
    private readonly WebApplicationFactory<Program>? _app;
    private readonly HttpClient? _client;

    public AttachmentEndpointTests(ClipApiFactory factory, DispatchDatabase database)
    {
        _database = database;
        _settings = new AttachmentSettings { Path = _disk.Path, MaxTotalMegabytes = 1, MaxCount = 3 };
        if (database.DataSource is null) return;

        using (var clean = database.DataSource.CreateCommand(
            "update public.delivery set delivery_status = 'cancelled' where delivery_status in ('pending', 'sending')"))
            clean.ExecuteNonQuery();

        _app = Host(factory, database.MailerId, _settings);
        _client = Client(_app);
    }

    public void Dispose() => _disk.Dispose();

    private bool NoDatabase => _database.DataSource is null;

    [Fact]
    public async Task Files_are_uploaded_once_and_sent_with_every_delivery()
    {
        if (NoDatabase) return;
        var dispatch = await Open("with-files");
        var url = $"dispatches/{dispatch.DispatchId}";

        var agenda = await Upload(url, "Agenda.pdf", Pdf, "application/pdf");
        Assert.Equal(HttpStatusCode.Created, agenda.StatusCode);

        var attached = await agenda.Content.ReadFromJsonAsync<AttachmentResponse>();
        Assert.Equal("Agenda.pdf", attached!.Name);
        Assert.Equal("attachment", attached.Disposition);
        Assert.Null(attached.ContentId);
        Assert.Equal(Pdf.Length, attached.Size);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Pdf)), attached.Sha256);

        var logo = await Upload(url, "logo.png", Png, "image/png", disposition: "inline");
        Assert.Equal("logo.png", (await logo.Content.ReadFromJsonAsync<AttachmentResponse>())!.ContentId);

        var listed = await _client!.GetFromJsonAsync<List<AttachmentResponse>>($"{url}/attachments");
        Assert.Equal(["Agenda.pdf", "logo.png"], listed!.Select(x => x.Name));

        // On disk under the dispatch, each named by the hash of its bytes.
        var onDisk = Directory.GetFiles(Path.Combine(_disk.Path, dispatch.DispatchId.ToString("N")));
        Assert.Equal(2, onDisk.Length);
        Assert.Contains(onDisk, path => Path.GetFileName(path) == attached.Sha256);

        Assert.Equal(HttpStatusCode.OK, (await Seal(url, recipients: 2, files: 2)).StatusCode);
        Assert.Equal(2, await Pump().RunOnceAsync());

        // Both deliveries carried both files, read from the same two paths.
        Assert.Equal(2, _courier.Sent.Count);
        foreach (var message in _courier.Sent)
        {
            var pdf = Assert.Single(message.Attachments, x => !x.IsInline);
            Assert.Equal("Agenda.pdf", pdf.Name);
            Assert.Equal("application/pdf", pdf.ContentType);
            Assert.Equal(Pdf, File.ReadAllBytes(pdf.Path));

            var image = Assert.Single(message.Attachments, x => x.IsInline);
            Assert.Equal("logo.png", image.ContentId);
            Assert.Equal(Png, File.ReadAllBytes(image.Path));
        }
    }

    [Fact]
    public async Task The_shredder_shows_the_image_where_the_html_refers_to_it()
    {
        if (NoDatabase) return;
        using var shredded = new TemporaryFolder();
        var shredder = new ShredderCourier(
            new ShredderOptions { Path = shredded.Path }, NullLogger<ShredderCourier>.Instance);
        _courier.Answer = message => shredder.SendAsync(message).GetAwaiter().GetResult();

        var dispatch = await Open("shredded-files", html: "<p><img src=\"cid:logo\"> Welcome.</p>", recipients: 1);
        var url = $"dispatches/{dispatch.DispatchId}";

        await Upload(url, "company logo.png", Png, "image/png", disposition: "inline", contentId: "logo");
        await Upload(url, "Agenda.pdf", Pdf, "application/pdf");
        await Seal(url, recipients: 1, files: 2);
        await Pump().RunOnceAsync();

        var document = File.ReadAllText(Assert.Single(shredded.Files()));
        Assert.Contains($"<img src=\"data:image/png;base64,{Convert.ToBase64String(Png)}\">", document);
        Assert.Contains("Inline:   company logo.png as cid:logo (8 bytes)", document);
        Assert.Contains("Attached: Agenda.pdf (9 bytes)", document);
    }

    [Fact]
    public async Task The_same_upload_twice_is_one_file_and_a_different_file_under_its_name_is_a_conflict()
    {
        if (NoDatabase) return;
        var dispatch = await Open("uploaded-twice");
        var url = $"dispatches/{dispatch.DispatchId}";

        var first = await Upload(url, "Agenda.pdf", Pdf, "application/pdf");
        var again = await Upload(url, "Agenda.pdf", Pdf, "application/pdf");

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(
            (await first.Content.ReadFromJsonAsync<AttachmentResponse>())!.AttachmentId,
            (await again.Content.ReadFromJsonAsync<AttachmentResponse>())!.AttachmentId);

        var different = await Upload(url, "Agenda.pdf", [1, 2, 3], "application/pdf");
        Assert.Equal(HttpStatusCode.Conflict, different.StatusCode);

        // Two inline images cannot answer to one content id.
        await Upload(url, "a.png", Png, "image/png", disposition: "inline", contentId: "logo");
        var clash = await Upload(url, "b.png", [4, 5, 6], "image/png", disposition: "inline", contentId: "logo");
        Assert.Equal(HttpStatusCode.Conflict, clash.StatusCode);

        // The same name may be both an attachment and an inline image; they are different things.
        Assert.Equal(HttpStatusCode.Created,
            (await Upload(url, "a.png", Png, "image/png")).StatusCode);

        Assert.Equal(3, (await _client!.GetFromJsonAsync<List<AttachmentResponse>>($"{url}/attachments"))!.Count);
    }

    [Fact]
    public async Task Files_are_only_added_while_the_dispatch_is_open()
    {
        if (NoDatabase) return;
        var dispatch = await Open("sealed-early");
        var url = $"dispatches/{dispatch.DispatchId}";

        await Upload(url, "Agenda.pdf", Pdf, "application/pdf");
        await Seal(url, recipients: 2, files: 1);

        var late = await Upload(url, "Late.pdf", Pdf, "application/pdf");
        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
        Assert.Contains("\"sealed\": false", (await late.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);

        // A repeat of the upload that did happen is still answered, sealed or not.
        Assert.Equal(HttpStatusCode.OK, (await Upload(url, "Agenda.pdf", Pdf, "application/pdf")).StatusCode);
    }

    [Fact]
    public async Task A_seal_is_refused_when_a_file_never_arrived()
    {
        if (NoDatabase) return;
        var dispatch = await Open("file-lost");
        var url = $"dispatches/{dispatch.DispatchId}";

        await Upload(url, "Agenda.pdf", Pdf, "application/pdf");

        // The client uploaded two; one was lost on the way.
        var refused = await Seal(url, recipients: 2, files: 2);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("holds 1 file(s), not 2",
            (await refused.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);

        var state = await _client!.GetFromJsonAsync<DispatchResponse>(url);
        Assert.Equal(DispatchState.Open, state!.State);
        Assert.Equal(0, await Pump().RunOnceAsync());
    }

    [Fact]
    public async Task A_dispatchs_files_have_a_total_size_and_a_count_they_cannot_pass()
    {
        if (NoDatabase) return;
        var dispatch = await Open("too-much");
        var url = $"dispatches/{dispatch.DispatchId}";

        // The limit here is 1 MB in all and three files.
        var sixHundredK = new byte[600 * 1024];
        Assert.Equal(HttpStatusCode.Created, (await Upload(url, "one.bin", sixHundredK, null)).StatusCode);

        sixHundredK[0] = 1;
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge,
            (await Upload(url, "two.bin", sixHundredK, null)).StatusCode);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge,
            (await Upload(url, "huge.bin", new byte[1024 * 1024 + 1], null)).StatusCode);

        Assert.Equal(HttpStatusCode.Created, (await Upload(url, "a.txt", [1], "text/plain")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Upload(url, "b.txt", [2], "text/plain")).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Upload(url, "c.txt", [3], "text/plain")).StatusCode);

        // Nothing is left behind on disk from an upload that was cut off partway.
        Assert.Empty(Directory.GetFiles(Path.Combine(_disk.Path, dispatch.DispatchId.ToString("N")), "*.tmp"));
    }

    [Fact]
    public async Task A_file_name_cannot_reach_outside_the_folder_and_an_odd_type_is_not_passed_on()
    {
        if (NoDatabase) return;
        var dispatch = await Open("hostile");
        var url = $"dispatches/{dispatch.DispatchId}";

        var response = await Upload(url, "..\\..\\..\\evil.txt", [1, 2], "text/html\"><script>");
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var stored = await response.Content.ReadFromJsonAsync<AttachmentResponse>();
        // The name is cut to its last segment, and the type the client claimed is dropped
        // for the one the extension implies.
        Assert.Equal("evil.txt", stored!.Name);
        Assert.Equal("text/plain", stored.ContentType);

        // Everything written is inside the dispatch's own folder.
        var written = Directory.GetFiles(_disk.Path, "*", SearchOption.AllDirectories);
        Assert.All(written, path => Assert.StartsWith(
            Path.Combine(_disk.Path, dispatch.DispatchId.ToString("N")), path));

        // An inline image whose name cannot be a content id needs one given.
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Upload(url, "my logo.png", Png, "image/png", disposition: "inline")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Upload(url, "x.pdf", Pdf, "application/pdf", contentId: "x")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Upload(url, "x.pdf", Pdf, "application/pdf", disposition: "sideways")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await _client!.PostAsync($"{url}/attachments", new MultipartFormDataContent { { new StringContent("x"), "note" } })).StatusCode);
    }

    [Fact]
    public async Task A_file_sent_without_a_type_gets_one_from_its_extension()
    {
        if (NoDatabase) return;
        var dispatch = await Open("untyped");
        var url = $"dispatches/{dispatch.DispatchId}";

        async Task<string> TypeOf(string name, string? sent) =>
            (await (await Upload(url, name, [.. Png, (byte)name.Length], sent))
                .Content.ReadFromJsonAsync<AttachmentResponse>())!.ContentType;

        Assert.Equal("image/png", await TypeOf("logo.png", null));
        Assert.Equal("application/pdf", await TypeOf("Agenda.PDF", "application/octet-stream"));

        // A type the client did give is kept, and a name that says nothing stays unknown.
        Assert.Equal("image/x-custom", await TypeOf("photo.png.bak", "image/x-custom"));
    }

    [Fact]
    public async Task Another_clients_dispatch_takes_no_files_and_nothing_is_written_for_it()
    {
        if (NoDatabase) return;
        var dispatch = await Open("not-yours");

        var learning = Client(Host(_app!, _database.LearningId, _settings));
        var url = $"dispatches/{dispatch.DispatchId}";

        Assert.Equal(HttpStatusCode.NotFound, (await Upload(url, "x.pdf", Pdf, "application/pdf", learning)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await learning.GetAsync($"{url}/attachments")).StatusCode);
        Assert.False(Directory.Exists(Path.Combine(_disk.Path, dispatch.DispatchId.ToString("N"))));
    }

    [Fact]
    public async Task Without_a_folder_configured_an_upload_is_refused_and_the_rest_works()
    {
        if (NoDatabase) return;
        var client = Client(Host(_app!, _database.MailerId, new AttachmentSettings()));

        var dispatch = await Open("no-folder", client: client);
        var response = await Upload($"dispatches/{dispatch.DispatchId}", "x.pdf", Pdf, "application/pdf", client);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task An_alert_with_a_file_is_sent_by_its_seal_with_the_file()
    {
        if (NoDatabase) return;

        // The worker is on here, as it is on a server, so the seal sends a small dispatch.
        var app = _app!.WithWebHostBuilder(builder => builder.ConfigureTestServices(
            services => services.AddSingleton(new WorkerSettings())));
        var client = Client(app);

        var dispatch = await Open("alert-with-file", recipients: 1, client: client);
        var url = $"dispatches/{dispatch.DispatchId}";

        await Upload(url, "Agenda.pdf", Pdf, "application/pdf", client);

        var response = await client.PostAsJsonAsync($"{url}/seal", new SealRequest
        {
            ExpectedCount = 1,
            ExpectedAttachments = 1
        });

        var sealedDispatch = await response.Content.ReadFromJsonAsync<DispatchResponse>();
        Assert.Equal(DeliveryStatus.Queued, Assert.Single(sealedDispatch!.Results!).Status);

        var message = Assert.Single(_courier.Sent);
        Assert.Equal("Agenda.pdf", Assert.Single(message.Attachments).Name);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private WebApplicationFactory<Program> Host(
        WebApplicationFactory<Program> factory, Guid clientId, AttachmentSettings settings)
    {
        var signedIn = TestClients.Mailer();
        signedIn.ClientId = clientId;

        return factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IClientKeyStore>(new FakeClientKeyStore(signedIn));
            services.AddSingleton(_database.DataSource!);
            services.AddSingleton<TimeProvider>(_clock);
            services.AddSingleton<ICourierSource>(_courier);
            services.AddSingleton(settings);
        }));
    }

    private static HttpClient Client(WebApplicationFactory<Program> app)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = TestClients.Bearer();
        return client;
    }

    private DeliveryPump Pump() => _app!.Services.GetRequiredService<DeliveryPump>();

    private async Task<DispatchResponse> Open(
        string name, string? html = null, int recipients = 2, HttpClient? client = null)
    {
        var request = DispatchValidatorTests.Valid(name);
        request.Sealed = false;
        request.Html = html ?? request.Html;
        request.Recipients = request.Recipients!.Take(recipients).ToList();

        var response = await (client ?? _client!).PostAsJsonAsync("dispatches", request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DispatchResponse>())!;
    }

    private Task<HttpResponseMessage> Upload(
        string dispatchUrl, string name, byte[] bytes, string? contentType, HttpClient client) =>
        Upload(dispatchUrl, name, bytes, contentType, null, null, client);

    private Task<HttpResponseMessage> Upload(
        string dispatchUrl, string name, byte[] bytes, string? contentType,
        string? disposition = null, string? contentId = null, HttpClient? client = null)
    {
        var file = new ByteArrayContent(bytes);
        if (contentType is not null)
            file.Headers.TryAddWithoutValidation("Content-Type", contentType);

        var form = new MultipartFormDataContent { { file, "file", name } };

        if (disposition is not null)
            form.Add(new StringContent(disposition), "disposition");

        if (contentId is not null)
            form.Add(new StringContent(contentId), "contentId");

        return (client ?? _client!).PostAsync($"{dispatchUrl}/attachments", form);
    }

    private Task<HttpResponseMessage> Seal(string dispatchUrl, int recipients, int files) =>
        _client!.PostAsJsonAsync($"{dispatchUrl}/seal", new SealRequest
        {
            ExpectedCount = recipients,
            ExpectedAttachments = files
        });
}
