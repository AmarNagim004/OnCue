using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace OnCue.Web.Accounts;

public static class AccountSetup
{
    /// <summary>Identity on SQLite, bearer tokens for the apps, a cookie for the web, optional Google, sync storage.</summary>
    public static WebApplicationBuilder AddOnCueAccounts(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        var section = builder.Configuration.GetSection("OnCue");
        services.Configure<AccountOptions>(section);
        var dataDirectory = section["DataDirectory"] is { Length: > 0 } configured
            ? configured
            : Path.Combine(builder.Environment.ContentRootPath, "App_Data");
        Directory.CreateDirectory(dataDirectory);

        services.TryAddTimeProvider();
        services.AddAuthorization();
        services.AddMemoryCache();

        // Keys that protect cookies, tokens and stored calendar links: kept on the volume so restarts keep everyone signed in.
        services.AddDataProtection()
            .SetApplicationName("OnCue")
            .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(dataDirectory, "keys")));

        var connection = builder.Configuration.GetConnectionString("OnCue") ?? $"Data Source={Path.Combine(dataDirectory, "oncue.db")}";
        services.AddDbContext<OnCueDb>(o => o.UseSqlite(connection));

        services.AddIdentityApiEndpoints<OnCueUser>(o =>
            {
                o.User.RequireUniqueEmail = true;
                o.Password.RequiredLength = 8;
                o.Password.RequireDigit = false;
                o.Password.RequireLowercase = false;
                o.Password.RequireUppercase = false;
                o.Password.RequireNonAlphanumeric = false;
                o.Password.RequiredUniqueChars = 1;
                o.Lockout.AllowedForNewUsers = true;
                o.Lockout.MaxFailedAccessAttempts = 5;
                o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                o.SignIn.RequireConfirmedEmail = false; // asked, not required: see DECISIONS §41
                o.Tokens.PasswordResetTokenProvider = PasswordResetTokenProvider.ProviderName;
            })
            .AddEntityFrameworkStores<OnCueDb>()
            .AddTokenProvider<PasswordResetTokenProvider>(PasswordResetTokenProvider.ProviderName);
        services.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = AccountMails.ConfirmLifetime);

        services.AddSingleton<AccountMails>();
        services.AddHostedService<AccountMailWorker>();

        services.Configure<BearerTokenOptions>(IdentityConstants.BearerScheme, o =>
        {
            o.BearerTokenExpiration = TimeSpan.FromHours(1);
            o.RefreshTokenExpiration = TimeSpan.FromDays(180); // a phone that's offline for months stays signed in
        });

        services.ConfigureApplicationCookie(o =>
        {
            o.Cookie.Name = "oncue.auth";
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = SameSiteMode.Lax;
            o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            o.ExpireTimeSpan = TimeSpan.FromDays(180);
            o.SlidingExpiration = true;
            // An API: answer 401/403 instead of redirecting to a login page.
            o.Events.OnRedirectToLogin = c =>
            {
                c.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            };
            o.Events.OnRedirectToAccessDenied = c =>
            {
                c.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            };
        });

        var google = builder.Configuration.GetSection("Authentication:Google");
        if (!string.IsNullOrEmpty(google["ClientId"]) && !string.IsNullOrEmpty(google["ClientSecret"]))
        {
            services.AddAuthentication().AddGoogle(AuthEndpoints.GoogleScheme, o =>
            {
                o.ClientId = google["ClientId"]!;
                o.ClientSecret = google["ClientSecret"]!;
                o.SignInScheme = IdentityConstants.ExternalScheme;
                o.Scope.Add("email");
            });
        }

        // Sign-in attempts per address per minute (on top of the lockout after 5 wrong passwords).
        var perMinute = section.GetValue("AuthRequestsPerMinute", 20);
        services.AddRateLimiter(options =>
            options.AddPolicy(AuthEndpoints.RateLimitPolicy, context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = perMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 })));

        return builder;
    }

    /// <summary>Creates or upgrades the database (migrations) before the first request.</summary>
    public static async Task MigrateOnCueDatabaseAsync(this WebApplication app)
    {
        using var scope = app.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<OnCueDb>().Database.MigrateAsync();
    }

    public static void MapOnCueAccounts(this WebApplication app)
    {
        app.MapAuthApi();
        app.MapSyncApi();
    }

    private static void TryAddTimeProvider(this IServiceCollection services)
    {
        if (!services.Any(d => d.ServiceType == typeof(TimeProvider)))
        {
            services.AddSingleton(TimeProvider.System);
        }
    }
}
