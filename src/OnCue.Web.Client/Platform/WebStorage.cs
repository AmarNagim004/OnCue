using Microsoft.JSInterop;
using OnCue.Core.Abstractions;
using OnCue.Core.Storage;

namespace OnCue.Web.Client.Platform;

/// <summary>Loads wwwroot/js/storage.js once.</summary>
internal sealed class StorageModule(IJSRuntime js)
{
    private Task<IJSObjectReference>? _module;

    public Task<IJSObjectReference> Get() =>
        _module ??= js.InvokeAsync<IJSObjectReference>("import", "./js/storage.js").AsTask();
}

/// <summary>IndexedDB-backed document store (local-first: the data lives in this browser).</summary>
internal sealed class IndexedDbKeyValueStore(StorageModule module) : IKeyValueStore
{
    private bool _persistRequested;

    public async Task<IReadOnlyList<string>> GetAllAsync(string collection)
    {
        var js = await module.Get();
        if (!_persistRequested)
        {
            _persistRequested = true;
            await js.InvokeAsync<bool>("requestPersistence");
        }

        return await js.InvokeAsync<string[]>("getAll", collection);
    }

    public async Task<IReadOnlyList<KeyValuePair<string, string>>> GetEntriesAsync(string collection)
    {
        var js = await module.Get();
        var rows = await js.InvokeAsync<PutItem[]>("getEntries", collection);
        return rows.Select(r => new KeyValuePair<string, string>(r.Id, r.Json)).ToList();
    }

    public async Task WriteAsync(string collection, IReadOnlyList<KeyValuePair<string, string>> puts, IReadOnlyList<string> deletes)
    {
        var js = await module.Get();
        await js.InvokeVoidAsync("write", collection, puts.Select(p => new PutItem(p.Key, p.Value)).ToArray(), deletes.ToArray());
    }

    private sealed record PutItem(string Id, string Json);
}

/// <summary>Secrets encrypted with a non-extractable WebCrypto key (see storage.js for the threat model).</summary>
internal sealed class WebSecureStore(StorageModule module) : ISecureStore
{
    public async Task<string?> GetAsync(string key) => await (await module.Get()).InvokeAsync<string?>("secretGet", key);

    public async Task SetAsync(string key, string value) => await (await module.Get()).InvokeVoidAsync("secretSet", key, value);

    public async Task RemoveAsync(string key) => await (await module.Get()).InvokeVoidAsync("secretRemove", key);
}

internal sealed class WebClipboard(StorageModule module) : IClipboard
{
    public Task<bool> HasTextAsync() => Task.FromResult(true);

    public async Task<string?> GetTextAsync() => await (await module.Get()).InvokeAsync<string?>("readClipboard");
}
