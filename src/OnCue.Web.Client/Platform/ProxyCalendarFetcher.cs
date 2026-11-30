using System.Net;
using System.Net.Http.Json;
using OnCue.Core.Calendars;
using OnCue.Core.Calendars.Sync;

namespace OnCue.Web.Client.Platform;

/// <summary>Browser fetcher: goes through the web host's /api/ics/fetch proxy (third-party feeds have no CORS).</summary>
internal sealed class ProxyCalendarFetcher(HttpClient http) : ICalendarFetcher
{
    public async Task<FetchResult> FetchAsync(FetchRequest request, CancellationToken cancellationToken = default)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, "api/ics/fetch")
        {
            // POST body, so the token never ends up in a URL, history entry or access log.
            Content = JsonContent.Create(new { url = request.Url.AbsoluteUri, etag = request.ETag, lastModified = request.LastModified }),
        };
        message.Headers.Add("X-OnCue-Proxy", "1");

        try
        {
            using var response = await http.SendAsync(message, cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotModified)
            {
                return new FetchResult(FetchStatus.NotModified, ETag: request.ETag, LastModified: request.LastModified);
            }

            if (response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                response.Headers.TryGetValues("X-OnCue-ETag", out var etags);
                response.Headers.TryGetValues("X-OnCue-Last-Modified", out var modified);
                return new FetchResult(FetchStatus.Ok, body, etags?.FirstOrDefault(), modified?.FirstOrDefault());
            }

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                return FetchResult.Fail(SyncError.ServerError);
            }

            var problem = await TryReadErrorAsync(response, cancellationToken);
            return FetchResult.Fail(problem);
        }
        catch (HttpRequestException)
        {
            return FetchResult.Fail(SyncError.Offline);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return FetchResult.Fail(SyncError.Timeout);
        }
    }

    private static async Task<SyncError> TryReadErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var payload = await response.Content.ReadFromJsonAsync<ErrorPayload>(cancellationToken);
            return Enum.TryParse<SyncError>(payload?.Error, out var error) ? error : SyncError.Unknown;
        }
        catch (Exception)
        {
            return SyncError.Unknown;
        }
    }

    private sealed record ErrorPayload(string? Error);
}
