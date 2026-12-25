using System.Text.Json;
using OnCue.Core.Storage;

namespace OnCue.Core.Accounts;

/// <summary>
/// Wraps the platform document store. While the device is linked to an account, every write to a synced collection
/// also lands in the local <c>_outbox</c> (before the write itself, so a crash in between still pushes the current
/// value later). Changes from the server come in through <see cref="ApplyRemoteAsync"/>, which skips documents that
/// have a local change still waiting: those go to the server first, where the newest wins.
/// One gate covers local writes, remote writes and outbox clean-up, so they can't interleave.
/// On the web all tabs share the store: <see cref="MayWrite"/> keeps out a tab whose account isn't signed in here
/// any more (DECISIONS §43).
/// </summary>
public sealed class SyncingKeyValueStore(IKeyValueStore inner, TimeProvider clock) : IKeyValueStore
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public IKeyValueStore Inner => inner;

    /// <summary>Set by <see cref="AccountService"/> while the device is signed in.</summary>
    public bool Tracking { get; set; }

    /// <summary>The signed-in account, noted with every tracked change.</summary>
    public string? Account { get; set; }

    /// <summary>
    /// Asked before each write. False: this tab is about to load again and what it still holds belongs to an
    /// account that left this browser, so the write is dropped.
    /// </summary>
    public Func<Task<bool>>? MayWrite { get; set; }

    internal async Task<bool> IsWritableAsync() => MayWrite is null || await MayWrite().ConfigureAwait(false);

    /// <summary>A tracked change was written (the account service pushes it after a short delay).</summary>
    public event Action? LocalChanged;

    public Task<IReadOnlyList<string>> GetAllAsync(string collection) => inner.GetAllAsync(collection);

    public Task<IReadOnlyList<KeyValuePair<string, string>>> GetEntriesAsync(string collection) => inner.GetEntriesAsync(collection);

    public async Task WriteAsync(string collection, IReadOnlyList<KeyValuePair<string, string>> puts, IReadOnlyList<string> deletes)
    {
        bool track;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!await IsWritableAsync().ConfigureAwait(false))
            {
                return;
            }

            track = Tracking && SyncCollections.IsDocument(collection);
            if (track)
            {
                var now = clock.GetUtcNow();
                var entries = deletes.Select(id => Entry(collection, id, null, now))
                    .Concat(puts.Select(p => Entry(collection, p.Key, p.Value, now)))
                    .ToList();
                await inner.WriteAsync(SyncCollections.Outbox, entries, []).ConfigureAwait(false);
            }

            await inner.WriteAsync(collection, puts, deletes).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        if (track)
        {
            LocalChanged?.Invoke();
        }
    }

    /// <summary>Records a secret change (the value itself is read from the secure store when it's pushed).</summary>
    internal async Task TrackSecretAsync(string key, bool deleted)
    {
        if (!Tracking)
        {
            return;
        }

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!await IsWritableAsync().ConfigureAwait(false))
            {
                return;
            }

            var entry = new OutboxEntry
            {
                Collection = SyncCollections.Secrets,
                Id = key,
                Deleted = deleted,
                At = clock.GetUtcNow(),
                Stamp = Guid.NewGuid().ToString("N"),
                Account = Account,
            };
            await inner.WriteAsync(SyncCollections.Outbox, [Put(entry)], []).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        LocalChanged?.Invoke();
    }

    public async Task<IReadOnlyList<OutboxEntry>> ReadOutboxAsync()
    {
        var result = new List<OutboxEntry>();
        foreach (var (_, json) in await inner.GetEntriesAsync(SyncCollections.Outbox).ConfigureAwait(false))
        {
            try
            {
                if (JsonSerializer.Deserialize(json, AccountJson.Default.OutboxEntry) is { } entry)
                {
                    result.Add(entry);
                }
            }
            catch (JsonException)
            {
                // A corrupt entry can't be pushed; it's dropped with the next clean-up.
            }
        }

        return result;
    }

    /// <summary>Removes pushed entries, unless they were rewritten since (then the newer value still has to go).</summary>
    public async Task ClearOutboxAsync(IReadOnlyCollection<OutboxEntry> pushed)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var current = (await ReadOutboxAsync().ConfigureAwait(false))
                .ToDictionary(e => OutboxEntry.KeyOf(e.Collection, e.Id), e => e.Stamp, StringComparer.Ordinal);
            var gone = pushed
                .Select(e => (Key: OutboxEntry.KeyOf(e.Collection, e.Id), e.Stamp))
                .Where(p => current.TryGetValue(p.Key, out var stamp) && stamp == p.Stamp)
                .Select(p => p.Key)
                .ToList();
            if (gone.Count > 0)
            {
                await inner.WriteAsync(SyncCollections.Outbox, [], gone).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Drops changes that were made in another account: they must never reach <paramref name="account"/>.</summary>
    public async Task DropOutboxOfOthersAsync(string? account)
    {
        var others = (await ReadOutboxAsync().ConfigureAwait(false)).Where(e => e.Account is { } a && a != account).ToList();
        if (others.Count > 0)
        {
            await ClearOutboxAsync(others).ConfigureAwait(false);
        }
    }

    /// <summary>Drops everything waiting (signing out).</summary>
    public async Task ResetOutboxAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var keys = (await inner.GetEntriesAsync(SyncCollections.Outbox).ConfigureAwait(false)).Select(e => e.Key).ToList();
            if (keys.Count > 0)
            {
                await inner.WriteAsync(SyncCollections.Outbox, [], keys).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Writes server changes for one collection without tracking them. Documents with a pending local change are
    /// skipped unless <paramref name="overwritePending"/>. Returns how many documents changed.
    /// </summary>
    public async Task<int> ApplyRemoteAsync(string collection, IReadOnlyList<KeyValuePair<string, string>> puts, IReadOnlyList<string> deletes,
        bool overwritePending = false)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!overwritePending)
            {
                var pending = (await ReadOutboxAsync().ConfigureAwait(false))
                    .Where(e => e.Collection == collection)
                    .Select(e => e.Id)
                    .ToHashSet(StringComparer.Ordinal);
                if (pending.Count > 0)
                {
                    puts = puts.Where(p => !pending.Contains(p.Key)).ToList();
                    deletes = deletes.Where(id => !pending.Contains(id)).ToList();
                }
            }

            if ((puts.Count == 0 && deletes.Count == 0) || !await IsWritableAsync().ConfigureAwait(false))
            {
                return 0;
            }

            await inner.WriteAsync(collection, puts, deletes).ConfigureAwait(false);
            return puts.Count + deletes.Count;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The ids of secrets with a local change still waiting.</summary>
    internal async Task<IReadOnlySet<string>> PendingIdsAsync(string collection) =>
        (await ReadOutboxAsync().ConfigureAwait(false)).Where(e => e.Collection == collection).Select(e => e.Id).ToHashSet(StringComparer.Ordinal);

    private KeyValuePair<string, string> Entry(string collection, string id, string? json, DateTimeOffset now) =>
        Put(new OutboxEntry
        {
            Collection = collection,
            Id = id,
            Json = json,
            Deleted = json is null,
            At = now,
            Stamp = Guid.NewGuid().ToString("N"),
            Account = Account,
        });

    private static KeyValuePair<string, string> Put(OutboxEntry entry) =>
        new(OutboxEntry.KeyOf(entry.Collection, entry.Id), JsonSerializer.Serialize(entry, AccountJson.Default.OutboxEntry));
}

/// <summary>
/// Wraps the platform secure store so subscription URLs follow the account. Only keys for calendar links are
/// tracked; the value is never copied into the outbox (on the web the outbox isn't encrypted).
/// </summary>
public sealed class SyncingSecureStore(ISecureStore inner, SyncingKeyValueStore documents) : ISecureStore
{
    public ISecureStore Inner => inner;

    public Task<string?> GetAsync(string key) => inner.GetAsync(key);

    public async Task SetAsync(string key, string value)
    {
        if (!await documents.IsWritableAsync().ConfigureAwait(false))
        {
            return;
        }

        await inner.SetAsync(key, value).ConfigureAwait(false);
        if (SyncCollections.IsSyncedSecret(key))
        {
            await documents.TrackSecretAsync(key, deleted: false).ConfigureAwait(false);
        }
    }

    public async Task RemoveAsync(string key)
    {
        if (!await documents.IsWritableAsync().ConfigureAwait(false))
        {
            return;
        }

        await inner.RemoveAsync(key).ConfigureAwait(false);
        if (SyncCollections.IsSyncedSecret(key))
        {
            await documents.TrackSecretAsync(key, deleted: true).ConfigureAwait(false);
        }
    }
}
