using OnCue.Core.Calendars.Import;
using OnCue.Core.Calendars.Parsing;
using OnCue.Core.Calendars.Sync;
using OnCue.Core.Storage;

namespace OnCue.Core.Calendars.Manual;

/// <summary>
/// Creates, edits and deletes the user's own events ("My events"). Each change regenerates the occurrences
/// through the iCalendar pipeline and the regular <see cref="SyncDiff"/>, so notes on occurrences behave
/// exactly like notes on imported events.
/// </summary>
public sealed class ManualEventService(CalendarStore store, TimeProvider clock)
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>The "My events" calendar, created on first use.</summary>
    public async Task<CalendarSource> EnsureSourceAsync(string name)
    {
        await store.EnsureLoadedAsync().ConfigureAwait(false);
        if (store.Sources.FirstOrDefault(s => s.Kind == SourceKind.Manual) is { } existing)
        {
            return existing;
        }

        var now = clock.GetUtcNow();
        var source = new CalendarSource
        {
            Id = Guid.NewGuid(),
            Name = name,
            Kind = SourceKind.Manual,
            Color = EventColors.NextUnused(store.Sources.Select(s => s.Color)),
            DefaultReminders = store.Settings.Reminders.NewCalendarDefaults,
            LastOutcome = SyncOutcome.Success,
            CreatedAt = now,
            UpdatedAt = now,
        };
        await store.SaveSourceAsync(source).ConfigureAwait(false);
        return source;
    }

    public CalendarSource? Source => store.Sources.FirstOrDefault(s => s.Kind == SourceKind.Manual);

    public async Task SaveAsync(ManualEvent manual, string calendarName)
    {
        await EnsureSourceAsync(calendarName).ConfigureAwait(false);
        var now = clock.GetUtcNow();
        var existing = store.GetManual(manual.Id);
        await store.SaveManualAsync(manual with
        {
            CreatedAt = existing?.CreatedAt ?? now,
            UpdatedAt = now,
        }).ConfigureAwait(false);
        await RegenerateAsync().ConfigureAwait(false);
    }

    public async Task DeleteAsync(Guid id)
    {
        await store.DeleteManualAsync(id).ConfigureAwait(false);
        await RegenerateAsync().ConfigureAwait(false);
    }

    /// <summary>Deletes one occurrence of a repeating event (adds an EXDATE).</summary>
    public async Task SkipOccurrenceAsync(Guid id, DateOnly localDate)
    {
        if (store.GetManual(id) is not { } manual)
        {
            return;
        }

        await store.SaveManualAsync(manual with
        {
            SkippedDates = [.. manual.SkippedDates.Append(localDate).Distinct().Order()],
            UpdatedAt = clock.GetUtcNow(),
        }).ConfigureAwait(false);
        await RegenerateAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Re-expands every definition into occurrences for the current window. Called after each change and on app
    /// start (so the window moves forward over time).
    /// </summary>
    public async Task RegenerateAsync()
    {
        await store.EnsureLoadedAsync().ConfigureAwait(false);
        if (Source is not { } source)
        {
            return;
        }

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var now = clock.GetUtcNow();
            var definitions = store.ManualEvents;
            var events = definitions.Count == 0 ? [] : Expand(source.Id, definitions, now);
            var plan = SyncDiff.Compute(store.EventsForSource(source.Id), events, store.OverlaysForSource(source.Id), now, clock.LocalTimeZone);
            await store.ApplySyncAsync(plan).ConfigureAwait(false);
            await store.SaveSourceAsync(source with { EventCount = events.Count, LastSuccessAt = now, UpdatedAt = now }).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Runs one throwaway event through the iCalendar pipeline so the first real save doesn't pay for loading
    /// Ical.Net and the time-zone database (noticeable on phones). Call off the UI thread.
    /// </summary>
    public static void WarmUp(TimeProvider clock)
    {
        var now = clock.GetLocalNow().DateTime;
        _ = Expand(Guid.Empty, [new ManualEvent
        {
            Id = Guid.Empty,
            Title = "warm-up",
            LocalStart = now,
            LocalEnd = now.AddHours(1),
            TimeZoneId = ManualEvent.LocalZoneId(clock.LocalTimeZone),
            Repeat = new RepeatRule { Frequency = RepeatFrequency.Weekly, End = RepeatEnd.AfterCount, Count = 2 },
        }], clock.GetUtcNow());
    }

    public string Export(string calendarName) => ManualEventIcs.Serialize(store.ManualEvents, calendarName);

    internal static IReadOnlyList<CalendarEvent> Expand(Guid sourceId, IReadOnlyList<ManualEvent> definitions, DateTimeOffset now)
    {
        var (start, end) = ImportOptions.DefaultWindow(now);
        var text = ManualEventIcs.Serialize(definitions, "OnCue");
        var imported = IcsImporter.Import(text, new ImportOptions
        {
            SourceId = sourceId,
            Identity = IdentityStrategy.Uid,
            WindowStart = start.AddDays(-335), // keep about a year of your own history
            WindowEnd = end,
        });

        var byId = definitions.ToDictionary(d => d.Id.ToString("N"), StringComparer.Ordinal);
        return imported.Events.Select(e =>
        {
            var uid = e.SeriesKey["u:".Length..];
            if (!byId.TryGetValue(uid, out var def))
            {
                return e;
            }

            return e with
            {
                ManualId = def.Id,
                Color = def.Color,
                ReminderOffsets = def.ReminderOffsets,
                Location = LocationOf(def),
            };
        }).ToList();
    }

    /// <summary>Room + floor fields become a structured room (floor parsed from HR-style codes when not given).</summary>
    public static LocationInfo LocationOf(ManualEvent def)
    {
        var room = def.Room?.Trim();
        var place = def.Place?.Trim();
        if (string.IsNullOrEmpty(room))
        {
            return string.IsNullOrEmpty(place) ? LocationInfo.None : GenericLocationParser.Instance.Parse(place);
        }

        if (room.Equals("online", StringComparison.OrdinalIgnoreCase))
        {
            return LocationInfo.Online with { Raw = room };
        }

        var parsed = HrLocationParser.TryParseRoom(room, out var hr)
            ? hr with { Floor = def.Floor ?? hr.Floor, Address = string.IsNullOrEmpty(place) ? hr.Address : place }
            : new Room { Code = room, Floor = def.Floor, Address = string.IsNullOrEmpty(place) ? null : place };
        return new LocationInfo { Kind = LocationKind.Rooms, Rooms = [parsed], Raw = ManualEventIcs.LocationText(def) };
    }
}
