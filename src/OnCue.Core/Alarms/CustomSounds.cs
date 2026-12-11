using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using OnCue.Core.Abstractions;
using OnCue.Core.Storage;

namespace OnCue.Core.Alarms;

/// <summary>Where an imported sound came from.</summary>
public enum SoundOrigin
{
    /// <summary>An audio file: an MP3 kept as it was, or another format (M4A, WAV) converted to MP3 in the app.</summary>
    File,

    /// <summary>The sound of a video (MP4, MOV), converted to MP3 in the app.</summary>
    Video,

    /// <summary>A link (YouTube, SoundCloud, a file on the web), converted to MP3 by the OnCue server.</summary>
    Link,
}

/// <summary>
/// An alarm sound the user imported (M27, DECISIONS §36). Alarms refer to it as <c>custom:{id}</c>
/// (<see cref="AlarmSounds.CustomKey"/>). Device-local: the MP3 lives in <see cref="ISoundFileStore"/>, and a device
/// without it rings the default sound.
/// </summary>
public sealed record CustomSound
{
    public required Guid Id { get; init; }

    public required string Name { get; init; }

    public double DurationSeconds { get; init; }

    public long Bytes { get; init; }

    public SoundOrigin Origin { get; init; }

    /// <summary>Link imports: the site it came from ("youtube.com"). Never the link itself.</summary>
    public string? Source { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }

    [JsonIgnore]
    public string Key => AlarmSounds.CustomKey(Id);
}

/// <summary>Limits on imported sounds (the server's link import uses the same).</summary>
public static class SoundLimits
{
    /// <summary>Longest sound kept: an alarm loops its sound, so a song is plenty.</summary>
    public static readonly TimeSpan MaxDuration = TimeSpan.FromMinutes(20);

    /// <summary>
    /// Longest video (or non-MP3 audio) converted on the device: the conversion decodes all of it into memory first
    /// (about 10 MB a minute), which phones only manage up to a point. Links have <see cref="MaxDuration"/>.
    /// </summary>
    public static readonly TimeSpan MaxConvertDuration = TimeSpan.FromMinutes(10);

    /// <summary>Largest MP3 kept (20 minutes at 256 kbps).</summary>
    public const long MaxBytes = 40L * 1024 * 1024;

    /// <summary>Largest file picked for conversion (a phone video of ten minutes fits).</summary>
    public const long MaxInputBytes = 600L * 1024 * 1024;

    public const int MaxNameLength = 80;
}

/// <summary>Why an import failed. The names are also the server's error codes for link imports.</summary>
public enum SoundImportError
{
    /// <summary>The file or the result is bigger than <see cref="SoundLimits"/> allow.</summary>
    TooLarge,

    /// <summary>Longer than <see cref="SoundLimits.MaxDuration"/> (or, converted here, <see cref="SoundLimits.MaxConvertDuration"/>), or a live stream.</summary>
    TooLong,

    /// <summary>No sound in it that this device can read.</summary>
    NotAudio,

    /// <summary>Reading or converting the file failed (out of memory, a codec the phone lacks).</summary>
    ConvertFailed,

    /// <summary>The sound couldn't be stored on this device.</summary>
    SaveFailed,

    /// <summary>Links are converted by the OnCue server: sign in first.</summary>
    NotSignedIn,

    /// <summary>The server couldn't be reached.</summary>
    Offline,

    /// <summary>Not a web link.</summary>
    InvalidLink,

    /// <summary>The link points into a private network.</summary>
    Blocked,

    /// <summary>No video or sound found behind the link (or a site the converter doesn't know).</summary>
    Unsupported,

    /// <summary>Private, removed, age- or region-restricted.</summary>
    Unavailable,

    /// <summary>The site refused the server (YouTube's "confirm you're not a bot" for data-centre addresses).</summary>
    Refused,

    /// <summary>This server has no converter (yt-dlp and ffmpeg missing).</summary>
    NotAvailable,

    /// <summary>Too many imports right now or this hour.</summary>
    Busy,

    Timeout,

    Failed,
}

public sealed class SoundImportException(SoundImportError error, Exception? inner = null)
    : Exception($"Sound import failed: {error}", inner)
{
    public SoundImportError Error { get; } = error;
}

