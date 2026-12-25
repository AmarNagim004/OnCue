using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization.Metadata;
using OnCue.Core.Alarms;

namespace OnCue.Core.Accounts;

public enum AccountErrorKind
{
    /// <summary>The server couldn't be reached (offline, wrong address, server down).</summary>
    Network,

    /// <summary>Signed out on the server, or the tokens expired: sign in again.</summary>
    Unauthorized,

    /// <summary>Wrong email or password.</summary>
    InvalidCredentials,

    /// <summary>Too many attempts: the account is locked for a while.</summary>
    LockedOut,

    /// <summary>An account with this email already exists.</summary>
    EmailTaken,

    /// <summary>The password doesn't meet the rules (at least 8 characters).</summary>
    WeakPassword,

    InvalidEmail,

    /// <summary>The server only accepts listed email addresses.</summary>
    NotAllowed,

    /// <summary>Too many requests from here.</summary>
    RateLimited,

    /// <summary>A link from a mail that expired, was used already, or isn't complete.</summary>
    LinkExpired,

    /// <summary>A Google sign-in was cancelled or failed.</summary>
    Google,

    /// <summary>A Google account whose email already has a password account (connect it from Settings instead).</summary>
    GoogleEmailInUse,

    Server,
}

public sealed class AccountException(AccountErrorKind kind, string? code = null)
    : Exception($"Account request failed: {kind}{(code is null ? "" : $" ({code})")}")
{
    public AccountErrorKind Kind { get; } = kind;

    public string? Code { get; } = code;
}

/// <summary>
/// The OnCue server's account and sync API. Native apps send bearer tokens and refresh them when they expire; the
/// web app is served by the same server and uses its cookie instead (<see cref="Tokens"/> stays null). Every call
/// carries <c>X-OnCue-Api: 1</c>, which other sites can't send without a CORS preflight the server never allows.
/// </summary>
/// <param name="http">For everything that answers within a minute.</param>
/// <param name="slowHttp">For link imports (M27), which may take minutes; null = <paramref name="http"/>.</param>
public sealed class AccountApi(HttpClient http, HttpClient? slowHttp = null)
{
    public const string ApiHeader = "X-OnCue-Api";

    /// <summary>
    /// Web: the account this tab believes it's in. The browser adds the cookie of whoever signed in last, perhaps in
    /// another tab, so the server treats a call whose cookie is someone else's as signed out (DECISIONS §43).
    /// </summary>
    public const string AccountHeader = "X-OnCue-Account";

    private readonly SemaphoreSlim _refreshGate = new(1, 1);

    /// <summary>The server's base address (ends with a slash).</summary>
    public Uri? Server { get; set; }

    public StoredTokens? Tokens { get; set; }

    /// <summary>The signed-in account's id, sent along with the cookie. Tokens say it themselves.</summary>
    public string? Account { get; set; }

    /// <summary>Raised after the tokens were refreshed, so they can be saved.</summary>
    public event Func<StoredTokens, Task>? TokensRefreshed;

    public TimeProvider Clock { get; set; } = TimeProvider.System;

    // ---------------------------------------------------------------- Sign-in

    public Task<ProvidersInfo> GetProvidersAsync(CancellationToken ct = default) =>
        SendAsync(HttpMethod.Get, "api/auth/providers", null, AccountJson.Default.ProvidersInfo, auth: false, ct);

    /// <summary>Cookie mode (web): the server sets its cookie and returns nothing. Bearer mode: tokens.</summary>
    public async Task<TokenResponse?> LoginAsync(string email, string password, bool useCookies, CancellationToken ct = default)
    {
        var path = useCookies ? "api/auth/login?useCookies=true" : "api/auth/login";
        var content = JsonContent.Create(new CredentialsRequest { Email = email, Password = password }, AccountJson.Default.CredentialsRequest);
        return await SendOptionalAsync(HttpMethod.Post, path, content, AccountJson.Default.TokenResponse, auth: false, ct).ConfigureAwait(false);
    }

    public async Task<TokenResponse?> RegisterAsync(string email, string password, bool useCookies, string? language = null, CancellationToken ct = default)
    {
        var path = useCookies ? "api/auth/register?useCookies=true" : "api/auth/register";
        var content = JsonContent.Create(new CredentialsRequest { Email = email, Password = password, Language = language },
            AccountJson.Default.CredentialsRequest);
        return await SendOptionalAsync(HttpMethod.Post, path, content, AccountJson.Default.TokenResponse, auth: false, ct).ConfigureAwait(false);
    }

