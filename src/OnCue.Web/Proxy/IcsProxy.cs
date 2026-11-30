using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using OnCue.Core.Calendars;
using OnCue.Core.Calendars.Sync;
using OnCue.Core.Net;
using OnCue.Core.Security;

namespace OnCue.Web.Proxy;

public sealed record IcsProxyRequest(string? Url, string? ETag, string? LastModified);

/// <summary>
/// Fetches third-party ICS feeds for the browser (they don't send CORS headers).
/// SSRF-hardened: http/https on 80/443 only; every resolved address must be public, and the socket connects
/// to the address that was checked (no DNS-rebinding window); redirects are followed by hand and re-checked.
/// 10 s timeout, 5 MB cap. Logs host, status and size only: never the URL, path or token.
/// </summary>
public sealed class IcsProxy : IDisposable
{
    public const int MaxRedirects = 3;
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly HttpClient _http;
    private readonly ILogger<IcsProxy> _logger;

    public IcsProxy(ILogger<IcsProxy> logger)
    {
        _logger = logger;
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false,
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(5),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectCallback = ConnectToPublicAddressAsync,
        };
        _http = new HttpClient(handler) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("OnCue-CalendarProxy/1.0");
    }

    public async Task<IResult> HandleAsync(IcsProxyRequest request, CancellationToken cancellationToken)
    {
        if (SubscriptionUrl.TryNormalize(request.Url, out var uri) != UrlProblem.None)
        {
            return Problem(SyncError.Blocked, StatusCodes.Status400BadRequest);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        var host = uri!.IdnHost;

        try
        {
            for (var hop = 0; hop <= MaxRedirects; hop++)
            {
                using var message = new HttpRequestMessage(HttpMethod.Get, uri);
                message.Headers.Accept.ParseAdd("text/calendar, text/plain;q=0.8, */*;q=0.5");
                if (hop == 0 && request.ETag is not null && EntityTagHeaderValue.TryParse(request.ETag, out var etag))
                {
                    message.Headers.IfNoneMatch.Add(etag);
                }

                if (hop == 0 && request.LastModified is not null && DateTimeOffset.TryParse(request.LastModified, out var since))
                {
                    message.Headers.IfModifiedSince = since;
                }

                using var response = await _http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token);

                if (IsRedirect(response.StatusCode))
                {
                    var location = response.Headers.Location;
                    if (location is null)
                    {
                        return Problem(SyncError.ServerError, StatusCodes.Status502BadGateway);
                    }

                    var next = location.IsAbsoluteUri ? location : new Uri(uri, location);
                    if (SubscriptionUrl.TryNormalize(next.AbsoluteUri, out var nextUri) != UrlProblem.None)
                    {
                        return Problem(SyncError.Blocked, StatusCodes.Status400BadRequest);
                    }

                    uri = nextUri!;
                    continue;
                }

                _logger.LogInformation("ICS proxy {Host} → {Status}", host, (int)response.StatusCode);

                if (response.StatusCode == HttpStatusCode.NotModified)
                {
                    return Results.StatusCode(StatusCodes.Status304NotModified);
                }

                if (!response.IsSuccessStatusCode)
                {
                    return Problem(HttpCalendarFetcher.MapStatus(response.StatusCode), StatusCodes.Status502BadGateway);
                }

                if (response.Content.Headers.ContentLength > HttpCalendarFetcher.MaxBytes)
                {
                    return Problem(SyncError.TooLarge, StatusCodes.Status502BadGateway);
                }

                var body = await HttpCalendarFetcher.ReadCappedAsync(response.Content, timeout.Token);
                if (body is null)
                {
                    return Problem(SyncError.TooLarge, StatusCodes.Status502BadGateway);
                }

                if (!body.Contains("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase))
                {
                    return Problem(SyncError.NotACalendar, StatusCodes.Status502BadGateway);
                }

                _logger.LogInformation("ICS proxy {Host} served {Bytes} bytes", host, body.Length);
                return new CalendarResult(body, response.Headers.ETag?.ToString(), response.Content.Headers.LastModified?.ToString("R"));
            }

            return Problem(SyncError.ServerError, StatusCodes.Status502BadGateway);
        }
        catch (BlockedAddressException)
        {
            _logger.LogWarning("ICS proxy blocked a non-public address for {Host}", host);
            return Problem(SyncError.Blocked, StatusCodes.Status400BadRequest);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Problem(SyncError.Timeout, StatusCodes.Status504GatewayTimeout);
        }
        catch (HttpRequestException ex) when (ex.InnerException is BlockedAddressException)
        {
            _logger.LogWarning("ICS proxy blocked a non-public address for {Host}", host);
            return Problem(SyncError.Blocked, StatusCodes.Status400BadRequest);
        }
        catch (HttpRequestException)
        {
            return Problem(SyncError.Offline, StatusCodes.Status502BadGateway);
        }
    }

    private static bool IsRedirect(HttpStatusCode status) =>
        status is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

    private static IResult Problem(SyncError error, int status) =>
        Results.Json(new { error = error.ToString() }, statusCode: status);

    /// <summary>Resolves the host, refuses non-public addresses, and connects to the address it checked.</summary>
    private static async ValueTask<Stream> ConnectToPublicAddressAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var endpoint = context.DnsEndPoint;
        IPAddress[] addresses = IPAddress.TryParse(endpoint.Host, out var literal)
            ? [literal]
            : await Dns.GetHostAddressesAsync(endpoint.Host, cancellationToken);

        if (addresses.Length == 0 || addresses.Any(a => !AddressPolicy.IsPublic(a)))
        {
            throw new BlockedAddressException();
        }

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, endpoint.Port, cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    public void Dispose() => _http.Dispose();

    private sealed class BlockedAddressException : Exception;

    /// <summary>200 with the calendar body; validators passed back in custom headers.</summary>
    private sealed class CalendarResult(string body, string? etag, string? lastModified) : IResult
    {
        public async Task ExecuteAsync(HttpContext httpContext)
        {
            var response = httpContext.Response;
            response.ContentType = "text/calendar; charset=utf-8";
            response.Headers.CacheControl = "no-store";
            if (etag is not null)
            {
                response.Headers["X-OnCue-ETag"] = etag;
            }

            if (lastModified is not null)
            {
                response.Headers["X-OnCue-Last-Modified"] = lastModified;
            }

            await response.WriteAsync(body);
        }
    }
}

public static class IcsProxyEndpoint
{
    public const string RequiredHeader = "X-OnCue-Proxy";
    public const string RateLimitPolicy = "ics-proxy";

    public static IEndpointRouteBuilder MapIcsProxy(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/ics/fetch", async (HttpContext context, IcsProxyRequest request, IcsProxy proxy) =>
            {
                // A custom header forces a CORS preflight, which we never answer: other sites can't use this proxy.
                if (!context.Request.Headers.ContainsKey(RequiredHeader))
                {
                    // JSON body, so the status-code-pages middleware leaves the 403 alone.
                    return Results.Json(new { error = "Forbidden" }, statusCode: StatusCodes.Status403Forbidden);
                }

                return await proxy.HandleAsync(request, context.RequestAborted);
            })
            .RequireRateLimiting(RateLimitPolicy)
            .DisableAntiforgery();

        return app;
    }

    /// <summary>Never put the URL in logs: also used to scrub request logging if it's ever enabled.</summary>
    public static string Describe(string? url) => SafeUrl.Masked(url);
}
