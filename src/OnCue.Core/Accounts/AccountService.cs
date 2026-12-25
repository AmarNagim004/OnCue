using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OnCue.Core.Abstractions;
using OnCue.Core.Alarms;
using OnCue.Core.Calendars;
using OnCue.Core.Storage;
using OnCue.Core.Planner;
using OnCue.Core.WakeUp;

namespace OnCue.Core.Accounts;

public enum AccountPhase
{
    SignedOut,

    /// <summary>Signed in, and both this device and the account hold data: the person picks how to combine them.</summary>
    NeedsChoice,

    /// <summary>The first merge with the account is running.</summary>
    Linking,

    /// <summary>Signed in and in sync: changes go both ways.</summary>
    Linked,
}

public enum LinkChoice
{
    /// <summary>Keep everything: this device's data joins the account's (the account's version wins where both have the same item).</summary>
    Merge,

    /// <summary>Replace this device's data with the account's.</summary>
    UseAccount,
}

/// <summary>Where a first merge stands, for the progress line.</summary>
public sealed record LinkProgress(int Downloaded, int Uploaded);

/// <summary>
/// Signing in and keeping this device in sync with the account (DECISIONS §23).
/// <list type="bullet">
/// <item>The first link after a sign-in never loses data: everything on the account comes down, everything only on
/// this device goes up. Where both have the same item, the account's wins (it's what the other devices show).</item>
/// <item>After that, local changes are pushed a moment after they happen (outbox), and the account is pulled on
/// start, on resume, every two minutes, and from background refresh. The server keeps the newest version of each item.</item>
/// </list>
/// </summary>
public sealed class AccountService : IDisposable
{
    public const string TokensKey = "account-tokens";
    private const int PageSize = 500;
    private static readonly TimeSpan PushDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan PollEvery = TimeSpan.FromMinutes(2);

    private readonly SyncingKeyValueStore _store;
    private readonly SyncingSecureStore _secrets;
    private readonly AccountApi _api;
    private readonly IAccountPlatform _platform;
    private readonly CalendarStore _calendar;
    private readonly AlarmService _alarms;
    private readonly WakeUpService _wakeUp;
    private readonly PlannerStore _planner;
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _run = new(1, 1);
    private readonly SemaphoreSlim _startGate = new(1, 1);
    private readonly SemaphoreSlim _stateGate = new(1, 1);
    private readonly Lock _lock = new();
    private AccountState _state = new();
    private AccountPhase _phase;
    private ITimer? _pushTimer;
    private ITimer? _pollTimer;
    private bool _started;
    private bool _again;
    private bool _loaded;
    private bool _left;

    public AccountService(SyncingKeyValueStore store, SyncingSecureStore secrets, AccountApi api, IAccountPlatform platform,
        CalendarStore calendar, AlarmService alarms, WakeUpService wakeUp, PlannerStore planner, TimeProvider clock)
    {
        _planner = planner;
        _store = store;
        _secrets = secrets;
        _api = api;
        _platform = platform;
        _calendar = calendar;
        _alarms = alarms;
        _wakeUp = wakeUp;
        _clock = clock;
        _api.Clock = clock;
        _api.TokensRefreshed += SaveTokensAsync;
        _store.LocalChanged += OnLocalChanged;
        if (platform.UsesCookies)
        {
            _store.MayWrite = IsCurrentAsync;
        }
    }

    public AccountState State
    {
        get
        {
            lock (_lock)
            {
                return _state;
            }
        }
    }

    public AccountPhase Phase
    {
        get
        {
            lock (_lock)
            {
                return _phase;
            }
        }
    }

    public bool IsSignedIn => State.UserId is not null;

    public bool IsSyncing { get; private set; }

    /// <summary>Why the last sync failed (null after a good one).</summary>
    public AccountErrorKind? LastError { get; private set; }

    public LinkProgress? Progress { get; private set; }

    public bool UsesCookies => _platform.UsesCookies;

    public bool CanChangeServer => _platform.CanChangeServer;

    /// <summary>The server in use: the one picked on this device, else the platform default.</summary>
    public Uri? Server => State.Server is { } s && Uri.TryCreate(s, UriKind.Absolute, out var uri) ? uri : _platform.DefaultServer;

    /// <summary>Raised after any change of phase, progress or sync status.</summary>
    public event Action? Changed;

    // ---------------------------------------------------------------- Start

    /// <summary>Loads the link and, when signed in, starts syncing. Safe to call more than once.</summary>
    public async Task StartAsync()
    {
        await _startGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_started)
            {
                return;
            }

