namespace OnCue.Core.Storage;

/// <summary>
/// Minimal persistent document store implemented per platform (SQLite on MAUI, IndexedDB on the web).
/// Values are JSON strings; typed access and caching live in Core (<see cref="CalendarStore"/>).
/// Every document already carries an id and UpdatedAt, so a sync backend can be added later.
/// </summary>
public interface IKeyValueStore
{
    Task<IReadOnlyList<string>> GetAllAsync(string collection);

    /// <summary>Every document in the collection with its id (account sync needs the ids).</summary>
    Task<IReadOnlyList<KeyValuePair<string, string>>> GetEntriesAsync(string collection);

    /// <summary>Applies all puts and deletes atomically.</summary>
    Task WriteAsync(string collection, IReadOnlyList<KeyValuePair<string, string>> puts, IReadOnlyList<string> deletes);
}

/// <summary>Secrets (subscription URLs with tokens). Keychain / Keystore on mobile; encrypted IndexedDB on the web.</summary>
public interface ISecureStore
{
    Task<string?> GetAsync(string key);

    Task SetAsync(string key, string value);

    Task RemoveAsync(string key);
}

public sealed class InMemoryKeyValueStore : IKeyValueStore
{
    private readonly Dictionary<string, Dictionary<string, string>> _data = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();

    public Task<IReadOnlyList<string>> GetAllAsync(string collection)
    {
        lock (_gate)
        {
            IReadOnlyList<string> values = _data.TryGetValue(collection, out var c) ? c.Values.ToList() : [];
            return Task.FromResult(values);
        }
    }

    public Task<IReadOnlyList<KeyValuePair<string, string>>> GetEntriesAsync(string collection)
    {
        lock (_gate)
        {
            IReadOnlyList<KeyValuePair<string, string>> entries = _data.TryGetValue(collection, out var c) ? c.ToList() : [];
            return Task.FromResult(entries);
        }
    }

    public Task WriteAsync(string collection, IReadOnlyList<KeyValuePair<string, string>> puts, IReadOnlyList<string> deletes)
    {
        lock (_gate)
        {
            if (!_data.TryGetValue(collection, out var c))
            {
                _data[collection] = c = new Dictionary<string, string>(StringComparer.Ordinal);
            }

            foreach (var id in deletes)
            {
                c.Remove(id);
            }

            foreach (var (id, json) in puts)
            {
                c[id] = json;
            }
        }

        return Task.CompletedTask;
    }
}

public sealed class InMemorySecureStore : ISecureStore
{
    private readonly Dictionary<string, string> _data = new(StringComparer.Ordinal);

    public Task<string?> GetAsync(string key) => Task.FromResult(_data.GetValueOrDefault(key));

    public Task SetAsync(string key, string value)
    {
        _data[key] = value;
        return Task.CompletedTask;
    }

    public Task RemoveAsync(string key)
    {
        _data.Remove(key);
        return Task.CompletedTask;
    }
}
