using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace OnCue.Core.Calendars.Sync;

/// <summary>
/// Direct HTTP fetch with conditional requests (ETag / Last-Modified), a size cap and a timeout.
/// Used on mobile; the web uses a proxy-backed fetcher instead.
/// </summary>
public sealed class HttpCalendarFetcher(HttpClient http) : ICalendarFetcher
{
    public const long MaxBytes = 5 * 1024 * 1024;

    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    public async Task<FetchResult> FetchAsync(FetchRequest request, CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);

        using var message = new HttpRequestMessage(HttpMethod.Get, request.Url);
        message.Headers.Accept.ParseAdd("text/calendar, text/plain;q=0.8, */*;q=0.5");
        if (request.ETag is not null && EntityTagHeaderValue.TryParse(request.ETag, out var etag))
        {
            message.Headers.IfNoneMatch.Add(etag);
        }

        if (request.LastModified is not null && DateTimeOffset.TryParse(request.LastModified, out var lastModified))
        {
            message.Headers.IfModifiedSince = lastModified;
        }

        try
        {
            using var response = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotModified)
            {
                return new FetchResult(FetchStatus.NotModified, ETag: request.ETag, LastModified: request.LastModified);
            }

            if (!response.IsSuccessStatusCode)
            {
                return FetchResult.Fail(MapStatus(response.StatusCode));
            }

            if (response.Content.Headers.ContentLength > MaxBytes)
            {
                return FetchResult.Fail(SyncError.TooLarge);
            }

            var body = await ReadCappedAsync(response.Content, timeout.Token).ConfigureAwait(false);
            if (body is null)
            {
                return FetchResult.Fail(SyncError.TooLarge);
            }

            if (!body.Contains("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase))
            {
                return FetchResult.Fail(SyncError.NotACalendar);
            }

            return new FetchResult(FetchStatus.Ok, body,
                response.Headers.ETag?.ToString(),
                response.Content.Headers.LastModified?.ToString("R"));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return FetchResult.Fail(SyncError.Timeout);
        }
        catch (HttpRequestException)
        {
            return FetchResult.Fail(SyncError.Offline);
        }
    }

    public static SyncError MapStatus(HttpStatusCode status) => status switch
    {
        HttpStatusCode.NotFound or HttpStatusCode.Gone => SyncError.NotFound,
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => SyncError.Unauthorized,
        HttpStatusCode.RequestEntityTooLarge => SyncError.TooLarge,
        >= HttpStatusCode.InternalServerError => SyncError.ServerError,
        _ => SyncError.Unknown,
    };

    /// <summary>Reads at most <see cref="MaxBytes"/>; returns null when the body is larger.</summary>
    public static async Task<string?> ReadCappedAsync(HttpContent content, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > MaxBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        var charset = content.Headers.ContentType?.CharSet;
        Encoding encoding;
        try
        {
            encoding = string.IsNullOrEmpty(charset) ? Encoding.UTF8 : Encoding.GetEncoding(charset.Trim('"'));
        }
        catch (ArgumentException)
        {
            encoding = Encoding.UTF8;
        }

        return encoding.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }
}