    /// <summary>Asks for a mail with a reset link. Succeeds for an address without an account too.</summary>
    public Task ForgotPasswordAsync(string email, string? language, CancellationToken ct = default) =>
        SendOptionalAsync(HttpMethod.Post, "api/auth/password/forgot",
            JsonContent.Create(new ForgotPasswordRequest { Email = email, Language = language }, AccountJson.Default.ForgotPasswordRequest),
            AccountJson.Default.ApiError, auth: false, ct);

    public Task ResetPasswordAsync(string userId, string token, string password, CancellationToken ct = default) =>
        SendOptionalAsync(HttpMethod.Post, "api/auth/password/reset",
            JsonContent.Create(new ResetPasswordRequest { UserId = userId, Token = token, Password = password }, AccountJson.Default.ResetPasswordRequest),
            AccountJson.Default.ApiError, auth: false, ct);

    public Task ConfirmEmailAsync(string userId, string token, CancellationToken ct = default) =>
        SendOptionalAsync(HttpMethod.Post, "api/auth/email/confirm",
            JsonContent.Create(new ConfirmEmailRequest { UserId = userId, Token = token }, AccountJson.Default.ConfirmEmailRequest),
            AccountJson.Default.ApiError, auth: false, ct);

    public Task SendConfirmationAsync(string? language, CancellationToken ct = default) =>
        SendOptionalAsync(HttpMethod.Post, "api/auth/email/send",
            JsonContent.Create(new ConfirmationMailRequest { Language = language }, AccountJson.Default.ConfirmationMailRequest),
            AccountJson.Default.ApiError, auth: true, ct);

    /// <summary>Trades the one-time code from a Google sign-in in the system browser for tokens (native apps).</summary>
    public Task<TokenResponse> ExchangeAsync(string code, string verifier, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, "api/auth/exchange",
            JsonContent.Create(new ExchangeRequest { Code = code, Verifier = verifier }, AccountJson.Default.ExchangeRequest),
            AccountJson.Default.TokenResponse, auth: false, ct);

    /// <summary>A short-lived ticket that lets the system browser connect Google to the signed-in account.</summary>
    public Task<TicketResponse> GoogleLinkTicketAsync(CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, "api/auth/google/ticket", null, AccountJson.Default.TicketResponse, auth: true, ct);

    public Task<AccountInfo> MeAsync(CancellationToken ct = default) =>
        SendAsync(HttpMethod.Get, "api/auth/me", null, AccountJson.Default.AccountInfo, auth: true, ct);

    /// <summary>Web: the cookie session's account, or null when not signed in.</summary>
    public Task<AccountInfo?> SessionAsync(CancellationToken ct = default) =>
        SendOptionalAsync(HttpMethod.Get, "api/auth/session", null, AccountJson.Default.AccountInfo, auth: false, ct);

    public async Task LogoutAsync(CancellationToken ct = default) =>
        await SendOptionalAsync(HttpMethod.Post, "api/auth/logout", null, AccountJson.Default.ApiError, auth: true, ct).ConfigureAwait(false);

    public async Task DeleteAccountAsync(CancellationToken ct = default) =>
        await SendOptionalAsync(HttpMethod.Delete, "api/account", null, AccountJson.Default.ApiError, auth: true, ct).ConfigureAwait(false);

    public Uri GoogleStartUri(string query) => new(RequireServer(), "api/auth/google?" + query);

    // ---------------------------------------------------------------- Sync

    public Task<SyncSummary> SummaryAsync(CancellationToken ct = default) =>
        SendAsync(HttpMethod.Get, "api/sync/summary", null, AccountJson.Default.SyncSummary, auth: true, ct);

    /// <summary><paramref name="device"/> null = include this device's own changes (the first merge).</summary>
    public Task<PullResponse> PullAsync(long since, string? device, int limit, CancellationToken ct = default)
    {
        var path = $"api/sync/pull?since={since}&limit={limit}" + (device is null ? "" : $"&device={Uri.EscapeDataString(device)}");
        return SendAsync(HttpMethod.Get, path, null, AccountJson.Default.PullResponse, auth: true, ct);
    }

    public Task<PushResponse> PushAsync(PushRequest request, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, "api/sync/push", JsonContent.Create(request, AccountJson.Default.PushRequest),
            AccountJson.Default.PushResponse, auth: true, ct);

    // ---------------------------------------------------------------- Sounds (M27)

