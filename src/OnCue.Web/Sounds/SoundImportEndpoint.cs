using System.Globalization;
using System.Threading.RateLimiting;
using OnCue.Core.Accounts;
using OnCue.Core.Alarms;
using OnCue.Web.Accounts;
using OnCue.Web.Net;

namespace OnCue.Web.Sounds;

/// <summary>
/// <c>POST /api/sounds/import</c> (M27, DECISIONS §36): a signed-in device sends a link and gets the MP3 back, with
/// its title, length and site in headers (<see cref="SoundImportApi"/>). Errors are <see cref="SoundImportError"/>
/// names. Nothing is kept on the server.
/// </summary>
public static class SoundImportEndpoint
{
    public const string RateLimitPolicy = "sound-import";

    public static WebApplicationBuilder AddOnCueSounds(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        services.AddSingleton<IHostAddresses, DnsHostAddresses>();
        services.AddSingleton<IMediaDownloader, PublicMediaDownloader>();
        services.AddSingleton<ISoundTools, ProcessSoundTools>();
        services.AddSingleton<LinkSoundImporter>();

        // Imports per address per hour: each one makes the server fetch and convert a video.
        var perHour = builder.Configuration.GetValue("OnCue:Sounds:ImportsPerHour", 30);
        services.AddRateLimiter(options =>
            options.AddPolicy(RateLimitPolicy, context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = perHour, Window = TimeSpan.FromHours(1), QueueLimit = 0 })));
        return builder;
    }

    public static IEndpointRouteBuilder MapSoundImport(this IEndpointRouteBuilder app)
    {
        app.MapPost("/" + SoundImportApi.Path, async (SoundImportRequest request, LinkSoundImporter importer, HttpContext context) =>
            {
                var outcome = await importer.ImportAsync(request.Url, context.RequestAborted);
                return outcome.File is { } file
                    ? new Mp3Result(file)
                    : Results.Json(new ApiError { Error = (outcome.Error ?? SoundImportError.Failed).ToString() }, statusCode: StatusFor(outcome.Error));
            })
            .RequireAuthorization()
            .AddEndpointFilter(ApiHeaderFilter.Instance)
            .RequireRateLimiting(RateLimitPolicy)
            .DisableAntiforgery();
        return app;
    }

    private static int StatusFor(SoundImportError? error) => error switch
    {
        SoundImportError.InvalidLink or SoundImportError.Blocked => StatusCodes.Status400BadRequest,
        SoundImportError.TooLarge => StatusCodes.Status413PayloadTooLarge,
        SoundImportError.Busy => StatusCodes.Status429TooManyRequests,
        SoundImportError.NotAvailable => StatusCodes.Status501NotImplemented,
        SoundImportError.Timeout => StatusCodes.Status504GatewayTimeout,
        SoundImportError.TooLong or SoundImportError.Unsupported or SoundImportError.Unavailable or SoundImportError.NotAudio
            => StatusCodes.Status422UnprocessableEntity,
        _ => StatusCodes.Status502BadGateway,
    };

    /// <summary>The MP3, streamed from its temporary folder, which goes afterwards.</summary>
    private sealed class Mp3Result(ImportedFile file) : IResult
    {
        public async Task ExecuteAsync(HttpContext httpContext)
        {
            using (file)
            {
                var response = httpContext.Response;
                response.ContentType = "audio/mpeg";
                response.Headers.CacheControl = "no-store";
                var title = file.Title.Length > 200 ? file.Title[..200] : file.Title;
                response.Headers[SoundImportApi.TitleHeader] = Uri.EscapeDataString(title);
                response.Headers[SoundImportApi.DurationHeader] = file.DurationSeconds.ToString("0.##", CultureInfo.InvariantCulture);
                response.Headers[SoundImportApi.SourceHeader] = file.Site;
                response.ContentLength = new FileInfo(file.Mp3).Length;
                await response.SendFileAsync(file.Mp3, httpContext.RequestAborted);
            }
        }
    }
}
