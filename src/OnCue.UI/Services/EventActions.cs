using OnCue.Core.Calendars;
using OnCue.Core.Storage;
using Microsoft.Extensions.Localization;
using OnCue.Core.Calendars.Manual;
using OnCue.UI.Resources;

namespace OnCue.UI.Services;

/// <summary>
/// The user's edits on an event, wherever they are made (detail sheet, editor, search): notes, reminders,
/// colour, room/floor corrections, hiding and "don't wake me for this". Imported events only ever change
/// their overlay; manual events change their definition where the setting belongs to the event itself.
/// </summary>
public sealed class EventActions(CalendarStore store, ManualEventService manual, TimeProvider clock, IStringLocalizer<Strings> L)
{
    /// <summary>Reminder choices offered as chips, in minutes before the start.</summary>
    public static readonly IReadOnlyList<int> ReminderChoices = [0, 5, 10, 15, 30, 60, 1440];

    public string MyEventsName => L["MyEvents_Name"];

    public bool IsManual(CalendarEvent e) => e.ManualId is not null && store.GetSource(e.SourceId)?.Kind == SourceKind.Manual;

    /// <summary>The reminders that apply: the event's own choice, else the calendar default (see <see cref="OnCue.Core.Reminders.ReminderService.EffectiveOffsets"/>).</summary>
    public IReadOnlyList<int> RemindersFor(CalendarEvent e) =>
        OnCue.Core.Reminders.ReminderService.EffectiveOffsets(e, store.GetOverlay(e.Id), store.GetSource(e.SourceId));

    /// <summary>True when the event follows its calendar's default (nothing set on the event itself).</summary>
    public bool UsesCalendarDefault(CalendarEvent e) =>
        store.GetOverlay(e.Id)?.ReminderOffsets is null && e.ReminderOffsets is null;

    /// <summary>Drops the event's own reminders so the calendar default applies again.</summary>
    public async Task ResetRemindersAsync(CalendarEvent e)
    {
        if (IsManual(e) && store.GetManual(e.ManualId!.Value) is { } def && def.ReminderOffsets is not null)
        {
            await manual.SaveAsync(def with { ReminderOffsets = null }, MyEventsName);
        }

        if (store.GetOverlay(e.Id)?.ReminderOffsets is not null)
        {
            await UpdateOverlayAsync(e, o => o with { ReminderOffsets = null });
        }
    }

    public Task SaveNoteAsync(CalendarEvent e, string? note) =>
        UpdateOverlayAsync(e, o => o with { Note = note });

    public async Task SetRemindersAsync(CalendarEvent e, IReadOnlyList<int> offsets)
    {
        var sorted = offsets.Distinct().Order().ToList();
        if (IsManual(e) && store.GetManual(e.ManualId!.Value) is { } def)
        {
            await manual.SaveAsync(def with { ReminderOffsets = sorted }, MyEventsName);
            if (store.GetOverlay(e.Id)?.ReminderOffsets is not null)
            {
                await UpdateOverlayAsync(e, o => o with { ReminderOffsets = null });
            }

            return;
        }

        await UpdateOverlayAsync(e, o => o with { ReminderOffsets = sorted });
    }

    public async Task SetColorAsync(CalendarEvent e, string? color)
    {
        if (IsManual(e) && color is not null && store.GetManual(e.ManualId!.Value) is { } def)
        {
            await manual.SaveAsync(def with { Color = color }, MyEventsName);
            await UpdateOverlayAsync(e, o => o with { Color = null });
            return;
        }

        await UpdateOverlayAsync(e, o => o with { Color = color });
    }

    public Task SetRoomOverrideAsync(CalendarEvent e, string? room, int? floor) =>
        UpdateOverlayAsync(e, o => o with
        {
            RoomOverride = string.IsNullOrWhiteSpace(room) ? null : room.Trim(),
            FloorOverride = floor,
        });

    public bool IsExcludedFromWakeUp(CalendarEvent e, out bool wholeSeries)
    {
        wholeSeries = store.GetSeriesOverlay(e)?.ExcludeFromWakeUp == true;
        return wholeSeries || store.GetOverlay(e.Id)?.ExcludeFromWakeUp == true;
    }

    public async Task SetWakeExclusionAsync(CalendarEvent e, bool exclude, bool wholeSeries)
    {
        // One place holds the setting: clear the other scope so the toggle always reflects reality.
        await UpdateSeriesAsync(e, s => s with { ExcludeFromWakeUp = exclude && wholeSeries });
        await UpdateOverlayAsync(e, o => o with { ExcludeFromWakeUp = exclude && !wholeSeries });
    }

    /// <summary>The user marked it online, on this event or (<paramref name="wholeSeries"/>) on its series.</summary>
    public bool IsMarkedOnline(CalendarEvent e, out bool wholeSeries)
    {
        var overlay = store.GetOverlay(e.Id);
        var series = store.GetSeriesOverlay(e);
        wholeSeries = overlay?.Online is null && series?.Online == true;
        return EventPresentation.IsMarkedOnline(overlay, series);
    }

