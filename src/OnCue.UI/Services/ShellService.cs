using Microsoft.JSInterop;

namespace OnCue.UI.Services;

/// <summary>
/// App-frame state shared by pages: whether the desktop layout (≥ 900 px) is showing, and keyboard shortcuts.
/// Shortcut keys: <c>t</c>, <c>n</c>, <c>d</c>, <c>w</c>, <c>m</c>, <c>y</c>, <c>/</c>, <c>?</c>, <c>ArrowLeft</c>, <c>ArrowRight</c>. They are not sent while
/// typing in a field or while a modal sheet is open (oncue.js decides that).
/// </summary>
public sealed class ShellService(UiInterop ui) : IDisposable
{
    private readonly List<Func<string, bool>> _handlers = [];
    private DotNetObjectReference<ShellService>? _self;

    /// <summary>The desktop layout: sidebar, week view, event details in a side panel.</summary>
    public bool IsWide { get; private set; }

    public event Action? WideChanged;

    public async Task InitializeAsync()
    {
        if (_self is not null)
        {
            return;
        }

        _self = DotNetObjectReference.Create(this);
        IsWide = await ui.InvokeAsync<bool>("initShell", _self);
        WideChanged?.Invoke();
    }

    /// <summary>
    /// Listens for shortcuts. The most recent registration is asked first; return true when the key was handled
    /// (do the work through the component's <c>InvokeAsync</c>). Dispose the result to stop listening.
    /// </summary>
    public IDisposable OnShortcut(Func<string, bool> handler)
    {
        lock (_handlers)
        {
            _handlers.Add(handler);
        }

        return new Registration(this, handler);
    }

    [JSInvokable]
    public void OnWideChanged(bool wide)
    {
        IsWide = wide;
        WideChanged?.Invoke();
    }

    [JSInvokable]
    public void OnShortcutPressed(string key)
    {
        Func<string, bool>[] handlers;
        lock (_handlers)
        {
            handlers = [.. _handlers];
        }

        for (var i = handlers.Length - 1; i >= 0; i--)
        {
            if (handlers[i](key))
            {
                return;
            }
        }
    }

    public void Dispose() => _self?.Dispose();

    private sealed class Registration(ShellService owner, Func<string, bool> handler) : IDisposable
    {
        public void Dispose()
        {
            lock (owner._handlers)
            {
                owner._handlers.Remove(handler);
            }
        }
    }
}