/// <summary>A link turned into an MP3 by the server.</summary>
public sealed record ImportedSound(byte[] Mp3, string Title, double DurationSeconds, string? Source);

/// <summary>The link import API, shared by the server and the apps.</summary>
public static class SoundImportApi
{
    public const string Path = "api/sounds/import";

    /// <summary>The title, percent-encoded (headers are ASCII).</summary>
    public const string TitleHeader = "X-OnCue-Sound-Title";

    /// <summary>Seconds, invariant culture.</summary>
    public const string DurationHeader = "X-OnCue-Sound-Duration";

    /// <summary>The site, e.g. "youtube.com".</summary>
    public const string SourceHeader = "X-OnCue-Sound-Source";

    /// <summary>
    /// A link worth sending to the server: an absolute http(s) URL without spaces, at most 2,000 characters. Text
    /// around it (a shared "Check this out: https://…") is dropped.
    /// </summary>
    public static bool TryParseLink(string? text, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var candidate = text.Trim();
        var start = candidate.IndexOf("http", StringComparison.OrdinalIgnoreCase);
        if (start > 0)
        {
            candidate = candidate[start..];
        }

        var end = candidate.IndexOfAny([' ', '\n', '\r', '\t']);
        if (end > 0)
        {
            candidate = candidate[..end];
        }

        if (candidate.Length > 2000
            || !Uri.TryCreate(candidate, UriKind.Absolute, out var parsed)
            || (parsed.Scheme != Uri.UriSchemeHttps && parsed.Scheme != Uri.UriSchemeHttp)
            || string.IsNullOrEmpty(parsed.Host)
            || !string.IsNullOrEmpty(parsed.UserInfo))
        {
            return false;
        }

        uri = parsed;
        return true;
    }

    /// <summary>"youtube.com" for "https://www.youtube.com/watch?v=…", "soundcloud.com" for "m.soundcloud.com".</summary>
    public static string Site(Uri uri)
    {
        var host = uri.IdnHost.ToLowerInvariant();
        foreach (var prefix in new[] { "www.", "m.", "music.", "on." })
        {
            if (host.StartsWith(prefix, StringComparison.Ordinal) && host.Count(c => c == '.') >= 2)
            {
                host = host[prefix.Length..];
                break;
            }
        }

        return host == "youtu.be" ? "youtube.com" : host;
    }
}

/// <summary>
/// The sounds imported on this device (M27): their names and lengths in the device-local <c>sounds</c> collection
/// (deliberately not in <c>SyncCollections</c>: the MP3s don't travel), their files in <see cref="ISoundFileStore"/>.
/// </summary>
public sealed class SoundLibrary(IKeyValueStore storage, ISoundFileStore files, TimeProvider clock)
{
    public const string Collection = "sounds";

    private readonly SemaphoreSlim _gate = new(1, 1);
    private List<CustomSound>? _sounds;

    /// <summary>A sound was added, renamed or deleted.</summary>
    public event Action? Changed;

    /// <summary>Oldest first (the order they were imported in).</summary>
    public IReadOnlyList<CustomSound> All => _sounds ?? [];

    public CustomSound? Find(string? key) =>
        AlarmSounds.TryCustomId(key, out var id) ? All.FirstOrDefault(s => s.Id == id) : null;

