using System.Diagnostics;
using System.Text;

namespace OnCue.Web.Sounds;

public enum SoundTool
{
    YtDlp,
    Ffmpeg,
    Ffprobe,
}

/// <summary>How a tool run ended: its exit code and (the start of) what it printed.</summary>
public sealed record ToolRun(int ExitCode, string Output, string Error, bool TimedOut = false);

/// <summary>The programs the link import runs (a seam for the tests, which fake them).</summary>
public interface ISoundTools
{
    /// <summary>yt-dlp, ffmpeg and ffprobe were found.</summary>
    bool IsAvailable { get; }

    /// <summary>Runs a tool without a shell (arguments passed one by one) and kills it, children included, after <paramref name="timeout"/>.</summary>
    Task<ToolRun> RunAsync(SoundTool tool, IReadOnlyList<string> arguments, string workingDirectory, TimeSpan timeout, CancellationToken cancellationToken);
}

/// <summary>
/// The real programs, from <c>OnCue:Sounds:YtDlp</c> / <c>Ffmpeg</c> / <c>Ffprobe</c> (a path, or a name looked
/// up on PATH; the Docker image installs all three, DECISIONS §36).
/// </summary>
public sealed class ProcessSoundTools(IConfiguration configuration) : ISoundTools
{
    /// <summary>What is kept of a tool's output: enough for the JSON line and the error.</summary>
    private const int MaxOutputChars = 64 * 1024;

    private readonly Lazy<IReadOnlyDictionary<SoundTool, string?>> _paths = new(() => new Dictionary<SoundTool, string?>
    {
        [SoundTool.YtDlp] = Find(configuration["OnCue:Sounds:YtDlp"] ?? "yt-dlp"),
        [SoundTool.Ffmpeg] = Find(configuration["OnCue:Sounds:Ffmpeg"] ?? "ffmpeg"),
        [SoundTool.Ffprobe] = Find(configuration["OnCue:Sounds:Ffprobe"] ?? "ffprobe"),
    });

    public bool IsAvailable => _paths.Value.Values.All(p => p is not null);

    public async Task<ToolRun> RunAsync(SoundTool tool, IReadOnlyList<string> arguments, string workingDirectory, TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(_paths.Value[tool] ?? throw new InvalidOperationException($"{tool} is not installed."))
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = workingDirectory,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        // Python prints UTF-8 whatever the container's locale.
        start.Environment["PYTHONIOENCODING"] = "utf-8";
        start.Environment["PYTHONUTF8"] = "1";

        using var process = Process.Start(start) ?? throw new InvalidOperationException($"{tool} didn't start.");
        process.StandardInput.Close();
        var output = ReadCappedAsync(process.StandardOutput);
        var error = ReadCappedAsync(process.StandardError);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // It ended just now.
            }

            await process.WaitForExitAsync(CancellationToken.None);
            cancellationToken.ThrowIfCancellationRequested();
            return new ToolRun(-1, await output, await error, TimedOut: true);
        }

        return new ToolRun(process.ExitCode, await output, await error);
    }

    /// <summary>Reads a stream to its end and keeps the first <see cref="MaxOutputChars"/> characters.</summary>
    private static async Task<string> ReadCappedAsync(StreamReader reader)
    {
        var kept = new StringBuilder();
        var buffer = new char[4096];
        int read;
        while ((read = await reader.ReadAsync(buffer)) > 0)
        {
            if (kept.Length < MaxOutputChars)
            {
                kept.Append(buffer, 0, Math.Min(read, MaxOutputChars - kept.Length));
            }
        }

        return kept.ToString();
    }

    /// <summary>A rooted path that exists, or the first match on PATH; null when missing.</summary>
    private static string? Find(string name)
    {
        if (Path.IsPathRooted(name))
        {
            return File.Exists(name) ? name : null;
        }

        var names = OperatingSystem.IsWindows() && !Path.HasExtension(name) ? new[] { name + ".exe", name } : [name];
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var candidate in names)
            {
                var path = Path.Combine(folder.Trim('"'), candidate);
                if (File.Exists(path))
                {
                    return path;
                }
            }
        }

        return null;
    }
}
