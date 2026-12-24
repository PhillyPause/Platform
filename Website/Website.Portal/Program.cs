using ManyHands.Data;
using Syncfusion.Blazor;
using Microsoft.AspNetCore.HttpOverrides;
using Website.Portal;
using Website.Portal.Act;
using Website.Portal.Components;
using Website.Portal.Feeds;
using Website.Portal.Volunteer;
using Website.Content;

var builder = WebApplication.CreateBuilder(args);

// Telemetry and health checks (Platform.ServiceDefaults). Under the Aspire
// AppHost, logs, traces and metrics stream to its dashboard; in production no
// OTLP endpoint is set, so nothing is sent anywhere.
builder.AddServiceDefaults();

// Static server rendering everywhere, except the organizers' app under /team,
// which runs interactive on the server (TeamApp): Syncfusion's grids and
// layout need a live connection. Visitors never open one.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents()
    .AddInteractiveWebAssemblyComponents();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddSyncfusionBlazor();

// The SYNCFUSION_LICENSE_KEY environment variable, never committed: the
// machine's own locally (the AppHost passes it on), an App Platform secret in
// production. Without it the components work and show a trial banner.
if (builder.Configuration["SYNCFUSION_LICENSE_KEY"] is { Length: > 0 } syncfusionKey)
    Syncfusion.Licensing.SyncfusionLicenseProvider.RegisterLicense(syncfusionKey);

// Content is read and rendered once, at startup. A request never touches the
// disk or the Markdown parser (PLAN.md 2.3).
var contentRoot = Path.Combine(AppContext.BaseDirectory, "Content");
builder.Services.AddSingleton(new ContentStore(contentRoot));

// The action centre (/act): the officials directory, read once like the
// content, and its address lookup and drafting help, each off until an
// environment configures it. It needs no database; with ManyHands on it
// also keeps a log of who contacted whom (Docs/Website/ACT.md).
builder.Services.AddAct(builder.Configuration, contentRoot);

// ManyHands, the volunteer system, is off unless ManyHands:Enabled is set.
// Off, nothing of it is registered and the site needs no database; the home
// page never touches one either way (Docs/ManyHands/MANYHANDS.md).
var manyHandsEnabled = builder.Configuration.IsManyHandsEnabled();
if (manyHandsEnabled)
{
    builder.Services.AddManyHands(builder.Configuration);
    builder.Services.Configure<ManyHands.Data.Email.EmailOptions>(email => email.Features[Rally.Slug] = Rally.Email);
    builder.Services.AddSingleton<FormThrottle>();
    builder.Services.AddSingleton<SignInCodeAttempts>();
    builder.Services.AddSingleton<CheckInLinks>();
    builder.Services.AddSingleton<AdminBootstrap>();
    builder.Services.AddSingleton<Microsoft.AspNetCore.Authorization.IAuthorizationHandler, TeamRoleHandler>();
}

// Registered either way, so the volunteer pages' [Authorize] has something to
// answer to. Nothing issues the cookie unless a volunteer signs in, and with
// ManyHands off nobody can.
builder.Services.AddVolunteerSession(builder.Environment.IsDevelopment());

// App Platform terminates TLS and fronts this container, so without honouring
// X-Forwarded-Proto every request looks like plain HTTP and the redirect below
// loops. The container is reachable only through the platform router, so
// trusting the immediate proxy is right. A reader's own address comes from
// Cloudflare's header instead (FormThrottle.ClientAddress).
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

// A year, the length scanners and the preload list look for. Subdomains are
// left out: mail.phillypause.org and the rest serve no web pages of ours.
builder.Services.AddHsts(options => options.MaxAge = TimeSpan.FromDays(365));
builder.Services.AddSingleton(TimeProvider.System);

var app = builder.Build();

if (manyHandsEnabled)
{
    // Before the first request, and fatal on failure: one instance, so
    // nothing else can be migrating at the same time.
    app.Services.MigrateManyHands();
}

// First, so everything after it sees the scheme the reader used. HSTS is only
// sent on HTTPS, so behind the proxy it is never sent until this has run.
app.UseForwardedHeaders();

if (app.Environment.IsDevelopment())
{
    app.UseWebAssemblyDebugging();
}
else
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

// Only in production: locally the site runs on plain HTTP by default, and
// redirecting with no HTTPS port bound just logs a warning on every request.
if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);

// After the status-code pages, so a gated path renders the ordinary 404.
app.UseManyHandsGate(manyHandsEnabled);

app.UseAuthentication();

// A signed-in page carries the reader's name in the account bar. Nothing may
// keep a copy of it — not Cloudflare, not a shared proxy — or the next reader
// would be greeted as someone else.
app.Use((context, next) =>
{
    if (context.User.VolunteerId() is not null)
        context.Response.Headers.CacheControl = "no-store, private";
    return next();
});

app.UseAuthorization();
app.UseAntiforgery();

app.MapStaticAssets();
app.MapDefaultEndpoints();
app.MapSecurityTxt();
app.MapSitemap();
app.MapEventsFeed();

if (manyHandsEnabled)
{
    app.MapVolunteerEndpoints();
    app.MapTeamEndpoints();
}
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddInteractiveWebAssemblyRenderMode()
    .AddAdditionalAssemblies(typeof(Website.Client._Imports).Assembly);

app.Run();

/// <summary>Exposed so tests can drive the real pipeline.</summary>
public partial class Program;
