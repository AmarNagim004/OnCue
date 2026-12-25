namespace OnCue.Core.Abstractions;

/// <summary>How this head talks to the OnCue server (DECISIONS §23).</summary>
public interface IAccountPlatform
{
    /// <summary>
    /// Web: the app is served by the server itself and signs in with its HttpOnly cookie. Native apps keep bearer
    /// tokens in the secure store.
    /// </summary>
    bool UsesCookies { get; }

    /// <summary>The server to use when the person hasn't picked one: the web's own origin, or the build's default (may be null).</summary>
    Uri? DefaultServer { get; }

    /// <summary>Native apps let the person type a server address; the web always uses its own origin.</summary>
    bool CanChangeServer { get; }

    /// <summary>
    /// Opens <paramref name="url"/> for a Google sign-in. Native: the system browser sheet, returning the parameters
    /// of the <c>oncue://auth</c> callback (null when cancelled). Web: navigates the page away, so it never returns.
    /// </summary>
    Task<IReadOnlyDictionary<string, string>?> OpenSignInAsync(Uri url, CancellationToken cancellationToken = default);

    /// <summary>Web: someone signed in or out in this tab. The browser's other tabs load OnCue again.</summary>
    Task AccountChangedAsync() => Task.CompletedTask;

    /// <summary>Web: another tab signed this browser out or in with another account, so this tab loads OnCue again.</summary>
    Task RestartAsync() => Task.CompletedTask;
}
