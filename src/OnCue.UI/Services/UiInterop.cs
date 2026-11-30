using Microsoft.JSInterop;

namespace OnCue.UI.Services;

/// <summary>Lazily imports wwwroot/js/oncue.js once per UI scope and forwards calls to it.</summary>
public sealed class UiInterop(IJSRuntime js) : IAsyncDisposable
{
    private Task<IJSObjectReference>? _module;

    private Task<IJSObjectReference> Module =>
        _module ??= js.InvokeAsync<IJSObjectReference>("import", "./_content/OnCue.UI/js/oncue.js").AsTask();

    public async ValueTask InvokeVoidAsync(string identifier, params object?[] args)
    {
        var module = await Module;
        await module.InvokeVoidAsync(identifier, args);
    }

    public async ValueTask<T> InvokeAsync<T>(string identifier, params object?[] args)
    {
        var module = await Module;
        return await module.InvokeAsync<T>(identifier, args);
    }

    /// <summary>Fire-and-forget variant for teardown paths where the JS side may already be gone.</summary>
    public async ValueTask TryInvokeVoidAsync(string identifier, params object?[] args)
    {
        try
        {
            await InvokeVoidAsync(identifier, args);
        }
        catch (JSDisconnectedException) { }
        catch (ObjectDisposedException) { }
        catch (TaskCanceledException) { }
    }

    public async ValueTask DisposeAsync()
    {
        if (_module is { IsCompletedSuccessfully: true })
        {
            try
            {
                await _module.Result.DisposeAsync();
            }
            catch (JSDisconnectedException) { }
        }
    }
}
