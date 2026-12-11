using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using OnCue.Core.Accounts;
using OnCue.Core.Alarms;
using OnCue.Web.Net;
using OnCue.Web.Sounds;

namespace OnCue.Web.Tests;

/// <summary>
/// M27: a signed-in device turns a link into an alarm sound through its server. yt-dlp, ffmpeg, ffprobe, DNS and
/// direct downloads are faked (no network in tests); the endpoint, the importer's rules and the client's error
/// mapping are real.
/// </summary>
public sealed class SoundImportTests : IDisposable
{
    private const string Password = "correct horse battery";
    private static readonly byte[] FakeMp3 = [.. "ID3"u8, 3, 0, 0, 0, 0, 0, 0, 0xFF, 0xFB, 0x90, 0x64, 1, 2, 3, 4];

    private readonly FakeTools _tools = new();
    private readonly FakeHosts _hosts = new();
    private readonly FakeDownloader _downloader = new();
    private readonly ServerFixture _server;

    public SoundImportTests()
    {
        _server = new ServerFixture(services: s =>
        {
            s.AddSingleton<ISoundTools>(_tools);
            s.AddSingleton<IHostAddresses>(_hosts);
            s.AddSingleton<IMediaDownloader>(_downloader);
        });
    }

    public void Dispose() => _server.Dispose();

    private async Task<TestDevice> SignedInAsync()
    {
        var phone = new TestDevice(_server, cookies: false);
        await phone.Account.StartAsync();
        await phone.Account.SignInAsync($"sounds-{Guid.NewGuid():N}@example.test", Password, register: true);
        return phone;
    }

    [Fact]
    public async Task A_YouTube_link_comes_back_as_an_mp3_with_its_title_length_and_site()
    {
        using var phone = await SignedInAsync();

        var sound = await phone.Account.ImportSoundAsync("Listen to this: https://youtu.be/abc123 so good", TestContext.Current.CancellationToken);

        Assert.Equal(FakeMp3, sound.Mp3);
        Assert.Equal("Morning song – live (remix)", sound.Title);
        Assert.Equal(187.5, sound.DurationSeconds, 1);
        Assert.Equal("youtube.com", sound.Source);

        var ytdlp = Assert.Single(_tools.Runs, r => r.Tool == SoundTool.YtDlp).Arguments;
        Assert.Equal("default,-generic", ytdlp[ytdlp.IndexOf("--ies") + 1]); // never the catch-all extractor
        Assert.Contains("--no-playlist", ytdlp);
        Assert.Equal(new[] { "--", "https://youtu.be/abc123" }, ytdlp.Skip(ytdlp.Count - 2)); // the link can't pass for an option
        var ffmpeg = Assert.Single(_tools.Runs, r => r.Tool == SoundTool.Ffmpeg).Arguments;
        Assert.Equal("file", ffmpeg[ffmpeg.IndexOf("-protocol_whitelist") + 1]);
        Assert.Empty(_downloader.Requested);
    }

    [Fact]
    public async Task A_direct_link_to_a_file_is_downloaded_without_yt_dlp()
    {
        using var phone = await SignedInAsync();

        var sound = await phone.Account.ImportSoundAsync("https://cdn.example.com/sounds/Rooster_call.m4a", TestContext.Current.CancellationToken);

        Assert.Equal("Rooster call", sound.Title);
        Assert.Equal("cdn.example.com", sound.Source);
        Assert.Single(_downloader.Requested);
        Assert.DoesNotContain(_tools.Runs, r => r.Tool == SoundTool.YtDlp);
    }

    [Fact]
    public async Task A_link_into_a_private_network_is_refused_before_anything_runs()
    {
        using var phone = await SignedInAsync();
        _hosts.Private.Add("router.example.com");

        var error = await Assert.ThrowsAsync<SoundImportException>(() =>
            phone.Account.ImportSoundAsync("https://router.example.com/admin.mp3", TestContext.Current.CancellationToken));

        Assert.Equal(SoundImportError.Blocked, error.Error);
        Assert.Empty(_tools.Runs);
        Assert.Empty(_downloader.Requested);
    }

    [Theory]
    [InlineData("ERROR: [youtube] abc123: Sign in to confirm you’re not a bot. Use --cookies-from-browser", SoundImportError.Refused)]
    [InlineData("ERROR: [youtube] abc123: Video unavailable. This video is private", SoundImportError.Unavailable)]
    [InlineData("ERROR: Unsupported URL: https://example.com/page", SoundImportError.Unsupported)]
    [InlineData("ERROR: [soundcloud] 123: HTTP Error 404: Not Found", SoundImportError.Unavailable)]
    [InlineData("ERROR: something else broke", SoundImportError.Failed)]
    public async Task What_yt_dlp_says_reaches_the_phone_as_a_reason(string message, SoundImportError expected)
    {
        using var phone = await SignedInAsync();
        _tools.YtDlpError = message;

        var error = await Assert.ThrowsAsync<SoundImportException>(() =>
            phone.Account.ImportSoundAsync("https://www.youtube.com/watch?v=abc123", TestContext.Current.CancellationToken));

        Assert.Equal(expected, error.Error);
    }

