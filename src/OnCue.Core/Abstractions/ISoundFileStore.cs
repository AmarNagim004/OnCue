namespace OnCue.Core.Abstractions;

/// <summary>
/// Where imported alarm sounds (MP3) are kept on this device (M27): the app's data folder on the phones (iOS also
/// keeps a ≤ 30 s copy in Library/Sounds for system alarms and notifications), IndexedDB in the browser. The ringing
/// code finds a sound by its id without this interface (it may run before anything else is up).
/// </summary>
public interface ISoundFileStore
{
    /// <summary>Stores the MP3 under this id (replacing one with the same id).</summary>
    Task SaveAsync(Guid id, byte[] mp3, CancellationToken cancellationToken = default);

    /// <summary>Removes the sound's files; nothing when there are none.</summary>
    Task DeleteAsync(Guid id);

    Task<bool> ExistsAsync(Guid id);
}

/// <summary>Keeps sounds in memory (tests, and heads without storage).</summary>
public sealed class InMemorySoundFileStore : ISoundFileStore
{
    private readonly Dictionary<Guid, byte[]> _files = [];
    private readonly Lock _gate = new();

    public IReadOnlyDictionary<Guid, byte[]> Files
    {
        get
        {
            lock (_gate)
            {
                return new Dictionary<Guid, byte[]>(_files);
            }
        }
    }

    public Task SaveAsync(Guid id, byte[] mp3, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            _files[id] = mp3;
        }

        return Task.CompletedTask;
    }

    public Task DeleteAsync(Guid id)
    {
        lock (_gate)
        {
            _files.Remove(id);
        }

        return Task.CompletedTask;
    }

    public Task<bool> ExistsAsync(Guid id)
    {
        lock (_gate)
        {
            return Task.FromResult(_files.ContainsKey(id));
        }
    }
}
