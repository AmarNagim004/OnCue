using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using OnCue.Core.Accounts;
using OnCue.Core.Alarms;

namespace OnCue.UI.Services;

/// <summary>
/// Imports alarm sounds (M27, DECISIONS §36) into <see cref="SoundLibrary"/>. A picked file is read by
/// wwwroot/js/sounds.js in the web view (every head): an MP3 is kept as it is, the sound of a video is converted to
/// MP3 there, and only the MP3 crosses to .NET. A link goes to the OnCue server, which fetches and converts it.
/// </summary>
public sealed class SoundImporter(IJSRuntime js, SoundLibrary library, AccountService account) : IAsyncDisposable
{
    /// <summary>
    /// What the file picker offers: MIME types only, because Android hands them to its document picker as they are
    /// (MP3, M4A, MP4, MOV …; the web view decides what it can decode).
    /// </summary>
    public const string Accept = "audio/*,video/*";

    private Task<IJSObjectReference>? _module;

    private Task<IJSObjectReference> Module =>
        _module ??= js.InvokeAsync<IJSObjectReference>("import", "./_content/OnCue.UI/js/sounds.js").AsTask();

    /// <summary>Links are converted by the user's own server, so only when signed in.</summary>
    public bool CanImportLinks => account.IsSignedIn;

    /// <summary>
    /// Reads the file chosen in <paramref name="input"/> (an <c>&lt;input type=file&gt;</c>) and keeps it.
    /// <paramref name="progress"/> hears the conversion (0–1) when it's a video. Null when no file was chosen or the
    /// import was cancelled.
    /// </summary>
    /// <exception cref="SoundImportException">Why the file can't be used.</exception>
    public async Task<CustomSound?> ImportFileAsync(ElementReference input, Action<double> progress, string fallbackName, CancellationToken ct)
    {
        var module = await Module;
        using var callback = DotNetObjectReference.Create(new ProgressCallback(progress));
        PreparedSound prepared;
        await using (ct.Register(() => _ = CancelAsync(module)))
        {
            prepared = await module.InvokeAsync<PreparedSound>("prepare", CancellationToken.None, input, callback,
                SoundLimits.MaxInputBytes, SoundLimits.MaxBytes, SoundLimits.MaxDuration.TotalSeconds, SoundLimits.MaxConvertDuration.TotalSeconds);
        }

        if (!prepared.Ok)
        {
            if (string.IsNullOrEmpty(prepared.Error) || prepared.Error == "Cancelled" || ct.IsCancellationRequested)
            {
                return null;
            }

            throw new SoundImportException(Enum.TryParse<SoundImportError>(prepared.Error, out var error) ? error : SoundImportError.ConvertFailed);
        }

        ct.ThrowIfCancellationRequested();
        await using var reference = await module.InvokeAsync<IJSStreamReference>("takePrepared", ct);
        await using var stream = await reference.OpenReadStreamAsync(SoundLimits.MaxBytes, ct);
        var origin = prepared.Origin == nameof(SoundOrigin.Video) ? SoundOrigin.Video : SoundOrigin.File;
        return await library.AddAsync(prepared.Name, stream, prepared.Duration, origin, source: null, fallbackName, ct);
    }

    /// <summary>Has the OnCue server turn a link into an MP3 and keeps it.</summary>
    /// <exception cref="SoundImportException">Why the link can't be used.</exception>
    public async Task<CustomSound> ImportLinkAsync(string? text, string fallbackName, CancellationToken ct)
    {
        if (!SoundImportApi.TryParseLink(text, out var uri))
        {
            throw new SoundImportException(SoundImportError.InvalidLink);
        }

        var imported = await account.ImportSoundAsync(uri!.AbsoluteUri, ct);
        using var stream = new MemoryStream(imported.Mp3, writable: false);
        return await library.AddAsync(imported.Title, stream, imported.DurationSeconds, SoundOrigin.Link,
            imported.Source ?? SoundImportApi.Site(uri), fallbackName, ct);
    }

    private static async Task CancelAsync(IJSObjectReference module)
    {
        try
        {
            await module.InvokeVoidAsync("cancel");
        }
        catch (Exception ex) when (ex is JSException or JSDisconnectedException or ObjectDisposedException or TaskCanceledException)
        {
            // The page is gone: nothing left to cancel.
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_module is { IsCompletedSuccessfully: true })
        {
            try
            {
                await _module.Result.DisposeAsync();
            }
            catch (JSDisconnectedException)
            {
            }
        }
    }

    private sealed record PreparedSound(bool Ok, string? Error, string? Name, double Duration, string? Origin);

    private sealed class ProgressCallback(Action<double> progress)
    {
        [JSInvokable]
        public void OnImportProgress(double fraction) => progress(Math.Clamp(fraction, 0, 1));
    }
}
