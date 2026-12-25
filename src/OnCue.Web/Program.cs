using System.Threading.RateLimiting;
using OnCue.Web.Accounts;
using OnCue.Web.Components;
using OnCue.Web.Mail;
using OnCue.Web.Net;
using OnCue.Web.Proxy;
using OnCue.Web.Sounds;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveWebAssemblyComponents();

builder.AddOnCueClientAddress();
builder.Services.AddSingleton<IcsProxy>();
builder.AddOnCueMail();
builder.AddOnCueAccounts();
builder.AddOnCueSounds();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = (context, cancellationToken) =>
        new ValueTask(context.HttpContext.Response.WriteAsJsonAsync(new { error = "RateLimited" }, cancellationToken));
    options.AddPolicy(IcsProxyEndpoint.RateLimitPolicy, context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});

var app = builder.Build();
await app.MigrateOnCueDatabaseAsync();

if (app.Environment.IsDevelopment())
{
    app.UseWebAssemblyDebugging();
}
else
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
// API answers keep their own status (a 401 must not turn into the not-found page, or a POST into a 400).
app.Use((context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api") &&
        context.Features.Get<Microsoft.AspNetCore.Diagnostics.IStatusCodePagesFeature>() is { } pages)
    {
        pages.Enabled = false;
    }

    return next(context);
});
app.UseHttpsRedirection();
app.UseRateLimiter();
app.UseAuthentication();
app.UseCurrentSessions();
app.UseAuthorization();
app.UseAntiforgery();

app.MapIcsProxy();
app.MapOnCueAccounts();
app.MapSoundImport();
// For the host's health check (Fly.io, Docker): answers once the app runs and its database is migrated.
app.MapGet("/healthz", () => Results.Text("ok"));
app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveWebAssemblyRenderMode()
    .AddAdditionalAssemblies(typeof(OnCue.UI.Routes).Assembly);

app.Run();

/// <summary>Visible to the integration tests (WebApplicationFactory).</summary>
public partial class Program;
