using Clip.Api.Attachments;
using Clip.Api.Clients;
using Clip.Api.Delivering;
using Clip.Api.Diagnostic;
using Clip.Api.Dispatches;
using Clip.Api.Internals;
using Clip.Api.Mail;
using Clip.Api.Operators;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;

using Npgsql;

using Serilog;

var builder = WebApplication.CreateBuilder(args);

// Read once. Settings are bound and validated at startup and an edit takes effect on the next
// recycle, so watching the files buys nothing, and each watcher holds an operating-system
// handle: enough hosts in one test run exhaust them on Linux.
builder.Configuration.AddJsonFile(
    Path.Combine(AppContext.BaseDirectory, "appsettings.json"),
    optional: false, reloadOnChange: false);
builder.Configuration.AddJsonFile(
    Path.Combine(AppContext.BaseDirectory, "appsettings.work.json"),
    optional: true, reloadOnChange: false);

// On a server there is no third file. Octopus writes the environment's settings and secrets
// into the deployed appsettings.json, filling in the keys the committed file declares empty.

// CreateBuilder reads environment variables before the two files above, which would let an
// empty placeholder in appsettings.json override a value the deployment set. Adding them
// again here puts the environment last, so it wins.
builder.Configuration.AddEnvironmentVariables();

// Logs go to the console and to whatever Serilog:WriteTo names: tmp/logs/api in a clone, and
// the environment's log folder on a server, set in its configuration file.
builder.Host.UseSerilog((context, logging) => logging
    .ReadFrom.Configuration(context.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console());

var release = builder.Configuration.GetSection("Release").Get<ReleaseSettings>() ?? new ReleaseSettings();
builder.Services.AddSingleton(release);

// Refuse to start on incomplete configuration. Every missing key is named at once, so one
// failed start is enough to fix them all.
var settings = builder.Configuration.GetSection("Clip").Get<ClipSettings>() ?? new ClipSettings();
var problems = settings.Problems(release.Environment);
if (problems.Count > 0)
    throw new InvalidOperationException(
        "Clip.Api cannot start. " + string.Join(" ", problems)
        + " Set the values in config/appsettings.work.json, or on a server in the Octopus project's variables.");
builder.Services.AddSingleton(settings);

// One pooled data source for the process. Nothing connects until the first query, so the
// API starts (and health answers) while Postgres is down.
builder.Services.AddSingleton(NpgsqlDataSource.Create(settings.Database.ConnectionString));
builder.Services.AddSingleton<IClientKeyStore, ClientKeyStore>();

// Couriers. The timeout bounds one send; a message Mailgun has not answered for by then is
// reported as worth trying again, not left holding a worker.
builder.Services.AddSingleton(settings.Couriers);

// An operator can put a courier that reaches fewer people in place of configuration's, from
// the web app. The choice is kept in the database, so it outlives a restart.
builder.Services.AddSingleton<ISettingOverrideStore, SettingOverrideStore>();
builder.Services.AddSingleton<ActiveCourier>();

// A client's managers change which of its mail reaches its recipient past the allow-list. The
// changes are kept in the database, over configuration's rules.
builder.Services.AddSingleton<IAlwaysDeliverStore, AlwaysDeliverStore>();
builder.Services.AddSingleton<AlwaysDeliverRules>();
builder.Services.AddHttpClient(Couriers.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddSingleton<Couriers>();
builder.Services.AddSingleton<ICourierSource>(services => services.GetRequiredService<Couriers>());

builder.Services.AddSingleton<IDispatchStore, DispatchStore>();

// What Mailgun reports about a message after accepting it.
builder.Services.AddSingleton<ICourierEventStore, CourierEventStore>();

// Files a dispatch sends with every message. They are kept on disk, outside the database.
builder.Services.AddSingleton(settings.Attachments);
builder.Services.AddSingleton<AttachmentFiles>();

// The worker that feeds stored deliveries to the courier. It runs inside the API process;
// Clip:Worker:Enabled switches it off for an instance that should accept and not send.
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(settings.Worker);
builder.Services.AddSingleton<IDeliveryQueue, DeliveryQueue>();
builder.Services.AddSingleton<DomainGate>();
builder.Services.AddSingleton<DeliveryPump>();
builder.Services.AddSingleton<WorkerSignal>();
builder.Services.AddSingleton<WorkerHeartbeat>();
builder.Services.AddSingleton(settings.Health);
if (settings.Worker.Enabled)
    builder.Services.AddHostedService<DeliveryWorker>();

// Machine callers authenticate with a client key. The fallback policy makes every endpoint
// require an authenticated caller unless it says [AllowAnonymous], so a new endpoint is
// protected until someone decides otherwise.
//
// People are a second scheme, and an endpoint names the one it accepts: an operator's session
// submits no mail, and a machine's key opens no operator page.
builder.Services
    .AddAuthentication(ClientKeyAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, ClientKeyAuthenticationHandler>(
        ClientKeyAuthenticationHandler.SchemeName, null)
    .AddScheme<AuthenticationSchemeOptions, OperatorAuthenticationHandler>(
        OperatorAuthenticationHandler.SchemeName, null);
builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();

    // Signed in is not enough. The address has to be on one of the lists under
    // Clip:Operators, which are read on every request: an operator's for everything, an
    // operator's or a manager's for the mail itself.
    options.AddPolicy(OperatorAuthenticationHandler.Policy, policy => policy
        .AddAuthenticationSchemes(OperatorAuthenticationHandler.SchemeName)
        .RequireClaim(
            OperatorAuthenticationHandler.RoleClaim, OperatorAuthenticationHandler.OperatorRole));

    options.AddPolicy(OperatorAuthenticationHandler.StaffPolicy, policy => policy
        .AddAuthenticationSchemes(OperatorAuthenticationHandler.SchemeName)
        .RequireClaim(OperatorAuthenticationHandler.RoleClaim));
});

// Operators sign in through the SAML broker. The timeout bounds the one back-channel call a
// sign-in makes.
builder.Services.AddSingleton(settings.Operators);
builder.Services.AddHttpClient(TicketRedeemer.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(10));
builder.Services.AddSingleton<ITicketRedeemer, TicketRedeemer>();
builder.Services.AddSingleton<IOperatorReader, OperatorReader>();
builder.Services.AddSingleton<IOperatorActions, OperatorActions>();
builder.Services.AddSingleton<IClientKeyAdmin, ClientKeyAdmin>();
builder.Services.AddSingleton<IClientEditor, ClientEditor>();
builder.Services.AddSingleton<ShreddedMail>();

// Every error leaves as RFC 9457 problem details: unhandled exceptions through
// UseExceptionHandler, and bare status codes (a 404 for an unknown route) through
// UseStatusCodePages.
builder.Services.AddProblemDetails();
builder.Services.AddControllers();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

app.UseAuthentication();
app.UseAuthorization();

// Route templates carry no prefix. The deployment decides where the API is mounted (an IIS
// child application at /api, the Vite proxy in development), so the API never names its own
// mount point.
app.MapControllers();

app.Run();

/// <summary>
/// Declared so the test project can host the API in memory with WebApplicationFactory.
/// </summary>
public partial class Program;
