using Microsoft.JSInterop;
using OnCue.Core.Abstractions;
using OnCue.Core.Alarms;

namespace OnCue.Web.Client.Platform;

/// <summary>Imported alarm sounds in the browser (M27): MP3 blobs in IndexedDB (wwwroot/js/soundstore.js).</summary>
internal sealed class WebSoundFileStore(IJSRuntime js) : ISoundFileStore
{
    private Task<IJSObjectReference>? _module;

    private Task<IJSObjectReference> Module() => _module ??= js.InvokeAsync<IJSObjectReference>("import", "./js/soundstore.js").AsTask();

    public async Task SaveAsync(Guid id, byte[] mp3, CancellationToken cancellationToken = default) =>
        await (await Module()).InvokeVoidAsync("put", cancellationToken, id.ToString("N"), mp3);

    public async Task DeleteAsync(Guid id) => await (await Module()).InvokeVoidAsync("remove", id.ToString("N"));

    public async Task<bool> ExistsAsync(Guid id) => await (await Module()).InvokeAsync<bool>("exists", id.ToString("N"));

    /// <summary>A URL the page can play a sound key from: an imported sound's blob, or the bundled file.</summary>
    public async Task<string> UrlAsync(string key)
    {
        if (AlarmSounds.TryCustomId(key, out var id))
        {
            try
            {
                if (await (await Module()).InvokeAsync<string?>("url", id.ToString("N")) is { } url)
                {
                    return url;
                }
            }
            catch (JSException)
            {
                // IndexedDB unavailable (private mode): the default sound.
            }
        }

        return "sounds/" + AlarmSounds.FileName(key);
    }
}
