using System.Net;
using OnCue.Core.Alarms;
using OnCue.Web.Net;

namespace OnCue.Web.Sounds;

/// <summary>Downloads a direct link to a sound or video file (a seam for the tests).</summary>
public interface IMediaDownloader
{
    /// <summary>Saves the file at <paramref name="uri"/> to <paramref name="path"/>; null when it worked, otherwise why not.</summary>
    Task<SoundImportError?> DownloadAsync(Uri uri, string path, long maxBytes, CancellationToken cancellationToken);
}

/// <summary>
/// Direct links (<c>https://example.com/song.mp3</c>) are fetched here rather than by yt-dlp, whose catch-all
/// extractor is switched off (it would open any web page for the server). Public addresses only, redirects checked
/// one by one (<see cref="PublicHttp"/>), a size cap, web pages refused.
/// </summary>
public sealed class PublicMediaDownloader : IMediaDownloader, IDisposable
{
    private const int MaxRedirects = 3;
    private readonly HttpClient _http;

    public PublicMediaDownloader()
    {
        _http = new HttpClient(PublicHttp.CreateHandler()) { Timeout = Timeout.InfiniteTimeSpan };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("OnCue-SoundImport/1.0");
    }

    public async Task<SoundImportError?> DownloadAsync(Uri uri, string path, long maxBytes, CancellationToken cancellationToken)
    {
        try
        {
            var current = uri;
            for (var hop = 0; hop <= MaxRedirects; hop++)
            {
                using var response = await _http.GetAsync(current, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location)
                {
                    var next = location.IsAbsoluteUri ? location : new Uri(current, location);
                    if (next.Scheme is not ("http" or "https") || !next.IsDefaultPort || !string.IsNullOrEmpty(next.UserInfo))
                    {
                        return SoundImportError.Blocked;
                    }

                    current = next;
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                {
                    return response.StatusCode switch
                    {
                        HttpStatusCode.TooManyRequests => SoundImportError.Refused,
                        HttpStatusCode.NotFound or HttpStatusCode.Gone or HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized => SoundImportError.Unavailable,
                        _ => SoundImportError.Failed,
                    };
                }

                if (response.Content.Headers.ContentType?.MediaType is { } type
                    && (type.StartsWith("text/", StringComparison.OrdinalIgnoreCase) || type.Contains("html", StringComparison.OrdinalIgnoreCase)))
                {
                    return SoundImportError.Unsupported; // a page, not a file
                }

                if (response.Content.Headers.ContentLength > maxBytes)
                {
                    return SoundImportError.TooLarge;
                }

                await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
                await using var target = File.Create(path);
                var buffer = new byte[81920];
                long total = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    total += read;
                    if (total > maxBytes)
                    {
                        return SoundImportError.TooLarge;
                    }

                    await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                }

                return null;
            }

            return SoundImportError.Failed; // too many redirects
        }
        catch (HttpRequestException ex) when (ex.InnerException is BlockedAddressException)
        {
            return SoundImportError.Blocked;
        }
        catch (BlockedAddressException)
        {
            return SoundImportError.Blocked;
        }
        catch (HttpRequestException)
        {
            return SoundImportError.Unavailable;
        }
    }

    public void Dispose() => _http.Dispose();
}
