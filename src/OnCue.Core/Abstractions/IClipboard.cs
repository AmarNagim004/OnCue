namespace OnCue.Core.Abstractions;

/// <summary>Clipboard access for "paste your calendar link". Only read on an explicit user tap (iOS shows a paste prompt).</summary>
public interface IClipboard
{
    /// <summary>Whether there is text, without reading it (no privacy prompt). Web: always true (unknown).</summary>
    Task<bool> HasTextAsync();

    Task<string?> GetTextAsync();
}
