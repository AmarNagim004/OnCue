using System.Reflection;
using OnCue.Core.Abstractions;

namespace OnCue.Services;

/// <summary>
/// Native apps keep bearer tokens in the Keychain / Keystore. Google sign-in runs in the system browser
/// (ASWebAuthenticationSession on iOS, a Custom Tab on Android), which Google allows and which shares no cookies
/// with the app; the server sends the result back to <c>oncue://auth</c>.
/// </summary>
internal sealed class MauiAccountPlatform : IAccountPlatform
{
    public const string CallbackUrl = "oncue://auth";

    private static readonly Uri? BuildServer = ReadBuildServer();

    public bool UsesCookies => false;

    public Uri? DefaultServer => BuildServer;

    public bool CanChangeServer => true;

    public async Task<IReadOnlyDictionary<string, string>?> OpenSignInAsync(Uri url, CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await MainThread.InvokeOnMainThreadAsync(() => WebAuthenticator.Default.AuthenticateAsync(new WebAuthenticatorOptions
            {
                Url = url,
                CallbackUrl = new Uri(CallbackUrl),
                PrefersEphemeralWebBrowserSession = false, // keeps the person signed in to Google in the browser
            }));
            return result.Properties.ToDictionary(p => p.Key, p => p.Value);
        }
        catch (TaskCanceledException)
        {
            return null; // closed the browser sheet
        }
    }

    private static Uri? ReadBuildServer()
    {
        var value = typeof(MauiAccountPlatform).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "OnCue.ServerUrl")?.Value;
        return Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? uri : null;
    }
}
