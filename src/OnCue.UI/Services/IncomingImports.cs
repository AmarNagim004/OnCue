namespace OnCue.UI.Services;

/// <summary>Something handed to the app from outside: an .ics file ("Open with") or a webcal:// link.</summary>
public abstract record IncomingImport
{
    public sealed record File(string FileName, string Text) : IncomingImport;

    public sealed record Link(string Url) : IncomingImport;
}

/// <summary>
/// Queue between the native "open with" handlers and the UI. Native code can enqueue before the UI exists;
/// the shell picks items up once it has rendered.
/// </summary>
public sealed class IncomingImports
{
    private readonly Queue<IncomingImport> _pending = new();
    private readonly Lock _gate = new();

    public event Action? Arrived;

    public void Enqueue(IncomingImport item)
    {
        lock (_gate)
        {
            _pending.Enqueue(item);
        }

        Arrived?.Invoke();
    }

    public bool TryPeek(out IncomingImport? item)
    {
        lock (_gate)
        {
            return _pending.TryPeek(out item);
        }
    }

    public bool TryDequeue(out IncomingImport? item)
    {
        lock (_gate)
        {
            return _pending.TryDequeue(out item);
        }
    }
}