            _started = true;
            var tokens = await LoadTokensAsync().ConfigureAwait(false);
            await _stateGate.WaitAsync().ConfigureAwait(false);
            AccountState state;
            try
            {
                state = await LoadStateAsync().ConfigureAwait(false);
                SetState(state);
            }
            finally
            {
                _stateGate.Release();
            }

            _api.Server = Normalize(Server);
            _api.Tokens = tokens;

            if (state.UserId is not null && (tokens is not null || _platform.UsesCookies))
            {
                SetPhase(state.Linked ? AccountPhase.Linked : AccountPhase.Linking);
                _store.Tracking = true;
                if (state.Linked)
                {
                    StartTimers(); // the caller syncs (SyncCoordinator, background refresh)
                }
                else
                {
                    _ = ContinueLinkAsync();
                }
            }
            else if (state.UserId is not null)
            {
                // Linked once, but the tokens are gone (app reinstalled from a backup): sign in again.
                await ForgetLinkAsync(state).ConfigureAwait(false);
            }
            else if (_platform.UsesCookies && _api.Server is not null)
            {
                // Web: a Google sign-in ends with a full page load and the session cookie. Pick it up.
                _ = DetectCookieSessionAsync();
            }
        }
        finally
        {
            _startGate.Release();
        }
    }

    /// <summary>Web: the browser has the cookie of an account this device isn't linked to. That's a sign-in.</summary>
    private async Task DetectCookieSessionAsync()
    {
        try
        {
            if (await _api.SessionAsync().ConfigureAwait(false) is { } me && me.UserId != State.UserId)
            {
                await OnSignedInAsync(me).ConfigureAwait(false);
            }
        }
        catch (AccountException)
        {
            // Server unreachable: stay signed out for now.
        }
    }

    // ---------------------------------------------------------------- Server choice

    public async Task SetServerAsync(Uri server)
    {
        var normalized = Normalize(server) ?? server;
        await SaveStateAsync(s => s with { Server = normalized.AbsoluteUri }).ConfigureAwait(false);
        _api.Server = normalized;
        Changed?.Invoke();
    }

    public Task<ProvidersInfo> GetProvidersAsync(CancellationToken ct = default)
    {
        _api.Server = Normalize(Server);
        return _api.GetProvidersAsync(ct);
    }

    // ---------------------------------------------------------------- Sign in

    /// <param name="language">"en" or "nl": the language of the confirmation mail when registering.</param>
    public async Task SignInAsync(string email, string password, bool register, string? language = null, CancellationToken ct = default)
    {
        _api.Server = Normalize(Server);
        _api.Tokens = null;
        var tokens = register
            ? await _api.RegisterAsync(email.Trim(), password, _platform.UsesCookies, language, ct).ConfigureAwait(false)
            : await _api.LoginAsync(email.Trim(), password, _platform.UsesCookies, ct).ConfigureAwait(false);
        await AfterTokensAsync(tokens, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// "Continue with Google". Native: the system browser sheet, then a one-time code (bound to this sign-in with a
    /// PKCE-style verifier) is traded for tokens. Web: the page goes to Google and comes back signed in, and
    /// <see cref="StartAsync"/> picks the session up. Returns false when the person cancelled.
    /// </summary>
    public async Task<bool> SignInWithGoogleAsync(CancellationToken ct = default)
    {
        _api.Server = Normalize(Server);
        if (_platform.UsesCookies)
        {
            await _platform.OpenSignInAsync(_api.GoogleStartUri("client=web"), ct).ConfigureAwait(false);
            return true;
        }

        var (verifier, challenge) = NewVerifier();
        var result = await _platform.OpenSignInAsync(_api.GoogleStartUri($"client=app&challenge={challenge}"), ct).ConfigureAwait(false);
        if (result is null)
        {
            return false;
        }

        ThrowIfGoogleError(result);
        if (!result.TryGetValue("code", out var code))
        {
            throw new AccountException(AccountErrorKind.Google);
        }

        _api.Tokens = null;
        var tokens = await _api.ExchangeAsync(code, verifier, ct).ConfigureAwait(false);
        await AfterTokensAsync(tokens, ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>Adds "Continue with Google" to the signed-in account. Returns false when cancelled.</summary>
    public async Task<bool> ConnectGoogleAsync(CancellationToken ct = default)
    {
        if (_platform.UsesCookies)
        {
            await RequireCurrentAsync().ConfigureAwait(false);
            await _platform.OpenSignInAsync(_api.GoogleStartUri("client=web&link=1"), ct).ConfigureAwait(false);
            return true;
        }

        var ticket = await _api.GoogleLinkTicketAsync(ct).ConfigureAwait(false);
        var (_, challenge) = NewVerifier();
        var result = await _platform.OpenSignInAsync(
            _api.GoogleStartUri($"client=app&challenge={challenge}&ticket={Uri.EscapeDataString(ticket.Ticket)}"), ct).ConfigureAwait(false);
        if (result is null)
        {
            return false;
        }

        ThrowIfGoogleError(result);
        return true;
    }

    public Task<AccountInfo> GetAccountInfoAsync(CancellationToken ct = default) => _api.MeAsync(ct);

    // ---------------------------------------------------------------- Forgot password, email confirmation (DECISIONS §41)

    /// <summary>Has the server mail a reset link. It never tells whether the address has an account.</summary>
    public Task ForgotPasswordAsync(string email, string? language, CancellationToken ct = default)
    {
        _api.Server = Normalize(Server);
        return _api.ForgotPasswordAsync(email.Trim(), language, ct);
    }

    /// <summary>Sets a new password with the link from the mail. Every session of the account ends, on this device too.</summary>
    public async Task ResetPasswordAsync(string userId, string token, string password, CancellationToken ct = default)
    {
        _api.Server = Normalize(Server);
        await _api.ResetPasswordAsync(userId, token, password, ct).ConfigureAwait(false);
        await SyncNowAsync(ct).ConfigureAwait(false); // signed in here: find out now that this session ended too
    }

    public Task ConfirmEmailAsync(string userId, string token, CancellationToken ct = default)
    {
        _api.Server = Normalize(Server);
        return _api.ConfirmEmailAsync(userId, token, ct);
    }

    /// <summary>Mails the signed-in account a new confirmation link.</summary>
    public Task SendConfirmationAsync(string? language, CancellationToken ct = default) => _api.SendConfirmationAsync(language, ct);

    /// <summary>
    /// Has the OnCue server turn a link into an MP3 (M27, DECISIONS §36). Signed in only: the converter runs on the
    /// server so that it can't be used by anyone.
    /// </summary>
    /// <exception cref="Alarms.SoundImportException">Why it failed.</exception>
    public Task<Alarms.ImportedSound> ImportSoundAsync(string url, CancellationToken ct = default)
    {
        if (!IsSignedIn || _api.Server is null)
        {
            throw new Alarms.SoundImportException(Alarms.SoundImportError.NotSignedIn);
        }

        return _api.ImportSoundAsync(url, ct);
    }

    private static void ThrowIfGoogleError(IReadOnlyDictionary<string, string> result)
    {
        if (result.TryGetValue("error", out var error))
        {
            throw new AccountException(error switch
            {
                "GoogleEmailInUse" => AccountErrorKind.GoogleEmailInUse,
                "NotAllowed" => AccountErrorKind.NotAllowed,
                _ => AccountErrorKind.Google,
            }, error);
        }
    }

    private async Task AfterTokensAsync(TokenResponse? tokens, CancellationToken ct)
    {
        if (tokens is not null)
        {
            var stored = AccountApi.ToStored(tokens, _clock);
            _api.Tokens = stored;
            await SaveTokensAsync(stored).ConfigureAwait(false);
        }
        else if (!_platform.UsesCookies)
        {
            throw new AccountException(AccountErrorKind.Server, "no-tokens");
        }

        // Web: whoever the new cookie is for, perhaps not the account this tab was in.
        var me = _platform.UsesCookies
            ? await _api.SessionAsync(ct).ConfigureAwait(false) ?? throw new AccountException(AccountErrorKind.Unauthorized)
            : await _api.MeAsync(ct).ConfigureAwait(false);
        await OnSignedInAsync(me).ConfigureAwait(false);
    }

    /// <summary>Signed in: links straight away unless both sides hold data (then <see cref="AccountPhase.NeedsChoice"/>).</summary>
    private async Task OnSignedInAsync(AccountInfo me)
    {
        var carryOn = false;
        await SaveStateAsync(s =>
        {
            var sameAccount = s.UserId == me.UserId;
            carryOn = sameAccount && s.Linked;
            return s with
            {
                UserId = me.UserId,
                Email = me.Email,
                Server = Normalize(Server)?.AbsoluteUri,
                Linked = carryOn,
                Cursor = sameAccount ? s.Cursor : 0,
            };
        }, signingIn: true).ConfigureAwait(false);
        _store.Tracking = true;

        if (carryOn)
        {
            // Signed in again after the tokens expired: just carry on.
            LastError = null;
            SetPhase(AccountPhase.Linked);
            StartTimers();
            await SyncNowAsync().ConfigureAwait(false);
            return;
        }

        SetPhase(AccountPhase.Linking);
        await ContinueLinkAsync().ConfigureAwait(false);
    }

    /// <summary>Links without asking when only one side has data; otherwise waits for the person's choice.</summary>
    public async Task ContinueLinkAsync()
    {
        try
        {
            var summary = await _api.SummaryAsync().ConfigureAwait(false);
            if (summary.HasUserData() && await DeviceHasDataAsync().ConfigureAwait(false))
            {
                SetPhase(AccountPhase.NeedsChoice);
                return;
            }

            await LinkAsync(LinkChoice.Merge).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            // Stays "linking": the next start or "Try again" continues. Nothing has been lost or half-applied that
            // a retry doesn't redo (the merge is idempotent).
            LastError = e is AccountException a ? a.Kind : AccountErrorKind.Server;
            Changed?.Invoke();
        }
    }

    /// <summary>True when this device has calendars, alarms, events or wake-up rules a person made.</summary>
    public async Task<bool> DeviceHasDataAsync()
    {
        foreach (var collection in SyncCollections.UserMade)
        {
            if ((await _store.Inner.GetEntriesAsync(collection).ConfigureAwait(false)).Count > 0)
            {
                return true;
            }
        }

        foreach (var json in await _store.Inner.GetAllAsync(WakeUpService.Collection).ConfigureAwait(false))
        {
            try
            {
                if (JsonSerializer.Deserialize(json, CoreJson.Default.WakeUpSettings) is { Rules.Count: > 0 })
                {
                    return true;
                }
            }
            catch (JsonException)
            {
                // Unreadable rules don't count.
            }
        }

        return false;
    }

    // ---------------------------------------------------------------- First link (the merge)

    /// <summary>
    /// The first sync with the account. Merge: everything on the account comes down (its version wins where both
    /// have an item), then everything only on this device goes up; nothing is deleted. UseAccount: this device's
    /// synced data is cleared first. Safe to run again after a failure.
    /// </summary>
    public async Task LinkAsync(LinkChoice choice, CancellationToken ct = default)
    {
        await _run.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            SetPhase(AccountPhase.Linking);
            IsSyncing = true;
            LastError = null;
            Progress = new LinkProgress(0, 0);
            Changed?.Invoke();
            await RequireCurrentAsync().ConfigureAwait(false);
            _store.Tracking = true;
            await _store.DropOutboxOfOthersAsync(State.UserId).ConfigureAwait(false);

            if (choice == LinkChoice.UseAccount)
            {
                await ClearLocalDataAsync().ConfigureAwait(false);
            }

            // 1. Everything on the account (this device's own earlier changes included).
            var remote = new List<SyncChange>();
            long cursor = 0;
            while (true)
            {
                var page = await _api.PullAsync(cursor, device: null, PageSize, ct).ConfigureAwait(false);
                remote.AddRange(page.Changes);
                cursor = page.Version;
                Progress = new LinkProgress(remote.Count, 0);
                Changed?.Invoke();
                if (!page.More)
                {
                    break;
                }
            }

            var live = remote.Where(c => !c.Deleted && c.Json is not null).ToList();
            var remoteIds = live.Select(c => OutboxEntry.KeyOf(c.Collection, c.Id)).ToHashSet(StringComparer.Ordinal);

            // 2. What only this device has (read before the account's items are written).
            var now = _clock.GetUtcNow();
            var upload = new List<PushChange>();
            foreach (var collection in SyncCollections.Documents)
            {
                foreach (var (id, json) in await _store.Inner.GetEntriesAsync(collection).ConfigureAwait(false))
                {
                    if (!remoteIds.Contains(OutboxEntry.KeyOf(collection, id)))
                    {
                        upload.Add(new PushChange { Collection = collection, Id = id, Json = json, At = now });
                    }
                }
            }

            foreach (var key in await LocalSecretKeysAsync().ConfigureAwait(false))
            {
                if (!remoteIds.Contains(OutboxEntry.KeyOf(SyncCollections.Secrets, key)) &&
                    await _secrets.Inner.GetAsync(key).ConfigureAwait(false) is { } value)
                {
                    upload.Add(new PushChange { Collection = SyncCollections.Secrets, Id = key, Json = SecretJson(value, now), At = now });
                }
            }

            // 3. The account's items come down (no deletions: a merge only adds).
            await ApplyAsync(live, overwritePending: false).ConfigureAwait(false);

            // 4. This device's own items go up.
            var uploaded = 0;
            foreach (var batch in upload.Chunk(PageSize))
            {
                var response = await _api.PushAsync(new PushRequest { Device = State.DeviceId, Changes = batch }, ct).ConfigureAwait(false);
                await ApplyAsync(response.Rejected, overwritePending: true).ConfigureAwait(false);
                uploaded += batch.Length;
                Progress = new LinkProgress(remote.Count, uploaded);
                Changed?.Invoke();
            }

            await SaveStateAsync(s => s with { Linked = true, Cursor = cursor, LastSyncAt = _clock.GetUtcNow(), Collections = SyncCollections.Documents })
                .ConfigureAwait(false);
            await ReloadAsync(SyncCollections.All).ConfigureAwait(false);
            SetPhase(AccountPhase.Linked);
            StartTimers();
        }
        catch (AccountException e)
        {
            LastError = e.Kind;
            if (Phase == AccountPhase.Linking && e.Kind == AccountErrorKind.Unauthorized && await IsCurrentAsync().ConfigureAwait(false))
            {
                await ForgetLinkAsync(State).ConfigureAwait(false);
            }

            throw;
        }
        finally
        {
            IsSyncing = false;
            Progress = null;
            _run.Release();
            Changed?.Invoke();
        }

        await _platform.AccountChangedAsync().ConfigureAwait(false);

        // Anything changed here while the merge ran is in the outbox: send it now.
        await SyncNowAsync(ct).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------- Ongoing sync

    /// <summary>
    /// Pushes waiting changes, then pulls the account's. A call during a sync makes it run once more, and returns
    /// straight away unless <paramref name="wait"/> (background refresh waits, so the OS doesn't suspend it early).
    /// </summary>
    public async Task SyncNowAsync(CancellationToken ct = default, bool wait = false)
    {
        if (!await IsCurrentAsync().ConfigureAwait(false) || Phase != AccountPhase.Linked)
        {
            return;
        }

        if (!await _run.WaitAsync(0, ct).ConfigureAwait(false))
        {
            _again = true;
            if (!wait)
            {
                return;
            }

            await _run.WaitAsync(ct).ConfigureAwait(false);
            if (Phase != AccountPhase.Linked)
            {
                _run.Release();
                return;
            }
        }

        var reload = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            do
            {
                _again = false;
                IsSyncing = true;
                Changed?.Invoke();
                await PushOutboxAsync(reload, ct).ConfigureAwait(false);
                await CatchUpCollectionsAsync(reload, ct).ConfigureAwait(false);
                await PullAsync(reload, ct).ConfigureAwait(false);
            }
            while (_again);

            LastError = null;
            await SaveStateAsync(s => s with { LastSyncAt = _clock.GetUtcNow() }).ConfigureAwait(false);
        }
        catch (AccountException e)
        {
            LastError = e.Kind;
        }
        catch (OperationCanceledException)
        {
            // Background time ran out; the next sync carries on from the saved cursor.
        }
        catch (Exception)
        {
            // Storage or an unexpected answer: nothing was lost (the outbox and cursor only move after success).
            LastError = AccountErrorKind.Server;
        }
        finally
        {
            IsSyncing = false;
            _run.Release();
        }

        if (reload.Count > 0)
        {
            await ReloadAsync(reload).ConfigureAwait(false);
        }

        Changed?.Invoke();
        if (LastError == AccountErrorKind.Unauthorized && _platform.UsesCookies && !_left)
        {
            await DetectCookieSessionAsync().ConfigureAwait(false); // e.g. back from Google with another account
        }
    }

    private async Task PushOutboxAsync(HashSet<string> reload, CancellationToken ct)
    {
        await _store.DropOutboxOfOthersAsync(State.UserId).ConfigureAwait(false);
        var outbox = await _store.ReadOutboxAsync().ConfigureAwait(false);
        foreach (var batch in outbox.Chunk(PageSize))
        {
            var changes = new List<PushChange>(batch.Length);
            foreach (var entry in batch)
            {
                if (entry.Collection == SyncCollections.Secrets)
                {
                    var value = entry.Deleted ? null : await _secrets.Inner.GetAsync(entry.Id).ConfigureAwait(false);
                    changes.Add(new PushChange
                    {
                        Collection = entry.Collection,
                        Id = entry.Id,
                        Json = value is null ? null : SecretJson(value, entry.At),
                        Deleted = value is null,
                        At = entry.At,
                    });
                }
                else
                {
                    changes.Add(new PushChange { Collection = entry.Collection, Id = entry.Id, Json = entry.Json, Deleted = entry.Deleted, At = entry.At });
                }
            }

            var response = await _api.PushAsync(new PushRequest { Device = State.DeviceId, Changes = changes }, ct).ConfigureAwait(false);
            await _store.ClearOutboxAsync(batch).ConfigureAwait(false);
            foreach (var collection in await ApplyAsync(response.Rejected, overwritePending: false).ConfigureAwait(false))
            {
                reload.Add(collection);
            }
        }
    }

    /// <summary>
    /// After an app update that syncs new collections: an older version skipped them while its cursor moved on, so
    /// fetch those collections once from the start (other devices' items in them would be missed otherwise).
    /// </summary>
    private async Task CatchUpCollectionsAsync(HashSet<string> reload, CancellationToken ct)
    {
        var known = State.Collections.Count == 0 ? SyncCollections.FirstRelease : State.Collections;
        var missing = SyncCollections.Documents.Except(known, StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
        if (missing.Count > 0)
        {
            long cursor = 0;
            while (true)
            {
                var page = await _api.PullAsync(cursor, device: null, PageSize, ct).ConfigureAwait(false);
                var wanted = page.Changes.Where(c => missing.Contains(c.Collection)).ToList();
                foreach (var collection in await ApplyAsync(wanted, overwritePending: false).ConfigureAwait(false))
                {
                    reload.Add(collection);
                }

                cursor = page.Version;
                if (!page.More)
                {
                    break;
                }
            }
        }

        if (State.Collections.Count != SyncCollections.Documents.Count || missing.Count > 0)
        {
            await SaveStateAsync(s => s with { Collections = SyncCollections.Documents }).ConfigureAwait(false);
        }
    }

    private async Task PullAsync(HashSet<string> reload, CancellationToken ct)
    {
        var cursor = State.Cursor;
        while (true)
        {
            var page = await _api.PullAsync(cursor, State.DeviceId, PageSize, ct).ConfigureAwait(false);
            foreach (var collection in await ApplyAsync(page.Changes, overwritePending: false).ConfigureAwait(false))
            {
                reload.Add(collection);
            }

            cursor = page.Version;
            await SaveStateAsync(s => s with { Cursor = cursor }).ConfigureAwait(false);
            if (!page.More)
            {
                return;
            }
        }
    }

    /// <summary>Writes server versions locally (the newest per item when a page has several). Returns the collections that changed.</summary>
    private async Task<IReadOnlyList<string>> ApplyAsync(IReadOnlyList<SyncChange> changes, bool overwritePending)
    {
        await RequireCurrentAsync().ConfigureAwait(false); // the account may have changed while the answer was on its way
        var changed = new List<string>();
        foreach (var group in changes.GroupBy(c => c.Collection))
        {
            var latest = group.GroupBy(c => c.Id).Select(g => g.MaxBy(c => c.Version)!).ToList();
            if (group.Key == SyncCollections.Secrets)
            {
                if (await ApplySecretsAsync(latest, overwritePending).ConfigureAwait(false) > 0)
                {
                    changed.Add(group.Key);
                }

                continue;
            }

            if (!SyncCollections.IsDocument(group.Key))
            {
                continue; // a newer server's collection this version doesn't know
            }

            var puts = latest.Where(c => !c.Deleted && c.Json is not null).Select(c => new KeyValuePair<string, string>(c.Id, c.Json!)).ToList();
            var deletes = latest.Where(c => c.Deleted || c.Json is null).Select(c => c.Id).ToList();
            if (await _store.ApplyRemoteAsync(group.Key, puts, deletes, overwritePending).ConfigureAwait(false) > 0)
            {
                changed.Add(group.Key);
            }
        }

        return changed;
    }

    private async Task<int> ApplySecretsAsync(IReadOnlyList<SyncChange> changes, bool overwritePending)
    {
        var pending = overwritePending ? new HashSet<string>() : await _store.PendingIdsAsync(SyncCollections.Secrets).ConfigureAwait(false);
        var count = 0;
        foreach (var change in changes.Where(c => !pending.Contains(c.Id) && SyncCollections.IsSyncedSecret(c.Id)))
        {
            SecretDocument? doc = null;
            try
            {
                doc = change.Json is null ? null : JsonSerializer.Deserialize(change.Json, AccountJson.Default.SecretDocument);
            }
            catch (JsonException)
            {
                continue;
            }

            if (change.Deleted || doc is null)
            {
                await _secrets.Inner.RemoveAsync(change.Id).ConfigureAwait(false);
            }
            else
            {
                await _secrets.Inner.SetAsync(change.Id, doc.Value).ConfigureAwait(false);
            }

            count++;
        }

        return count;
    }

    /// <summary>Refreshes the in-memory copies after server changes were written (calendar first: alarms and wake-up read it).</summary>
    private async Task ReloadAsync(IEnumerable<string> collections)
    {
        var set = collections.ToHashSet(StringComparer.Ordinal);
        try
        {
            string[] calendar =
            [
                CalendarStore.SourcesCollection, CalendarStore.EventsCollection, CalendarStore.OverlaysCollection, CalendarStore.SettingsCollection,
                CalendarStore.ManualCollection, CalendarStore.SeriesCollection, CalendarStore.SchedulesCollection,
            ];
            if (calendar.Any(set.Contains))
            {
                await _calendar.ReloadAsync().ConfigureAwait(false);
            }

            if (set.Contains(AlarmService.AlarmsCollection))
            {
                await _alarms.ReloadAsync().ConfigureAwait(false);
            }

            if (set.Contains(WakeUpService.Collection))
            {
                await _wakeUp.ReloadAsync().ConfigureAwait(false);
            }

            if (PlannerStore.Collections.Any(set.Contains))
            {
                await _planner.ReloadAsync().ConfigureAwait(false);
            }
        }
        catch (Exception)
        {
            // Arming or scheduling problems surface on their own pages; the data itself is stored.
        }
    }

    // ---------------------------------------------------------------- Sign out, delete

    /// <summary>
    /// Signs this device out. <paramref name="removeData"/>: also clears the synced data from this device (the
    /// account keeps it). Otherwise the data stays here and simply stops syncing.
    /// </summary>
    public async Task SignOutAsync(bool removeData)
    {
        try
        {
            if (_api.Server is not null)
            {
                await _api.LogoutAsync().ConfigureAwait(false);
            }
        }
        catch (AccountException)
        {
            // Offline: the device forgets its tokens anyway.
        }

        await _run.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!await IsCurrentAsync().ConfigureAwait(false))
            {
                return; // another tab did already; what's here now isn't this tab's to clear
            }

            await ForgetLinkAsync(State).ConfigureAwait(false);
            if (removeData)
            {
                await ClearLocalDataAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _run.Release();
        }

        if (removeData)
        {
            await ReloadAsync(SyncCollections.All).ConfigureAwait(false);
        }

        await _platform.AccountChangedAsync().ConfigureAwait(false);
        Changed?.Invoke();
    }

    /// <summary>Deletes the account and everything stored with it on the server. This device keeps its data.</summary>
    public async Task DeleteAccountAsync()
    {
        await RequireCurrentAsync().ConfigureAwait(false);
        await _api.DeleteAccountAsync().ConfigureAwait(false);
        await SignOutAsync(removeData: false).ConfigureAwait(false);
    }

    private async Task ForgetLinkAsync(AccountState state)
    {
        StopTimers();
        _store.Tracking = false;
        _api.Tokens = null;
        await _secrets.Inner.RemoveAsync(TokensKey).ConfigureAwait(false);
        await SaveStateAsync(_ => new AccountState { DeviceId = state.DeviceId, Server = state.Server }).ConfigureAwait(false);
        await _store.ResetOutboxAsync().ConfigureAwait(false); // after the state: from there on other tabs add nothing
        LastError = null;
        SetPhase(AccountPhase.SignedOut);
    }

    /// <summary>Removes every synced document and calendar link from this device (not the device's own runtime state).</summary>
    private async Task ClearLocalDataAsync()
    {
        foreach (var key in await LocalSecretKeysAsync().ConfigureAwait(false))
        {
            await _secrets.Inner.RemoveAsync(key).ConfigureAwait(false);
        }

        foreach (var collection in SyncCollections.Documents)
        {
            var ids = (await _store.Inner.GetEntriesAsync(collection).ConfigureAwait(false)).Select(e => e.Key).ToList();
            if (ids.Count > 0)
            {
                await _store.ApplyRemoteAsync(collection, [], ids, overwritePending: true).ConfigureAwait(false);
            }
        }

        await _store.ResetOutboxAsync().ConfigureAwait(false);
    }

    /// <summary>The secure-store keys of this device's calendar links (the store itself can't be listed).</summary>
    private async Task<IReadOnlyList<string>> LocalSecretKeysAsync()
    {
        var keys = new List<string>();
        foreach (var json in await _store.Inner.GetAllAsync(CalendarStore.SourcesCollection).ConfigureAwait(false))
        {
            try
            {
                if (JsonSerializer.Deserialize(json, CoreJson.Default.CalendarSource) is { SecretRef: { } key } && SyncCollections.IsSyncedSecret(key))
                {
                    keys.Add(key);
                }
            }
            catch (JsonException)
            {
                // Skip unreadable sources.
            }
        }

        return keys;
    }

    // ---------------------------------------------------------------- Timers

    private void OnLocalChanged()
    {
        if (Phase == AccountPhase.Linked)
        {
            _pushTimer?.Change(PushDelay, Timeout.InfiniteTimeSpan);
        }
    }

    private void StartTimers()
    {
        lock (_lock)
        {
            _pushTimer ??= _clock.CreateTimer(_ => _ = SyncNowAsync(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _pollTimer ??= _clock.CreateTimer(_ => _ = SyncNowAsync(), null, PollEvery, PollEvery);
        }
    }

    private void StopTimers()
    {
        lock (_lock)
        {
            _pushTimer?.Dispose();
            _pollTimer?.Dispose();
            _pushTimer = null;
            _pollTimer = null;
        }
    }

    // ---------------------------------------------------------------- Several tabs (web, DECISIONS §43)

    /// <summary>
    /// Web: all tabs share the storage and the cookie, but each has its own account and data in memory. False when
    /// another tab signed this browser out or in with another account since: this tab then stops syncing and
    /// writing, and loads again. Apps have the storage to themselves.
    /// </summary>
    private async Task<bool> IsCurrentAsync()
    {
        if (!_platform.UsesCookies)
        {
            return true;
        }

        await _stateGate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await IsCurrentInGateAsync().ConfigureAwait(false);
        }
        finally
        {
            _stateGate.Release();
        }
    }

    private async Task<bool> IsCurrentInGateAsync()
    {
        if (_left)
        {
            return false;
        }

        if (!_platform.UsesCookies || !_loaded)
        {
            return true;
        }

        var stored = await LoadStateAsync().ConfigureAwait(false);
        var mine = State;
        if (stored.UserId == mine.UserId && stored.Linked == mine.Linked)
        {
            return true;
        }

        _left = true;
        _store.Tracking = false;
        StopTimers();
        await _platform.RestartAsync().ConfigureAwait(false);
        return false;
    }

    private async Task RequireCurrentAsync()
    {
        if (!await IsCurrentAsync().ConfigureAwait(false))
        {
            throw new AccountException(AccountErrorKind.Unauthorized, "other-tab");
        }
    }

    // ---------------------------------------------------------------- Persistence

    private async Task<AccountState> LoadStateAsync()
    {
        foreach (var json in await _store.Inner.GetAllAsync(SyncCollections.Account).ConfigureAwait(false))
        {
            try
            {
                if (JsonSerializer.Deserialize(json, AccountJson.Default.AccountState) is { } state)
                {
                    return state;
                }
            }
            catch (JsonException)
            {
                // Start over rather than crash: the next sign-in merges again, which loses nothing.
            }
        }

        return new AccountState();
    }

    /// <param name="signingIn">
    /// This tab decides who the browser belongs to now, whatever another tab did: the change starts from what's stored.
    /// </param>
    private async Task SaveStateAsync(Func<AccountState, AccountState> change, bool signingIn = false)
    {
        await _stateGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (signingIn && _platform.UsesCookies)
            {
                SetState(await LoadStateAsync().ConfigureAwait(false));
                _left = false;
            }
            else if (!await IsCurrentInGateAsync().ConfigureAwait(false))
            {
                throw new AccountException(AccountErrorKind.Unauthorized, "other-tab");
            }

            var updated = change(State) with { UpdatedAt = _clock.GetUtcNow() };
            await _store.Inner.WriteAsync(SyncCollections.Account,
                [new(AccountState.DocumentId, JsonSerializer.Serialize(updated, AccountJson.Default.AccountState))], []).ConfigureAwait(false);
            SetState(updated);
        }
        finally
        {
            _stateGate.Release();
        }
    }

    private void SetState(AccountState state)
    {
        lock (_lock)
        {
            _state = state;
        }

        _loaded = true;
        _api.Account = state.UserId;
        _store.Account = state.UserId;
    }

    private async Task<StoredTokens?> LoadTokensAsync()
    {
        try
        {
            return await _secrets.Inner.GetAsync(TokensKey).ConfigureAwait(false) is { } json
                ? JsonSerializer.Deserialize(json, AccountJson.Default.StoredTokens)
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private Task SaveTokensAsync(StoredTokens tokens) =>
        _secrets.Inner.SetAsync(TokensKey, JsonSerializer.Serialize(tokens, AccountJson.Default.StoredTokens));

    private void SetPhase(AccountPhase phase)
    {
        lock (_lock)
        {
            _phase = phase;
        }

        Changed?.Invoke();
    }

    // ---------------------------------------------------------------- Helpers

    /// <summary>The server address with a trailing slash, so relative API paths resolve under it.</summary>
    public static Uri? Normalize(Uri? server)
    {
        if (server is null)
        {
            return null;
        }

        var text = server.GetLeftPart(UriPartial.Path);
        return new Uri(text.EndsWith('/') ? text : text + "/");
    }

    private static string SecretJson(string value, DateTimeOffset at) =>
        JsonSerializer.Serialize(new SecretDocument { Value = value, UpdatedAt = at }, AccountJson.Default.SecretDocument);

    private static (string Verifier, string Challenge) NewVerifier()
    {
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        return (verifier, challenge);
    }

    public static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public void Dispose()
    {
        StopTimers();
        _store.LocalChanged -= OnLocalChanged;
        _api.TokensRefreshed -= SaveTokensAsync;
    }
}
