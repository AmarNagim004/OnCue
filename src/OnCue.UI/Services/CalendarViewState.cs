using OnCue.Core.Time;

namespace OnCue.UI.Services;

/// <summary>
/// The Calendar view picked on this device (Day / Week / Month / Year). Kept in localStorage, not synced: a phone and a
/// computer want different views. Until something is picked the page follows <see cref="CalendarViews.Default"/>.
/// </summary>
public sealed class CalendarViewState(UiInterop ui)
{
    private const string StorageKey = "calendarView";
    private bool _loaded;

    public CalendarView? Chosen { get; private set; }

    public async Task EnsureLoadedAsync()
    {
        if (_loaded)
        {
            return;
        }

        _loaded = true;
        try
        {
            Chosen = CalendarViews.Parse(await ui.InvokeAsync<string?>("getLocalPref", StorageKey));
        }
        catch (Exception)
        {
            Chosen = null;
        }
    }

    public async Task SetAsync(CalendarView view)
    {
        Chosen = view;
        await ui.TryInvokeVoidAsync("setLocalPref", StorageKey, CalendarViews.Key(view));
    }
}
