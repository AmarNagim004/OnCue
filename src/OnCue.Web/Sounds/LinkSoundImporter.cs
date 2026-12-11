using System.Globalization;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using OnCue.Core.Alarms;
using OnCue.Web.Net;

namespace OnCue.Web.Sounds;

/// <summary>A link turned into an MP3 in a temporary folder, deleted on dispose.</summary>
public sealed class ImportedFile(string folder, string mp3, string title, double durationSeconds, string site) : IDisposable
{
    public string Mp3 { get; } = mp3;

    public string Title { get; } = title;

    public double DurationSeconds { get; } = durationSeconds;

    public string Site { get; } = site;

    public void Dispose() => LinkSoundImporter.TryDelete(folder);
}

/// <summary>Either an MP3 or why there is none.</summary>
public sealed record LinkImportOutcome(ImportedFile? File, SoundImportError? Error);

/// <summary>
/// Turns a link into an alarm sound (M27, DECISIONS §36): YouTube, SoundCloud and the other sites yt-dlp knows, or a
/// direct link to a sound or video file. yt-dlp fetches the best audio (its catch-all extractor off, so it never
/// opens an arbitrary page for the server), ffmpeg makes it an MP3 (local files only), at most
/// <see cref="SoundLimits.MaxDuration"/>. Links into private networks are refused before anything runs. A few
/// imports at a time; logs the site and the outcome, never the link.
/// </summary>
public sealed partial class LinkSoundImporter
{
    public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(3);

    /// <summary>The largest download a link may produce before conversion (an hour-long video's audio fits).</summary>
    public const long MaxDownloadBytes = 300L * 1024 * 1024;

    private static readonly string[] MediaExtensions =
        [".mp3", ".m4a", ".mp4", ".m4v", ".mov", ".aac", ".wav", ".ogg", ".oga", ".opus", ".webm", ".flac", ".weba"];

    private readonly ISoundTools _tools;
    private readonly IHostAddresses _hosts;
    private readonly IMediaDownloader _downloader;
    private readonly ILogger<LinkSoundImporter> _logger;
    private readonly SemaphoreSlim _gate;
    private readonly string _cache;
    private readonly IReadOnlyList<string> _extraArguments;

    public LinkSoundImporter(ISoundTools tools, IHostAddresses hosts, IMediaDownloader downloader, IConfiguration configuration,
        IHostEnvironment environment, ILogger<LinkSoundImporter> logger)
    {
        _tools = tools;
        _hosts = hosts;
        _downloader = downloader;
        _logger = logger;
        _gate = new SemaphoreSlim(Math.Max(1, configuration.GetValue("OnCue:Sounds:MaxConcurrent", 2)));
        var data = configuration["OnCue:DataDirectory"] is { Length: > 0 } configured ? configured : Path.Combine(environment.ContentRootPath, "App_Data");
        _cache = Path.Combine(data, "yt-dlp-cache");
        // For a server YouTube keeps refusing: e.g. ["--cookies", "/data/cookies.txt"] or ["--proxy", "…"] (docs/deploy.md).
        _extraArguments = configuration.GetSection("OnCue:Sounds:YtDlpArguments").Get<string[]>() ?? [];
    }

