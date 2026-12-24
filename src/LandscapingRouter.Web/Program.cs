using LandscapingRouter.Application;
using LandscapingRouter.Infrastructure;
using LandscapingRouter.Web.Components;
using Microsoft.Extensions.Options;


//CreateBuilder part of ASP.NET Core
var builder = WebApplication.CreateBuilder(args);

// In the Development environment, ASP.NET Core automatically finds framework files such as blazor.web.js.
// Our environments are called Demo and Private, so we switch that on ourselves.
// (A published site, for example on Azure, already has these files inside wwwroot, so this does nothing there.)
if (!builder.Environment.IsDevelopment())
{
    builder.WebHost.UseStaticWebAssets();
}

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddInfrastructure(builder.Configuration);

// Edits to a stop's time and notes on the Day plan page. One per browser session, never saved to the database.
builder.Services.AddScoped<VisitEdits>();

// Editing on the Employees page is behind a passphrase. Security note: the passphrase and the contact message are
// read from configuration (the Azure application settings Employees__EditPassphrase and Employees__ContactMessage)
// and are never written in the code. With no passphrase set, editing stays locked for everyone.
builder.Services.Configure<EmployeeOptions>(builder.Configuration.GetSection("Employees"));
builder.Services.AddSingleton<GlobalEditAttempts>();
builder.Services.AddScoped(sp =>
{
    var clock = sp.GetRequiredService<TimeProvider>();
    var passphrase = sp.GetRequiredService<IOptions<EmployeeOptions>>().Value.EditPassphrase;

    // Five wrong tries in one browser session are free, then each further one doubles the wait (30 seconds up to 10 minutes).
    var session = new AttemptLimiter(clock, freeAttempts: 5, baseDelay: TimeSpan.FromSeconds(30), maxDelay: TimeSpan.FromMinutes(10));
    return new EditGate(passphrase, clock, session, sp.GetRequiredService<GlobalEditAttempts>().Limiter);
});

// A simple "is the app running?" check for the deployment pipeline to call after each release.
builder.Services.AddHealthChecks();

var app = builder.Build();

// Creates the database (and, in Demo mode only, wipes and seeds it).
await app.Services.InitializeDatabaseAsync();

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseHttpsRedirection();

// Basic hardening headers for every response.
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";                          // browser must trust the declared file type
    context.Response.Headers["X-Frame-Options"] = "DENY";                                    // other sites cannot embed this one (clickjacking)
    context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";         // share less about where visitors came from
    await next();
});

app.UseAntiforgery();
app.MapStaticAssets();

// GET /health answers 200 with the single word "Healthy". It is public on purpose and says nothing else:
// no database names, settings or version numbers. (The database is created before the app starts listening,
// so if it cannot be reached the app never starts and this URL does not answer at all.)
app.MapHealthChecks("/health");

app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.Run();
