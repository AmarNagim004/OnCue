using OnCue.Core.Storage;
using SQLite;

namespace OnCue.Services;

/// <summary>
/// SQLite document store: one table of (collection, id, json). Writes run in a transaction.
/// The database lives in the app's private data directory.
/// </summary>
public sealed class SqliteKeyValueStore : IKeyValueStore
{
    private readonly Lazy<Task<SQLiteAsyncConnection>> _connection;

    public SqliteKeyValueStore()
    {
        _connection = new Lazy<Task<SQLiteAsyncConnection>>(OpenAsync);
    }

    private static async Task<SQLiteAsyncConnection> OpenAsync()
    {
        var path = Path.Combine(FileSystem.Current.AppDataDirectory, "oncue.db3");
        var connection = new SQLiteAsyncConnection(path,
            SQLiteOpenFlags.ReadWrite | SQLiteOpenFlags.Create | SQLiteOpenFlags.SharedCache | SQLiteOpenFlags.FullMutex);
        // PRAGMA journal_mode returns a row ("wal"), so it must be read as a scalar, not executed.
        await connection.ExecuteScalarAsync<string>("PRAGMA journal_mode=WAL;");
        await connection.ExecuteAsync(
            "CREATE TABLE IF NOT EXISTS docs (c TEXT NOT NULL, id TEXT NOT NULL, json TEXT NOT NULL, PRIMARY KEY (c, id)) WITHOUT ROWID;");
        return connection;
    }

    public async Task<IReadOnlyList<string>> GetAllAsync(string collection)
    {
        var connection = await _connection.Value;
        return await connection.QueryScalarsAsync<string>("SELECT json FROM docs WHERE c = ?", collection);
    }

    public async Task<IReadOnlyList<KeyValuePair<string, string>>> GetEntriesAsync(string collection)
    {
        var connection = await _connection.Value;
        var rows = await connection.QueryAsync<DocRow>("SELECT id AS Id, json AS Json FROM docs WHERE c = ?", collection);
        return rows.Select(r => new KeyValuePair<string, string>(r.Id, r.Json)).ToList();
    }

    private sealed class DocRow
    {
        public string Id { get; set; } = "";

        public string Json { get; set; } = "";
    }

    public async Task WriteAsync(string collection, IReadOnlyList<KeyValuePair<string, string>> puts, IReadOnlyList<string> deletes)
    {
        var connection = await _connection.Value;
        await connection.RunInTransactionAsync(db =>
        {
            foreach (var id in deletes)
            {
                db.Execute("DELETE FROM docs WHERE c = ? AND id = ?", collection, id);
            }

            foreach (var (id, json) in puts)
            {
                db.Execute("INSERT OR REPLACE INTO docs (c, id, json) VALUES (?, ?, ?)", collection, id, json);
            }
        });
    }
}

/// <summary>Keychain (iOS) / Android Keystore-backed storage for subscription URLs.</summary>
public sealed class MauiSecureStore : ISecureStore
{
    public Task<string?> GetAsync(string key) => SecureStorage.Default.GetAsync(key);

    public Task SetAsync(string key, string value) => SecureStorage.Default.SetAsync(key, value);

    public Task RemoveAsync(string key)
    {
        SecureStorage.Default.Remove(key);
        return Task.CompletedTask;
    }
}

public sealed class MauiClipboard : OnCue.Core.Abstractions.IClipboard
{
    public Task<bool> HasTextAsync() => MainThread.InvokeOnMainThreadAsync(() => Clipboard.Default.HasText);

    public Task<string?> GetTextAsync() => MainThread.InvokeOnMainThreadAsync(Clipboard.Default.GetTextAsync);
}
