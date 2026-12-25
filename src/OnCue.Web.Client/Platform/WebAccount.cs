using Microsoft.JSInterop;
using OnCue.Core.Abstractions;

namespace OnCue.Web.Client.Platform;

/// <summary>
/// The web app is served by the OnCue server itself: it signs in with the server's HttpOnly cookie (never a token
/// in script-readable storage) and always uses its own origin. Google sign-in is a full-page round trip.
/// </summary>
internal sealed class WebAccountPlatform(IJSRuntime js, StorageModule module, Uri origin) : IAccountPlatform
{
    public bool UsesCookies => true;

    public Uri? DefaultServer => origin;

    public bool CanChangeServer => false;

    public async Task<IReadOnlyDictionary<string, string>?> OpenSignInAsync(Uri url, CancellationToken cancellationToken = default)
    {
        await js.InvokeVoidAsync("location.assign", cancellationToken, url.AbsoluteUri);
        // The page is leaving; keep the caller's spinner up until it's gone.
        await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
        return null;
    }

    public async Task AccountChangedAsync() => await (await module.Get()).InvokeVoidAsync("restartOtherTabs");

    public async Task RestartAsync() => await (await module.Get()).InvokeVoidAsync("restart");
}