    public async Task EnsureLoadedAsync()
    {
        if (_sounds is not null)
        {
            return;
        }

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            _sounds ??= await LoadAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Keeps an MP3 as a new sound. <paramref name="name"/> is cleaned up (one line, at most
    /// <see cref="SoundLimits.MaxNameLength"/> characters; <paramref name="fallbackName"/> when empty).
    /// </summary>
    public async Task<CustomSound> AddAsync(string? name, Stream mp3, double durationSeconds, SoundOrigin origin,
        string? source = null, string fallbackName = "Sound", CancellationToken cancellationToken = default)
    {
        if (durationSeconds > SoundLimits.MaxDuration.TotalSeconds + 1)
        {
            throw new SoundImportException(SoundImportError.TooLong);
        }

        var bytes = await ReadCappedAsync(mp3, cancellationToken).ConfigureAwait(false);
        if (!Mp3.LooksLikeMp3(bytes))
        {
            throw new SoundImportException(SoundImportError.NotAudio);
        }

        await EnsureLoadedAsync().ConfigureAwait(false);
        var id = Guid.NewGuid();
        try
        {
            await files.SaveAsync(id, bytes, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not SoundImportException)
        {
            await TryDeleteFilesAsync(id).ConfigureAwait(false);
            throw new SoundImportException(SoundImportError.SaveFailed, ex);
        }

        var now = clock.GetUtcNow();
        var sound = new CustomSound
        {
            Id = id,
            Name = CleanName(name, fallbackName),
            DurationSeconds = Math.Max(0, Math.Round(durationSeconds, 1)),
            Bytes = bytes.Length,
            Origin = origin,
            Source = string.IsNullOrWhiteSpace(source) ? null : source.Trim(),
            CreatedAt = now,
            UpdatedAt = now,
        };

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await WriteAsync(sound).ConfigureAwait(false);
            _sounds = [.. _sounds ?? [], sound];
        }
        finally
        {
            _gate.Release();
        }

        Changed?.Invoke();
        return sound;
    }

    public async Task RenameAsync(Guid id, string? name)
    {
        await EnsureLoadedAsync().ConfigureAwait(false);
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_sounds!.FirstOrDefault(s => s.Id == id) is not { } sound)
            {
                return;
            }

            var cleaned = CleanName(name, sound.Name);
            if (cleaned == sound.Name)
            {
                return;
            }

            var renamed = sound with { Name = cleaned, UpdatedAt = clock.GetUtcNow() };
            await WriteAsync(renamed).ConfigureAwait(false);
            _sounds = _sounds!.Select(s => s.Id == id ? renamed : s).ToList();
        }
        finally
        {
            _gate.Release();
        }

        Changed?.Invoke();
    }

    /// <summary>
    /// Deletes the sound and its files. Alarms that use it keep the key and ring the default sound (as on a device
    /// that never had it).
    /// </summary>
    public async Task DeleteAsync(Guid id)
    {
        await EnsureLoadedAsync().ConfigureAwait(false);
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await TryDeleteFilesAsync(id).ConfigureAwait(false);
            await storage.WriteAsync(Collection, [], [id.ToString("N")]).ConfigureAwait(false);
            _sounds = _sounds!.Where(s => s.Id != id).ToList();
        }
        finally
        {
            _gate.Release();
        }

