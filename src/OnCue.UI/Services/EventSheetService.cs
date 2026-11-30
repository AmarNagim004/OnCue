namespace OnCue.UI.Services;

/// <summary>Opens the shared event-detail sheet from anywhere (Today, Calendar, search).</summary>
public sealed class EventSheetService
{
    public string? OpenEventId { get; private set; }

    public event Action? Changed;

    public void Open(string eventId)
    {
        OpenEventId = eventId;
        Changed?.Invoke();
    }

    public void Close()
    {
        if (OpenEventId is null)
        {
            return;
        }

        OpenEventId = null;
        Changed?.Invoke();
    }
}