    public async Task<LinkImportOutcome> ImportAsync(string? link, CancellationToken cancellationToken)
    {
        if (!SoundImportApi.TryParseLink(link, out var uri) || !uri!.IsDefaultPort)
        {
            return Fail(SoundImportError.InvalidLink);
        }

        if (!_tools.IsAvailable)
        {
            return Fail(SoundImportError.NotAvailable);
        }

        var site = SoundImportApi.Site(uri);
        try
        {
            if (!await PublicHttp.IsPublicAsync(_hosts, uri.IdnHost, cancellationToken))
            {
                _logger.LogWarning("Sound import refused a non-public address for {Site}", site);
                return Fail(SoundImportError.Blocked);
            }
        }
        catch (SocketException)
        {
            return Fail(SoundImportError.Unsupported); // the host doesn't exist
        }

        if (!await _gate.WaitAsync(TimeSpan.Zero, cancellationToken))
        {
            return Fail(SoundImportError.Busy);
        }

        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "oncue-sounds", Guid.NewGuid().ToString("N"))).FullName;
        var keep = false;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(Timeout);
            var outcome = await ImportCoreAsync(uri, site, folder, limit.Token);
            keep = outcome.File is not null;
            _logger.LogInformation("Sound import from {Site}: {Outcome}", site, outcome.Error?.ToString() ?? "ok");
            return outcome;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogInformation("Sound import from {Site}: {Outcome}", site, SoundImportError.Timeout);
            return Fail(SoundImportError.Timeout);
        }
        finally
        {
            _gate.Release();
            if (!keep)
            {
                TryDelete(folder);
            }
        }
    }

    private async Task<LinkImportOutcome> ImportCoreAsync(Uri uri, string site, string folder, CancellationToken ct)
    {
        string source;
        string title;
        var extension = Path.GetExtension(uri.AbsolutePath).ToLowerInvariant();
        if (MediaExtensions.Contains(extension))
        {
            source = Path.Combine(folder, "source" + extension);
            if (await _downloader.DownloadAsync(uri, source, MaxDownloadBytes, ct) is { } error)
            {
                return Fail(error);
            }

            title = Uri.UnescapeDataString(Path.GetFileNameWithoutExtension(uri.AbsolutePath)).Replace('_', ' ').Trim();
        }
        else
        {
            var fetched = await FetchAsync(uri, folder, ct);
            if (fetched.Error is { } error)
            {
                return Fail(error);
            }

            (source, title) = (fetched.Path!, fetched.Title ?? "");
        }

        var probe = await ProbeAsync(source, folder, ct);
        if (probe is not { HasAudio: true })
        {
            return Fail(SoundImportError.NotAudio);
        }

        if (probe.Duration > SoundLimits.MaxDuration.TotalSeconds + 1)
        {
            return Fail(SoundImportError.TooLong);
        }

        var mp3 = Path.Combine(folder, "sound.mp3");
        var run = await _tools.RunAsync(SoundTool.Ffmpeg,
        [
            "-hide_banner", "-nostdin", "-loglevel", "error",
            // Local files only: a downloaded "song" that is really a playlist can't make ffmpeg fetch anything.
            "-protocol_whitelist", "file",
            "-i", source,
            "-map", "0:a:0", "-vn", "-sn", "-dn", "-map_metadata", "-1",
            "-t", SoundLimits.MaxDuration.TotalSeconds.ToString(CultureInfo.InvariantCulture),
            "-ac", "2", "-ar", "44100", "-c:a", "libmp3lame", "-b:a", "192k",
            "-f", "mp3", "-y", mp3,
        ], folder, Timeout, ct);
        if (run.TimedOut)
        {
            return Fail(SoundImportError.Timeout);
        }

        if (run.ExitCode != 0 || !File.Exists(mp3))
        {
            _logger.LogWarning("Sound import: ffmpeg ended with {ExitCode}: {Error}", run.ExitCode, Scrub(FirstLine(run.Error)));
            return Fail(SoundImportError.ConvertFailed);
        }

        if (new FileInfo(mp3).Length > SoundLimits.MaxBytes)
        {
            return Fail(SoundImportError.TooLarge);
        }

        var result = await ProbeAsync(mp3, folder, ct);
        var duration = result?.Duration is > 0 ? result.Duration.Value : probe.Duration ?? 0;
        return new LinkImportOutcome(new ImportedFile(folder, mp3, string.IsNullOrWhiteSpace(title) ? site : title, Math.Round(duration, 2), site), null);
    }

    /// <summary>yt-dlp: the best audio of the one video behind the link, unless it's live or longer than the limit.</summary>
    private async Task<(string? Path, string? Title, SoundImportError? Error)> FetchAsync(Uri uri, string folder, CancellationToken ct)
    {
        string[] arguments =
        [
            "--ignore-config", "--no-playlist", "--no-warnings", "--no-progress", "--no-mtime",
            // Only the sites yt-dlp knows; its catch-all extractor would open any page for the server.
            "--ies", "default,-generic",
            "--format", "bestaudio/best",
            "--max-filesize", (MaxDownloadBytes / (1024 * 1024)).ToString(CultureInfo.InvariantCulture) + "M",
            "--match-filter", "!is_live & duration <=? " + SoundLimits.MaxDuration.TotalSeconds.ToString(CultureInfo.InvariantCulture),
            "--socket-timeout", "20", "--retries", "2", "--fragment-retries", "2",
            "--cache-dir", _cache,
            "--output", Path.Combine(folder, "source.%(ext)s"),
            // Two marks: it passed the filter (not live, not too long), and where the file ended up.
            "--print", "after_filter:passed %(id)s",
            "--print", "after_move:%(.{title,duration,filepath})j",
            .. _extraArguments,
            "--", uri.AbsoluteUri,
        ];
        var run = await _tools.RunAsync(SoundTool.YtDlp, arguments, folder, Timeout, ct);
        if (run.TimedOut)
        {
            return (null, null, SoundImportError.Timeout);
        }

        if (run.ExitCode != 0)
        {
            var error = Classify(run.Error);
            _logger.LogInformation("Sound import: yt-dlp ended with {ExitCode} ({Error}): {Message}", run.ExitCode, error, Scrub(ErrorLine(run.Error)));
            return (null, null, error);
        }

        var lines = run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (!lines.Any(l => l.StartsWith("passed ", StringComparison.Ordinal)))
        {
            return (null, null, SoundImportError.TooLong); // the filter: live, or longer than the limit
        }

        foreach (var line in Enumerable.Reverse(lines).Where(l => l.StartsWith('{')))
        {
            try
            {
                using var json = JsonDocument.Parse(line);
                var root = json.RootElement;
                if (root.TryGetProperty("filepath", out var file) && file.GetString() is { } path && File.Exists(path)
                    && Path.GetFullPath(path).StartsWith(Path.GetFullPath(folder), StringComparison.Ordinal))
                {
                    return (path, root.TryGetProperty("title", out var title) ? title.GetString() : null, null);
                }
            }
            catch (JsonException)
            {
            }
        }

        // It passed the filter but nothing was kept: the file was over --max-filesize.
        return (null, null, SoundImportError.TooLarge);
    }

    private sealed record Probe(bool HasAudio, double? Duration);

    private async Task<Probe?> ProbeAsync(string file, string folder, CancellationToken ct)
    {
        var run = await _tools.RunAsync(SoundTool.Ffprobe,
            ["-v", "error", "-protocol_whitelist", "file", "-show_entries", "stream=codec_type:format=duration", "-of", "json", file],
            folder, TimeSpan.FromSeconds(30), ct);
        if (run.ExitCode != 0)
        {
            return null;
        }

        try
        {
            using var json = JsonDocument.Parse(run.Output);
            var audio = json.RootElement.TryGetProperty("streams", out var streams) && streams.ValueKind == JsonValueKind.Array
                && streams.EnumerateArray().Any(s => s.TryGetProperty("codec_type", out var type) && type.GetString() == "audio");
            double? duration = json.RootElement.TryGetProperty("format", out var format) && format.TryGetProperty("duration", out var d)
                && double.TryParse(d.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
                    ? seconds
                    : null;
            return new Probe(audio, duration);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>What a failed yt-dlp run means for the user.</summary>
    public static SoundImportError Classify(string error)
    {
        bool Has(string text) => error.Contains(text, StringComparison.OrdinalIgnoreCase);
        if (Has("larger than max-filesize"))
        {
            return SoundImportError.TooLarge;
        }

        if (Has("Unsupported URL") || Has("no suitable extractor"))
        {
            return SoundImportError.Unsupported;
        }

        // YouTube's "confirm you're not a bot" and its 403s for data-centre addresses.
        if (Has("not a bot") || Has("HTTP Error 429") || Has("Too Many Requests") || Has("rate-limit") || Has("rate limit") || Has("HTTP Error 403"))
        {
            return SoundImportError.Refused;
        }

        if (Has("live event") || Has("is live") || Has("live stream"))
        {
            return SoundImportError.TooLong;
        }

        if (Has("Private video") || Has("unavailable") || Has("has been removed") || Has("not available") || Has("confirm your age")
            || Has("members-only") || Has("HTTP Error 404") || Has("HTTP Error 410") || Has("copyright"))
        {
            return SoundImportError.Unavailable;
        }

        return SoundImportError.Failed;
    }

    private static string ErrorLine(string error) =>
        error.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("ERROR", StringComparison.Ordinal)) ?? FirstLine(error);

    private static string FirstLine(string text) => text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";

    /// <summary>Links out of a tool's message: they can carry tokens (private SoundCloud links), and links are never logged.</summary>
    public static string Scrub(string message)
    {
        var scrubbed = UrlPattern().Replace(message, "<link>");
        return scrubbed.Length > 300 ? scrubbed[..300] : scrubbed;
    }

    [GeneratedRegex(@"(?:https?|ftp|file)://\S+", RegexOptions.IgnoreCase)]
    private static partial Regex UrlPattern();

    private static LinkImportOutcome Fail(SoundImportError error) => new(null, error);

    internal static void TryDelete(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
