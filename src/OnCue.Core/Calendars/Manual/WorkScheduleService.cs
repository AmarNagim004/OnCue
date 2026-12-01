using OnCue.Core.Calendars.Sync;
using OnCue.Core.Storage;

namespace OnCue.Core.Calendars.Manual;

/// <summary>What the schedule editor saves: the calendar's name and colour, the schedule, and per day whether it may wake you.</summary>
public sealed record WorkScheduleDraft
{
    public required string Name { get; init; }

    public string? Color { get; init; }

    public string? Place { get; init; }

    public IReadOnlyList<WorkShift> Shifts { get; init; } = [];

    /// <summary>Working days on which wake-up rules may not ring ("may wake me" off).</summary>
    public IReadOnlyCollection<DayOfWeek> NoWakeDays { get; init; } = [];
}

/// <summary>
/// Work schedule calendars (Settings → Calendars → Add → Work schedule). Each schedule is its own calendar; its
/// shifts are expanded through the manual-event pipeline and diffed like a subscription, so notes, colours, reminders
/// and wake-up rules treat them like any other event (DECISIONS §18).
/// </summary>
public sealed class WorkScheduleService(CalendarStore store, TimeProvider clock)
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Creates a new work schedule calendar, or updates the one with <paramref name="id"/>.</summary>
    public async Task<CalendarSource> SaveAsync(Guid? id, WorkScheduleDraft draft)
    {
        await store.EnsureLoadedAsync().ConfigureAwait(false);
        var now = clock.GetUtcNow();
        var source = id is { } existingId ? store.GetSource(existingId) : null;
        var name = string.IsNullOrWhiteSpace(draft.Name) ? source?.Name ?? "Work" : draft.Name.Trim();
        source = source is null
            ? new CalendarSource
            {
                Id = Guid.NewGuid(),
                Name = name,
                Kind = SourceKind.WorkSchedule,
                Color = draft.Color ?? EventColors.NextUnused(store.Sources.Select(s => s.Color)),
                DefaultReminders = store.Settings.Reminders.NewCalendarDefaults,
                LastOutcome = SyncOutcome.Success,
                CreatedAt = now,
                UpdatedAt = now,
            }
            : source with { Name = name, Color = draft.Color ?? source.Color, UpdatedAt = now };
        await store.SaveSourceAsync(source).ConfigureAwait(false);

        var previous = store.GetSchedule(source.Id);
        var today = Today(now);
        var schedule = new WorkSchedule
        {
            Id = source.Id,
            Place = string.IsNullOrWhiteSpace(draft.Place) ? null : draft.Place.Trim(),
            TimeZoneId = previous?.TimeZoneId ?? ManualEvent.LocalZoneId(clock.LocalTimeZone),
            StartsOn = previous?.StartsOn ?? today,
            Shifts = [.. draft.Shifts.GroupBy(s => s.Day).Select(g => g.Last()).OrderBy(s => ((int)s.Day + 6) % 7)],
            DaysOff = previous?.DaysOff ?? [],
            CreatedAt = previous?.CreatedAt ?? now,
            UpdatedAt = now,
        };
        await store.SaveScheduleAsync(schedule).ConfigureAwait(false);

        // "May wake me" lives on each day's series overlay, the same switch as "Don't wake me for this series".
        foreach (var day in Enum.GetValues<DayOfWeek>())
        {
            var exclude = schedule.ShiftOn(day) is not null && draft.NoWakeDays.Contains(day);
            await SetSeriesWakeAsync(source.Id, day, exclude, now).ConfigureAwait(false);
        }

        await RegenerateAsync(source.Id).ConfigureAwait(false);
        return source;
    }

    /// <summary>False when wake-up rules skip this day of the schedule.</summary>
    public bool MayWake(Guid scheduleId, DayOfWeek day) =>
        store.GetSeriesOverlay(scheduleId, WorkSchedule.SeriesKey(scheduleId, day))?.ExcludeFromWakeUp != true;

    /// <summary>"Day off": no shift on that date (or the shift is back when <paramref name="off"/> is false).</summary>
    public async Task SetDayOffAsync(Guid scheduleId, DateOnly date, bool off)
    {
        if (store.GetSchedule(scheduleId) is not { } schedule)
        {
            return;
        }

        var days = schedule.DaysOff.Where(d => d != date).ToList();
        if (off)
        {
            days.Add(date);
        }

        await store.SaveScheduleAsync(schedule with { DaysOff = [.. days.Order()], UpdatedAt = clock.GetUtcNow() }).ConfigureAwait(false);
        await RegenerateAsync(scheduleId).ConfigureAwait(false);
    }

    /// <summary>The schedule's date of an occurrence (its local start date, in the schedule's zone).</summary>
    public DateOnly DateOf(CalendarEvent e)
    {
        var zone = store.GetSchedule(e.SourceId) is { } s && TimeZoneInfo.TryFindSystemTimeZoneById(s.TimeZoneId, out var z) ? z : clock.LocalTimeZone;
        return e.LocalStartDate(zone);
    }

    /// <summary>Re-expands every schedule (on app start, so the window moves forward).</summary>
    public async Task RegenerateAllAsync()
    {
        await store.EnsureLoadedAsync().ConfigureAwait(false);
        foreach (var source in store.Sources.Where(s => s.Kind == SourceKind.WorkSchedule))
        {
            await RegenerateAsync(source.Id).ConfigureAwait(false);
        }
    }

    /// <summary>Re-expands one schedule into occurrences (after a change, or a rename: the calendar name is the shifts' title).</summary>
    public async Task RegenerateAsync(Guid scheduleId)
    {
        await store.EnsureLoadedAsync().ConfigureAwait(false);
        if (store.GetSource(scheduleId) is not { Kind: SourceKind.WorkSchedule } source || store.GetSchedule(scheduleId) is not { } schedule)
        {
            return;
        }

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var now = clock.GetUtcNow();
            var events = Expand(source, schedule, now);
            var plan = SyncDiff.Compute(store.EventsForSource(source.Id), events, store.OverlaysForSource(source.Id), now, clock.LocalTimeZone);
            await store.ApplySyncAsync(plan).ConfigureAwait(false);
            await store.SaveSourceAsync((store.GetSource(source.Id) ?? source) with { EventCount = events.Count, LastSuccessAt = now }).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The schedule as an .ics file (one weekly event per working day).</summary>
    public string Export(Guid scheduleId) =>
        store.GetSource(scheduleId) is { } source && store.GetSchedule(scheduleId) is { } schedule
            ? ManualEventIcs.Serialize(schedule.ToManualEvents(source.Name), source.Name)
            : string.Empty;

    internal static IReadOnlyList<CalendarEvent> Expand(CalendarSource source, WorkSchedule schedule, DateTimeOffset now)
    {
        var definitions = schedule.ToManualEvents(source.Name);
        if (definitions.Count == 0)
        {
            return [];
        }

        // Shifts are the calendar's events, not "My events": no ManualId (that opens the event editor).
        return ManualEventService.Expand(source.Id, definitions, now).Select(e => e with { ManualId = null }).ToList();
    }

    private async Task SetSeriesWakeAsync(Guid scheduleId, DayOfWeek day, bool exclude, DateTimeOffset now)
    {
        var key = WorkSchedule.SeriesKey(scheduleId, day);
        var existing = store.GetSeriesOverlay(scheduleId, key);
        if ((existing?.ExcludeFromWakeUp ?? false) == exclude)
        {
            return;
        }

        var overlay = existing ?? new SeriesOverlay { Id = SeriesOverlay.MakeId(scheduleId, key), SourceId = scheduleId, SeriesKey = key };
        await store.SaveSeriesOverlayAsync(overlay with { ExcludeFromWakeUp = exclude, UpdatedAt = now }).ConfigureAwait(false);
    }

    private DateOnly Today(DateTimeOffset now) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, clock.LocalTimeZone).DateTime);
}