        Changed?.Invoke();
    }

    /// <summary>One line, no control characters, at most <see cref="SoundLimits.MaxNameLength"/> characters.</summary>
    public static string CleanName(string? name, string fallback)
    {
        var text = new StringBuilder();
        var space = false;
        foreach (var ch in (name ?? "").Trim())
        {
            if (char.IsWhiteSpace(ch) || char.IsControl(ch))
            {
                space = text.Length > 0;
                continue;
            }

            if (space)
            {
                text.Append(' ');
                space = false;
            }

            text.Append(ch);
        }

        var result = text.ToString();
        if (result.Length > SoundLimits.MaxNameLength)
        {
            result = result[..(SoundLimits.MaxNameLength - 1)].TrimEnd() + "…";
        }

        return result.Length > 0 ? result : (string.IsNullOrWhiteSpace(fallback) ? "Sound" : fallback.Trim());
    }

    private static async Task<byte[]> ReadCappedAsync(Stream stream, CancellationToken cancellationToken)
    {
        if (stream.CanSeek && stream.Length - stream.Position > SoundLimits.MaxBytes)
        {
            throw new SoundImportException(SoundImportError.TooLarge);
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > SoundLimits.MaxBytes)
            {
                throw new SoundImportException(SoundImportError.TooLarge);
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private async Task TryDeleteFilesAsync(Guid id)
    {
        try
        {
            await files.DeleteAsync(id).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A file that can't go now is left behind; the sound itself is gone.
        }
    }

    private Task WriteAsync(CustomSound sound) =>
        storage.WriteAsync(Collection, [new(sound.Id.ToString("N"), JsonSerializer.Serialize(sound, CoreJson.Default.CustomSound))], []);

    private async Task<List<CustomSound>> LoadAsync()
    {
        var docs = await storage.GetAllAsync(Collection).ConfigureAwait(false);
        var list = new List<CustomSound>(docs.Count);
        foreach (var json in docs)
        {
            try
            {
                if (JsonSerializer.Deserialize(json, CoreJson.Default.CustomSound) is { } sound)
                {
                    list.Add(sound);
                }
            }
            catch (JsonException)
            {
                // A damaged entry is skipped.
            }
        }

        return list.OrderBy(s => s.CreatedAt).ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}

/// <summary>
/// Recognises MP3 data: two MPEG audio frames in a row (the first one's length, worked out from its header, lands on
/// the second), after an ID3 tag if there is one. One header alone isn't enough: in PCM or video data the same few
/// bits turn up by chance. wwwroot/js/sounds.js does the same before deciding a file can be kept as it is.
/// </summary>
public static class Mp3
{
    /// <summary>How far into the audio the first frame is looked for.</summary>
    private const int SearchBytes = 8192;

    // kbps by [version is MPEG-1 ? 0 : 1][layer 1–3 - 1][index].
    private static readonly int[][][] Bitrates =
    [
        [
            [0, 32, 64, 96, 128, 160, 192, 224, 256, 288, 320, 352, 384, 416, 448],
            [0, 32, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 384],
            [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320],
        ],
        [
            [0, 32, 48, 56, 64, 80, 96, 112, 128, 144, 160, 176, 192, 224, 256],
            [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160],
            [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160],
        ],
    ];

    public static bool LooksLikeMp3(ReadOnlySpan<byte> data)
    {
        var start = Id3Length(data);
        if (start >= data.Length)
        {
            return false;
        }

        var audio = data[start..];
        var limit = Math.Min(audio.Length - 4, SearchBytes);
        for (var i = 0; i <= limit; i++)
        {
            var length = FrameLength(audio, i);
            if (length > 0 && i + length + 4 <= audio.Length && FrameLength(audio, i + length) > 0
                && audio[i + 1] >> 1 == audio[i + length + 1] >> 1 // same version and layer
                && (audio[i + 2] & 0x0C) == (audio[i + length + 2] & 0x0C)) // same sample rate
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The size of an ID3v2 tag at the start (header, body and footer), 0 when there is none.</summary>
    public static int Id3Length(ReadOnlySpan<byte> data)
    {
        if (data.Length < 10 || data[0] != (byte)'I' || data[1] != (byte)'D' || data[2] != (byte)'3')
        {
            return 0;
        }

        var size = ((data[6] & 0x7F) << 21) | ((data[7] & 0x7F) << 14) | ((data[8] & 0x7F) << 7) | (data[9] & 0x7F);
        return 10 + size + ((data[5] & 0x10) != 0 ? 10 : 0);
    }

    /// <summary>The length of the MPEG audio frame whose header starts at <paramref name="i"/>; 0 when it isn't one.</summary>
    public static int FrameLength(ReadOnlySpan<byte> data, int i)
    {
        if (i < 0 || i + 4 > data.Length || data[i] != 0xFF || (data[i + 1] & 0xE0) != 0xE0)
        {
            return 0;
        }

        var version = (data[i + 1] >> 3) & 3; // 3 = MPEG-1, 2 = MPEG-2, 0 = MPEG-2.5, 1 = reserved
        var layer = (data[i + 1] >> 1) & 3;   // 1 = III, 2 = II, 3 = I, 0 = reserved
        var bitrateIndex = data[i + 2] >> 4;
        var rateIndex = (data[i + 2] >> 2) & 3;
        if (version == 1 || layer == 0 || bitrateIndex is 0 or 15 || rateIndex == 3)
        {
            return 0;
        }

        var layerNumber = 4 - layer;
        var bitrate = Bitrates[version == 3 ? 0 : 1][layerNumber - 1][bitrateIndex] * 1000;
        var sampleRate = new[] { 44100, 48000, 32000 }[rateIndex] >> (version == 3 ? 0 : version == 2 ? 1 : 2);
        var padding = (data[i + 2] >> 1) & 1;
        return layerNumber switch
        {
            1 => (12 * bitrate / sampleRate + padding) * 4,
            3 when version != 3 => 72 * bitrate / sampleRate + padding,
            _ => 144 * bitrate / sampleRate + padding,
        };
    }
}