    /// <summary>Online this time or for the whole series; wake-up rules then use their online time. Off clears both.</summary>
    public async Task SetOnlineAsync(CalendarEvent e, bool online, bool wholeSeries)
    {
        // One place holds the setting, like "Don't wake me": the toggle always shows what's in effect.
        await UpdateSeriesAsync(e, s => s with { Online = online && wholeSeries });
        await UpdateOverlayAsync(e, o => o with { Online = online && !wholeSeries ? true : null });
    }

    /// <summary>The user's own wake-up lead time: the event's, else the series' (<paramref name="wholeSeries"/>); null = the rule's.</summary>
    public int? WakeLead(CalendarEvent e, out bool wholeSeries)
    {
        var own = store.GetOverlay(e.Id)?.WakeLeadMinutes;
        var series = store.GetSeriesOverlay(e)?.WakeLeadMinutes;
        wholeSeries = own is null && series is not null;
        return own ?? series;
    }

    /// <summary>
    /// Sets the wake-up lead time for this event (wins over the series) or for the whole series (clears this event's
    /// own). Null goes back one step: this event's own goes, or with <paramref name="wholeSeries"/> the series' too.
    /// </summary>
    public async Task SetWakeLeadAsync(CalendarEvent e, int? minutes, bool wholeSeries)
    {
        if (wholeSeries)
        {
            await UpdateSeriesAsync(e, s => s with { WakeLeadMinutes = minutes });
        }

        await UpdateOverlayAsync(e, o => o with { WakeLeadMinutes = wholeSeries ? null : minutes });
    }

    public async Task SetHiddenAsync(CalendarEvent e, bool hidden, bool wholeSeries)
    {
        if (wholeSeries || !hidden)
        {
            await UpdateSeriesAsync(e, s => s with { Hidden = hidden && wholeSeries });
        }

        await UpdateOverlayAsync(e, o => o with { Hidden = hidden && !wholeSeries });
    }

    /// <summary>Number of stored occurrences in the event's series (decides whether to offer "whole series").</summary>
    public int SeriesCount(CalendarEvent e) => store.EventsForSource(e.SourceId).Count(x => x.SeriesKey == e.SeriesKey);

    public async Task DeleteManualAsync(CalendarEvent e, bool onlyThisOccurrence)
    {
        if (e.ManualId is not { } id)
        {
            return;
        }

        if (onlyThisOccurrence)
        {
            var def = store.GetManual(id);
            var zone = def is null ? clock.LocalTimeZone : FindZone(def.TimeZoneId) ?? clock.LocalTimeZone;
            await manual.SkipOccurrenceAsync(id, e.LocalStartDate(zone));
        }
        else
        {
            await manual.DeleteAsync(id);
        }
    }

    /// <summary>
    /// Swipe left on an event: deletes one of your own events (only this occurrence of a repeating one) or hides
    /// a subscribed calendar's event (a feed can't be changed from here). Returns the toast text and an undo.
    /// </summary>
    public async Task<(string Message, Func<Task> Undo)> SwipeAwayAsync(CalendarEvent e)
    {
        if (IsManual(e) && e.ManualId is { } id && store.GetManual(id) is { } def)
        {
            var series = def.Repeat.Repeats;
            await DeleteManualAsync(e, onlyThisOccurrence: series);
            return (series ? L["Event_DeletedOne"] : L["Event_Deleted"], () => manual.SaveAsync(def, MyEventsName));
        }

        await SetHiddenAsync(e, true, wholeSeries: false);
        return (L["Event_HiddenToast"], () => SetHiddenAsync(e, false, wholeSeries: false));
    }

    /// <summary>What swiping an event does: "Delete" for your own events, "Hide" for a calendar's.</summary>
    public bool SwipeDeletes(CalendarEvent e) => IsManual(e);

    private async Task UpdateOverlayAsync(CalendarEvent e, Func<EventOverlay, EventOverlay> change)
    {
        var existing = store.GetOverlay(e.Id) ?? new EventOverlay { Id = e.Id, SourceId = e.SourceId };
        var updated = change(existing) with
        {
            // Re-match hints: let the overlay follow the event if the feed moves it (see SyncDiff).
            Title = e.Title,
            CourseCode = e.CourseCode,
            LocalDate = e.LocalStartDate(clock.LocalTimeZone),
            UpdatedAt = clock.GetUtcNow(),
        };
        if (updated.IsEmpty && store.GetOverlay(e.Id) is null)
        {
            return;
        }

        await store.SaveOverlayAsync(updated);
    }

    private Task UpdateSeriesAsync(CalendarEvent e, Func<SeriesOverlay, SeriesOverlay> change)
    {
        var existing = store.GetSeriesOverlay(e) ?? new SeriesOverlay
        {
            Id = SeriesOverlay.MakeId(e.SourceId, e.SeriesKey),
            SourceId = e.SourceId,
            SeriesKey = e.SeriesKey,
        };
        var updated = change(existing) with { UpdatedAt = clock.GetUtcNow() };
        return updated.IsEmpty && store.GetSeriesOverlay(e) is null ? Task.CompletedTask : store.SaveSeriesOverlayAsync(updated);
    }

    private static TimeZoneInfo? FindZone(string? id) =>
        id is not null && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone : null;
}