    /// <summary>
    /// Has the server turn a link (YouTube, SoundCloud, a file on the web) into an MP3. Signed in only; the
    /// conversion can take a few minutes, so it runs on the slow client.
    /// </summary>
    /// <exception cref="SoundImportException">With the server's reason, or <see cref="SoundImportError.Offline"/> /
    /// <see cref="SoundImportError.NotSignedIn"/>.</exception>
    public async Task<ImportedSound> ImportSoundAsync(string url, CancellationToken ct = default)
    {
        var content = JsonContent.Create(new SoundImportRequest { Url = url }, AccountJson.Default.SoundImportRequest);
        var body = await content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        try
        {
            if (Tokens is { } t && t.ExpiresAt <= Clock.GetUtcNow().AddMinutes(1))
            {
                await RefreshAsync(t, ct).ConfigureAwait(false);
            }

            var response = await SendOnceAsync(HttpMethod.Post, SoundImportApi.Path, body, content.Headers.ContentType, auth: true, ct, slowHttp ?? http)
                .ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.Unauthorized && Tokens is { } stale)
            {
                response.Dispose();
                await RefreshAsync(stale, ct).ConfigureAwait(false);
                response = await SendOnceAsync(HttpMethod.Post, SoundImportApi.Path, body, content.Headers.ContentType, auth: true, ct, slowHttp ?? http)
                    .ConfigureAwait(false);
            }

            using (response)
            {
                return await ReadSoundAsync(response, ct).ConfigureAwait(false);
            }
        }
        catch (AccountException ex)
        {
            throw new SoundImportException(ex.Kind switch
            {
                AccountErrorKind.Unauthorized => SoundImportError.NotSignedIn,
                AccountErrorKind.Network when ex.Code == "timeout" => SoundImportError.Timeout,
                AccountErrorKind.Network => SoundImportError.Offline,
                _ => SoundImportError.Failed,
            }, ex);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            // The connection dropped while the MP3 came in.
            throw new SoundImportException(SoundImportError.Offline, ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new SoundImportException(SoundImportError.Timeout, ex);
        }
    }

    private static async Task<ImportedSound> ReadSoundAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
        {
            if (response.Content.Headers.ContentLength > SoundLimits.MaxBytes)
            {
                throw new SoundImportException(SoundImportError.TooLarge);
            }

            var mp3 = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            var title = response.Headers.TryGetValues(SoundImportApi.TitleHeader, out var titles) ? Uri.UnescapeDataString(titles.First()) : "";
            var duration = response.Headers.TryGetValues(SoundImportApi.DurationHeader, out var durations)
                && double.TryParse(durations.First(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var seconds)
                    ? seconds
                    : 0;
            var source = response.Headers.TryGetValues(SoundImportApi.SourceHeader, out var sources) ? sources.First() : null;
            return new ImportedSound(mp3, title, duration, source);
        }

        string? code = null;
        try
        {
            code = (await response.Content.ReadFromJsonAsync(AccountJson.Default.ApiError, ct).ConfigureAwait(false))?.Error;
        }
        catch (Exception)
        {
            // Not our JSON (a proxy's error page): the status code decides.
        }

        if (code is not null && Enum.TryParse<SoundImportError>(code, out var error) && Enum.IsDefined(error))
        {
            throw new SoundImportException(error);
        }

        throw new SoundImportException((int)response.StatusCode switch
        {
            401 => SoundImportError.NotSignedIn,
            404 => SoundImportError.NotAvailable, // a server from before M27
            413 => SoundImportError.TooLarge,
            429 => SoundImportError.Busy,
            504 => SoundImportError.Timeout,
            502 or 503 => SoundImportError.Offline,
            _ => SoundImportError.Failed,
        });
    }

    // ---------------------------------------------------------------- Plumbing

    private async Task<T> SendAsync<T>(HttpMethod method, string path, HttpContent? content, JsonTypeInfo<T> type, bool auth, CancellationToken ct) =>
        await SendOptionalAsync(method, path, content, type, auth, ct).ConfigureAwait(false)
        ?? throw new AccountException(AccountErrorKind.Server, "empty");

    private async Task<T?> SendOptionalAsync<T>(HttpMethod method, string path, HttpContent? content, JsonTypeInfo<T> type, bool auth, CancellationToken ct)
    {
        // Buffered so a 401 can be retried with fresh tokens.
        var body = content is null ? null : await content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        var mediaType = content?.Headers.ContentType;

        if (auth && Tokens is { } t && t.ExpiresAt <= Clock.GetUtcNow().AddMinutes(1))
        {
            await RefreshAsync(t, ct).ConfigureAwait(false);
        }

        using var response = await SendOnceAsync(method, path, body, mediaType, auth, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Unauthorized && auth && Tokens is { } stale)
        {
            await RefreshAsync(stale, ct).ConfigureAwait(false);
            using var retry = await SendOnceAsync(method, path, body, mediaType, auth, ct).ConfigureAwait(false);
            return await ReadAsync(retry, type, ct).ConfigureAwait(false);
        }

        return await ReadAsync(response, type, ct).ConfigureAwait(false);
    }

