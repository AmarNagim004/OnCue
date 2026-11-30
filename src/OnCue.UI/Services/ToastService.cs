namespace OnCue.UI.Services;

public enum ToastKind
{
    Neutral,
    Success,
    Error,
}

public sealed record Toast(Guid Id, string Message, ToastKind Kind, string? ActionLabel, Func<Task>? Action);

/// <summary>Small, auto-dismissing messages shown above the tab bar.</summary>
public sealed class ToastService
{
    private readonly List<Toast> _items = [];
    private readonly Lock _gate = new();

    public event Action? Changed;

    public IReadOnlyList<Toast> Items
    {
        get
        {
            lock (_gate)
            {
                return [.. _items];
            }
        }
    }

    public void Show(string message, ToastKind kind = ToastKind.Neutral, string? actionLabel = null,
        Func<Task>? action = null, TimeSpan? duration = null)
    {
        var toast = new Toast(Guid.NewGuid(), message, kind, actionLabel, action);
        lock (_gate)
        {
            _items.Add(toast);
            if (_items.Count > 3)
            {
                _items.RemoveAt(0);
            }
        }

        Changed?.Invoke();
        _ = DismissLaterAsync(toast.Id, duration ?? TimeSpan.FromSeconds(actionLabel is null ? 3.5 : 6));
    }

    public void Dismiss(Guid id)
    {
        bool removed;
        lock (_gate)
        {
            removed = _items.RemoveAll(t => t.Id == id) > 0;
        }

        if (removed)
        {
            Changed?.Invoke();
        }
    }

    private async Task DismissLaterAsync(Guid id, TimeSpan delay)
    {
        await Task.Delay(delay);
        Dismiss(id);
    }
}