    [Fact]
    public async Task A_live_stream_or_a_video_over_the_limit_is_too_long()
    {
        using var phone = await SignedInAsync();
        _tools.Filtered = true;

        var error = await Assert.ThrowsAsync<SoundImportException>(() =>
            phone.Account.ImportSoundAsync("https://www.youtube.com/watch?v=long", TestContext.Current.CancellationToken));

        Assert.Equal(SoundImportError.TooLong, error.Error);
        Assert.DoesNotContain(_tools.Runs, r => r.Tool == SoundTool.Ffmpeg);
    }

    [Fact]
    public async Task A_file_with_no_sound_in_it_is_not_audio()
    {
        using var phone = await SignedInAsync();
        _tools.HasAudio = false;

        var error = await Assert.ThrowsAsync<SoundImportException>(() =>
            phone.Account.ImportSoundAsync("https://soundcloud.com/someone/a-track", TestContext.Current.CancellationToken));

        Assert.Equal(SoundImportError.NotAudio, error.Error);
    }

    [Fact]
    public async Task A_server_without_the_tools_says_so()
    {
        using var phone = await SignedInAsync();
        _tools.IsAvailable = false;

        var error = await Assert.ThrowsAsync<SoundImportException>(() =>
            phone.Account.ImportSoundAsync("https://soundcloud.com/someone/a-track", TestContext.Current.CancellationToken));

        Assert.Equal(SoundImportError.NotAvailable, error.Error);
    }

    [Fact]
    public async Task Only_signed_in_devices_may_import_and_only_web_links()
    {
        using var http = _server.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/" + SoundImportApi.Path)
        {
            Content = JsonContent.Create(new { url = "https://youtu.be/abc123" }),
        };
        request.Headers.Add(AccountApi.ApiHeader, "1");
        using var anonymous = await http.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Empty(_tools.Runs);

        using var phone = await SignedInAsync();
        var notALink = await Assert.ThrowsAsync<SoundImportException>(() =>
            phone.Account.ImportSoundAsync("file:///etc/passwd", TestContext.Current.CancellationToken));
        Assert.Equal(SoundImportError.InvalidLink, notALink.Error);
        var otherPort = await Assert.ThrowsAsync<SoundImportException>(() =>
            phone.Account.ImportSoundAsync("https://example.com:8443/a.mp3", TestContext.Current.CancellationToken));
        Assert.Equal(SoundImportError.InvalidLink, otherPort.Error);
    }

    [Fact]
    public void Tool_messages_lose_their_links_before_they_are_logged()
    {
        var scrubbed = LinkSoundImporter.Scrub("ERROR: Unsupported URL: https://soundcloud.com/x/secret-token-123?si=abc");

        Assert.DoesNotContain("secret-token", scrubbed);
        Assert.Contains("<link>", scrubbed);
    }

    private sealed class FakeHosts : IHostAddresses
    {
        public HashSet<string> Private { get; } = [];

        public Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken) =>
            Task.FromResult(Private.Contains(host) ? new[] { IPAddress.Parse("192.168.1.1") } : [IPAddress.Parse("93.184.215.14")]);
    }

    private sealed class FakeDownloader : IMediaDownloader
    {
        public List<Uri> Requested { get; } = [];

        public async Task<SoundImportError?> DownloadAsync(Uri uri, string path, long maxBytes, CancellationToken cancellationToken)
        {
            Requested.Add(uri);
            await File.WriteAllBytesAsync(path, [0, 0, 0, 24, .. "ftypM4A "u8], cancellationToken);
            return null;
        }
    }

    /// <summary>yt-dlp, ffprobe and ffmpeg as scripts: they write the files the real ones would.</summary>
    private sealed class FakeTools : ISoundTools
    {
        public List<(SoundTool Tool, List<string> Arguments)> Runs { get; } = [];

        public bool IsAvailable { get; set; } = true;

        public string? YtDlpError { get; set; }

        public bool Filtered { get; set; }

        public bool HasAudio { get; set; } = true;

        public async Task<ToolRun> RunAsync(SoundTool tool, IReadOnlyList<string> arguments, string workingDirectory, TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            Runs.Add((tool, arguments.ToList()));
            switch (tool)
            {
                case SoundTool.YtDlp:
                    if (YtDlpError is not null)
                    {
                        return new ToolRun(1, "", YtDlpError);
                    }

                    if (Filtered)
                    {
                        return new ToolRun(0, "", "");
                    }

                    var file = arguments[arguments.ToList().IndexOf("--output") + 1].Replace("%(ext)s", "webm");
                    await File.WriteAllBytesAsync(file, [0x1A, 0x45, 0xDF, 0xA3], cancellationToken);
                    var json = JsonSerializer.Serialize(new { title = "Morning song – live (remix)", duration = 187.5, filepath = file });
                    return new ToolRun(0, $"passed abc123\n{json}\n", "");

                case SoundTool.Ffprobe:
                    var streams = HasAudio ? "[{\"codec_type\":\"audio\"}]" : "[{\"codec_type\":\"video\"}]";
                    return new ToolRun(0, $"{{\"streams\":{streams},\"format\":{{\"duration\":\"187.500000\"}}}}", "");

                default:
                    await File.WriteAllBytesAsync(arguments[^1], FakeMp3, cancellationToken);
                    return new ToolRun(0, "", "");
            }
        }
    }
}