    private async Task<HttpResponseMessage> SendOnceAsync(HttpMethod method, string path, byte[]? body, MediaTypeHeaderValue? mediaType, bool auth,
        CancellationToken ct, HttpClient? client = null)
    {
        using var request = new HttpRequestMessage(method, new Uri(RequireServer(), path));
        request.Headers.Add(ApiHeader, "1");
        if (auth && Tokens is { } tokens)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        }
        else if (auth && Account is { } account)
        {
            request.Headers.Add(AccountHeader, account);
        }

        if (body is not null)
        {
            request.Content = new ByteArrayContent(body);
            request.Content.Headers.ContentType = mediaType;
        }

        try
        {
            return await (client ?? http).SendAsync(request, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            throw new AccountException(AccountErrorKind.Network);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new AccountException(AccountErrorKind.Network, "timeout");
        }
    }

    private async Task RefreshAsync(StoredTokens used, CancellationToken ct)
    {
        await _refreshGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (Tokens is { } current && current.AccessToken != used.AccessToken)
            {
                return; // another call refreshed already
            }

            var content = JsonContent.Create(new RefreshRequest { RefreshToken = used.RefreshToken }, AccountJson.Default.RefreshRequest);
            var body = await content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            using var response = await SendOnceAsync(HttpMethod.Post, "api/auth/refresh", body, content.Headers.ContentType, auth: false, ct)
                .ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                throw new AccountException(AccountErrorKind.Unauthorized);
            }

            var fresh = await ReadAsync(response, AccountJson.Default.TokenResponse, ct).ConfigureAwait(false)
                ?? throw new AccountException(AccountErrorKind.Unauthorized);
            Tokens = ToStored(fresh, Clock);
            foreach (var handler in TokensRefreshed?.GetInvocationList().Cast<Func<StoredTokens, Task>>() ?? [])
            {
                await handler(Tokens).ConfigureAwait(false);
            }
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    public static StoredTokens ToStored(TokenResponse response, TimeProvider clock) => new()
    {
        AccessToken = response.AccessToken,
        RefreshToken = response.RefreshToken,
        ExpiresAt = clock.GetUtcNow().AddSeconds(Math.Max(60, response.ExpiresIn)),
    };

    private static async Task<T?> ReadAsync<T>(HttpResponseMessage response, JsonTypeInfo<T> type, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
        {
            if (response.StatusCode == HttpStatusCode.NoContent || response.Content.Headers.ContentLength == 0)
            {
                return default;
            }

            try
            {
                return await response.Content.ReadFromJsonAsync(type, ct).ConfigureAwait(false);
            }
            catch (System.Text.Json.JsonException)
            {
                // e.g. a cookie sign-in answers 200 with an empty body
                return default;
            }
        }

        string? code = null;
        try
        {
            code = (await response.Content.ReadFromJsonAsync(AccountJson.Default.ApiError, ct).ConfigureAwait(false))?.Error;
        }
        catch (Exception)
        {
            // Not our JSON (a proxy's error page): the status code decides.
        }

        throw new AccountException(response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => code == "InvalidCredentials" ? AccountErrorKind.InvalidCredentials : AccountErrorKind.Unauthorized,
            HttpStatusCode.TooManyRequests => AccountErrorKind.RateLimited,
            _ => code switch
            {
                "InvalidCredentials" => AccountErrorKind.InvalidCredentials,
                "LockedOut" => AccountErrorKind.LockedOut,
                "EmailTaken" => AccountErrorKind.EmailTaken,
                "WeakPassword" => AccountErrorKind.WeakPassword,
                "InvalidEmail" => AccountErrorKind.InvalidEmail,
                "NotAllowed" => AccountErrorKind.NotAllowed,
                "GoogleEmailInUse" => AccountErrorKind.GoogleEmailInUse,
                "LinkExpired" => AccountErrorKind.LinkExpired,
                _ when (int)response.StatusCode is 502 or 503 or 504 => AccountErrorKind.Network,
                _ => AccountErrorKind.Server,
            },
        }, code);
    }

    private Uri RequireServer() => Server ?? throw new AccountException(AccountErrorKind.Network, "no-server");
}
