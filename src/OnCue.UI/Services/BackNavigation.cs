namespace OnCue.UI.Services;

/// <summary>
/// A stack of "back" handlers. Open sheets and sub-pages register here; the Android back button
/// (and Escape on the web) asks the top-most handler first, so back closes a sheet before it leaves a page.
/// Singleton: the MAUI host calls <see cref="TryHandle"/> from outside the Blazor scope.
/// </summary>
public sealed class BackNavigation
{
    private readonly List<Func<bool>> _handlers = [];
    private readonly Lock _gate = new();

    /// <param name="handler">Returns true when it handled the back press.</param>
    public IDisposable Register(Func<bool> handler)
    {
        lock (_gate)
        {
            _handlers.Add(handler);
        }

        return new Registration(this, handler);
    }

    /// <returns>True when something in the UI consumed the back press.</returns>
    public bool TryHandle()
    {
        Func<bool>[] snapshot;
        lock (_gate)
        {
            snapshot = [.. _handlers];
        }

        for (var i = snapshot.Length - 1; i >= 0; i--)
        {
            if (snapshot[i]())
            {
                return true;
            }
        }

        return false;
    }

    private void Unregister(Func<bool> handler)
    {
        lock (_gate)
        {
            _handlers.Remove(handler);
        }
    }

    private sealed class Registration(BackNavigation owner, Func<bool> handler) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                owner.Unregister(handler);
            }
        }
    }
}
