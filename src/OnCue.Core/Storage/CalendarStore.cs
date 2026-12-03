using System.Text.Json;
using OnCue.Core.Calendars;
using OnCue.Core.Calendars.Sync;

namespace OnCue.Core.Storage;

/// <summary>
/// The app's calendar data: sources, event occurrences and overlays. Loaded once into memory (a timetable is
/// a few thousand occurrences at most) and written through to the platform store. Raises <see cref="Changed"/>
/// after every write so screens refresh.
/// </summary>
public sealed class CalendarStore(IKeyValueStore storage, ISecureStore secrets)
{
    public const string SourcesCollection = "sources";
    public const string EventsCollection = "events";
    public const string OverlaysCollection = "overlays";
    public const string SettingsCollection = "settings";
    public const string ManualCollection = "manual";
    public const string SeriesCollection = "series";
    public const string SchedulesCollection = "schedules";

    private readonly Dictionary<Guid, CalendarSource> _sources = [];
    private readonly Dictionary<string, CalendarEvent> _events = new(StringComparer.Ordinal);
    private readonly Dictionary<string, EventOverlay> _overlays = new(StringComparer.Ordinal);
    private readonly Dictionary<Guid, Calendars.Manual.ManualEvent> _manual = [];
    private readonly Dictionary<string, SeriesOverlay> _series = new(StringComparer.Ordinal);
    private readonly Dictionary<Guid, Calendars.Manual.WorkSchedule> _schedules = [];
    private readonly Lock _gate = new();

    // Events sorted by start, rebuilt lazily after any event change, so range queries don't scan everything.
    private CalendarEvent[]? _byStart;
    private TimeSpan _longest;
    private readonly SemaphoreSlim _loadGate = new(1, 1);
    private AppSettings _settings = new();

    public bool IsLoaded { get; private set; }

    public event Action? Changed;

    public Task EnsureLoadedAsync() => IsLoaded ? Task.CompletedTask : LoadAsync(force: false);

    /// <summary>Reads everything from storage again (after account sync wrote changes from another device).</summary>
    public Task ReloadAsync() => LoadAsync(force: true);

    private async Task LoadAsync(bool force)
    {
        await _loadGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (IsLoaded && !force)
            {
                return;
            }

            var sources = await LoadAsync(SourcesCollection, CoreJson.Default.CalendarSource).ConfigureAwait(false);
            var events = await LoadAsync(EventsCollection, CoreJson.Default.CalendarEvent).ConfigureAwait(false);
            var overlays = await LoadAsync(OverlaysCollection, CoreJson.Default.EventOverlay).ConfigureAwait(false);
            var settings = await LoadAsync(SettingsCollection, CoreJson.Default.AppSettings).ConfigureAwait(false);
            var manual = await LoadAsync(ManualCollection, CoreJson.Default.ManualEvent).ConfigureAwait(false);
            var series = await LoadAsync(SeriesCollection, CoreJson.Default.SeriesOverlay).ConfigureAwait(false);
            var schedules = await LoadAsync(SchedulesCollection, CoreJson.Default.WorkSchedule).ConfigureAwait(false);
            lock (_gate)
            {
                _sources.Clear();
                _events.Clear();
                _overlays.Clear();
                _manual.Clear();
                _series.Clear();
                _schedules.Clear();
                foreach (var s in sources)
                {
                    _sources[s.Id] = s;
                }

                foreach (var e in events)
                {
                    _events[e.Id] = e;
                }

                _byStart = null;

                foreach (var o in overlays)
                {
                    _overlays[o.Id] = o;
                }

                _settings = settings.FirstOrDefault() ?? new AppSettings();
                foreach (var m in manual)
                {
                    _manual[m.Id] = m;
                }

                foreach (var s in series)
                {
                    _series[s.Id] = s;
                }

                foreach (var w in schedules)
                {
                    _schedules[w.Id] = w;
                }
                IsLoaded = true;
            }
        }
        finally
        {
            _loadGate.Release();
        }

        Changed?.Invoke();
    }

    // ---------------------------------------------------------------- Reads

    public IReadOnlyList<CalendarSource> Sources
    {
        get
        {
            lock (_gate)
            {
                return _sources.Values.OrderBy(s => s.CreatedAt).ToList();
            }
        }
    }

    public AppSettings Settings
    {
        get
        {
            lock (_gate)
            {
                return _settings;
            }
        }
    }

    public CalendarSource? GetSource(Guid id)
    {
        lock (_gate)
        {
            return _sources.GetValueOrDefault(id);
        }
    }

    public CalendarEvent? GetEvent(string id)
    {
        lock (_gate)
        {
            return _events.GetValueOrDefault(id);
        }
    }

    public EventOverlay? GetOverlay(string id)
    {
        lock (_gate)
        {
            return _overlays.GetValueOrDefault(id);
        }
    }

    public IReadOnlyList<CalendarEvent> EventsForSource(Guid sourceId)
    {
        lock (_gate)
        {
            return _events.Values.Where(e => e.SourceId == sourceId).ToList();
        }
    }

    public IReadOnlyList<EventOverlay> OverlaysForSource(Guid sourceId)
    {
        lock (_gate)
        {
            return _overlays.Values.Where(o => o.SourceId == sourceId).ToList();
        }
    }

    /// <summary>
    /// Visible events overlapping [from, to): enabled sources only, hidden events (overlay) left out unless
    /// <paramref name="includeHidden"/>. Sorted by start, all-day first.
    /// </summary>
    public IReadOnlyList<CalendarEvent> EventsBetween(DateTimeOffset from, DateTimeOffset to, TimeZoneInfo zone, bool includeHidden = false)
    {
        lock (_gate)
        {
            var enabled = _sources.Values.Where(s => s.Enabled).Select(s => s.Id).ToHashSet();
            return CandidatesLocked(from, to)
                .Where(e => enabled.Contains(e.SourceId) && e.Overlaps(from, to, zone))
                .Where(e => includeHidden || !IsHiddenLocked(e))
                .OrderByDescending(e => e.IsAllDay)
                .ThenBy(e => e.Start)
                .ThenBy(e => e.Title, StringComparer.CurrentCulture)
                .ToList();
        }
    }

    /// <summary>Local dates (in <paramref name="zone"/>) between from and to that have at least one visible event.</summary>
    public IReadOnlyDictionary<DateOnly, IReadOnlyList<string>> BusyDays(DateOnly from, DateOnly to, TimeZoneInfo zone)
    {
        var start = ToInstant(from, zone);
        var end = ToInstant(to.AddDays(1), zone);
        var result = new Dictionary<DateOnly, IReadOnlyList<string>>();
        foreach (var group in EventsBetween(start, end, zone).GroupBy(e => e.LocalStartDate(zone)))
        {
            result[group.Key] = group.Select(e => ColorFor(e)).Distinct().Take(3).ToList();
        }

        return result;
    }

    public string ColorFor(CalendarEvent e)
    {
        lock (_gate)
        {
            if (_overlays.TryGetValue(e.Id, out var o) && o.Color is not null)
            {
                return o.Color;
            }

            if (e.Color is not null)
            {
                return e.Color;
            }

            return _sources.TryGetValue(e.SourceId, out var s) ? s.Color : EventColors.Default;
        }
    }

    public static DateTimeOffset ToInstant(DateOnly date, TimeZoneInfo zone)
    {
        var local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }

    // ---------------------------------------------------------------- Writes

    public async Task SaveSourceAsync(CalendarSource source)
    {
        lock (_gate)
        {
            _sources[source.Id] = source;
        }

        await WriteAsync(SourcesCollection, [Put(source.Id.ToString("N"), source, CoreJson.Default.CalendarSource)], []).ConfigureAwait(false);
        Changed?.Invoke();
    }

    /// <summary>Deletes the source, its events, its overlays and its secret.</summary>
    public async Task DeleteSourceAsync(Guid sourceId)
    {
        CalendarSource? source;
        List<string> eventIds;
        List<string> overlayIds;
        List<string> seriesIds;
        List<string> manualIds = [];
        List<string> scheduleIds = [];
        lock (_gate)
        {
            _sources.Remove(sourceId, out source);
            eventIds = _events.Values.Where(e => e.SourceId == sourceId).Select(e => e.Id).ToList();
            overlayIds = _overlays.Values.Where(o => o.SourceId == sourceId).Select(o => o.Id).ToList();
            seriesIds = _series.Values.Where(s => s.SourceId == sourceId).Select(s => s.Id).ToList();
            foreach (var id in seriesIds)
            {
                _series.Remove(id);
            }

            if (source?.Kind == SourceKind.Manual)
            {
                manualIds = _manual.Keys.Select(k => k.ToString("N")).ToList();
                _manual.Clear();
            }

            var scheduleDeleted = _schedules.Remove(sourceId);
            if (scheduleDeleted)
            {
                scheduleIds.Add(sourceId.ToString("N"));
            }

            foreach (var id in eventIds)
            {
                _events.Remove(id);
            }

            _byStart = null;

            foreach (var id in overlayIds)
            {
                _overlays.Remove(id);
            }
        }

        await WriteAsync(SourcesCollection, [], [sourceId.ToString("N")]).ConfigureAwait(false);
        await WriteAsync(EventsCollection, [], eventIds).ConfigureAwait(false);
        await WriteAsync(OverlaysCollection, [], overlayIds).ConfigureAwait(false);
        await WriteAsync(SeriesCollection, [], seriesIds).ConfigureAwait(false);
        await WriteAsync(ManualCollection, [], manualIds).ConfigureAwait(false);
        await WriteAsync(SchedulesCollection, [], scheduleIds).ConfigureAwait(false);
        if (source?.SecretRef is not null)
        {
            await secrets.RemoveAsync(source.SecretRef).ConfigureAwait(false);
        }

        Changed?.Invoke();
    }

    public async Task ApplySyncAsync(SyncPlan plan)
    {
        lock (_gate)
        {
            foreach (var id in plan.DeleteEventIds)
            {
                _events.Remove(id);
            }

            foreach (var e in plan.UpsertEvents)
            {
                _events[e.Id] = e;
            }

            _byStart = null;

            foreach (var id in plan.DeleteOverlayIds)
            {
                _overlays.Remove(id);
            }

            foreach (var o in plan.UpsertOverlays)
            {
                _overlays[o.Id] = o;
            }
        }

        await WriteAsync(EventsCollection,
            plan.UpsertEvents.Select(e => Put(e.Id, e, CoreJson.Default.CalendarEvent)).ToList(),
            plan.DeleteEventIds).ConfigureAwait(false);
        await WriteAsync(OverlaysCollection,
            plan.UpsertOverlays.Select(o => Put(o.Id, o, CoreJson.Default.EventOverlay)).ToList(),
            plan.DeleteOverlayIds.Where(id => plan.UpsertOverlays.All(o => o.Id != id)).ToList()).ConfigureAwait(false);
        Changed?.Invoke();
    }

    public async Task SaveOverlayAsync(EventOverlay overlay)
    {
        lock (_gate)
        {
            _overlays[overlay.Id] = overlay;
        }

        await WriteAsync(OverlaysCollection, [Put(overlay.Id, overlay, CoreJson.Default.EventOverlay)], []).ConfigureAwait(false);
        Changed?.Invoke();
    }

    public async Task SaveSettingsAsync(AppSettings settings)
    {
        lock (_gate)
        {
            _settings = settings;
        }

        await WriteAsync(SettingsCollection, [Put(AppSettings.DocumentId, settings, CoreJson.Default.AppSettings)], []).ConfigureAwait(false);
        Changed?.Invoke();
    }

    // ---------------------------------------------------------------- Manual events, series, search

    public IReadOnlyList<Calendars.Manual.ManualEvent> ManualEvents
    {
        get
        {
            lock (_gate)
            {
                return _manual.Values.OrderBy(m => m.LocalStart).ToList();
            }
        }
    }

    public Calendars.Manual.ManualEvent? GetManual(Guid id)
    {
        lock (_gate)
        {
            return _manual.GetValueOrDefault(id);
        }
    }

    public async Task SaveManualAsync(Calendars.Manual.ManualEvent manual)
    {
        lock (_gate)
        {
            _manual[manual.Id] = manual;
        }

        await WriteAsync(ManualCollection, [Put(manual.Id.ToString("N"), manual, CoreJson.Default.ManualEvent)], []).ConfigureAwait(false);
    }

    public async Task DeleteManualAsync(Guid id)
    {
        lock (_gate)
        {
            _manual.Remove(id);
        }

        await WriteAsync(ManualCollection, [], [id.ToString("N")]).ConfigureAwait(false);
    }

    public SeriesOverlay? GetSeriesOverlay(CalendarEvent e) => GetSeriesOverlay(e.SourceId, e.SeriesKey);

    public SeriesOverlay? GetSeriesOverlay(Guid sourceId, string seriesKey)
    {
        lock (_gate)
        {
            return _series.GetValueOrDefault(SeriesOverlay.MakeId(sourceId, seriesKey));
        }
    }

    // ---------------------------------------------------------------- Work schedules

    public Calendars.Manual.WorkSchedule? GetSchedule(Guid id)
    {
        lock (_gate)
        {
            return _schedules.GetValueOrDefault(id);
        }
    }

    public IReadOnlyList<Calendars.Manual.WorkSchedule> Schedules
    {
        get
        {
            lock (_gate)
            {
                return _schedules.Values.ToList();
            }
        }
    }

    public async Task SaveScheduleAsync(Calendars.Manual.WorkSchedule schedule)
    {
        lock (_gate)
        {
            _schedules[schedule.Id] = schedule;
        }

        await WriteAsync(SchedulesCollection, [Put(schedule.Id.ToString("N"), schedule, CoreJson.Default.WorkSchedule)], []).ConfigureAwait(false);
    }

    public async Task SaveSeriesOverlayAsync(SeriesOverlay overlay)
    {
        lock (_gate)
        {
            if (overlay.IsEmpty)
            {
                _series.Remove(overlay.Id);
            }
            else
            {
                _series[overlay.Id] = overlay;
            }
        }

        if (overlay.IsEmpty)
        {
            await WriteAsync(SeriesCollection, [], [overlay.Id]).ConfigureAwait(false);
        }
        else
        {
            await WriteAsync(SeriesCollection, [Put(overlay.Id, overlay, CoreJson.Default.SeriesOverlay)], []).ConfigureAwait(false);
        }

        Changed?.Invoke();
    }

    /// <summary>True when the user hid this occurrence or its whole series.</summary>
    public bool IsHidden(CalendarEvent e)
    {
        lock (_gate)
        {
            return IsHiddenLocked(e);
        }
    }

    /// <summary>
    /// Events that may overlap [from, to): those starting before <c>to</c> and no longer ago than the longest event.
    /// Two days of slack cover all-day events, whose dates are floating (any UTC offset).
    /// </summary>
    private IEnumerable<CalendarEvent> CandidatesLocked(DateTimeOffset from, DateTimeOffset to)
    {
        if (_byStart is null)
        {
            _byStart = [.. _events.Values.OrderBy(e => e.Start)];
            _longest = _byStart.Length == 0 ? TimeSpan.Zero : _byStart.Max(Span);
        }

        var slack = TimeSpan.FromDays(2);
        var lo = LowerBound(_byStart, from - _longest - slack);
        var hi = LowerBound(_byStart, to + slack);
        return new ArraySegment<CalendarEvent>(_byStart, lo, Math.Max(0, hi - lo));

        static TimeSpan Span(CalendarEvent e) =>
            e.IsAllDay && e.StartDate is { } s && e.EndDate is { } d ? TimeSpan.FromDays(d.DayNumber - s.DayNumber) : e.End - e.Start;

        static int LowerBound(CalendarEvent[] sorted, DateTimeOffset value)
        {
            int lo = 0, hi = sorted.Length;
            while (lo < hi)
            {
                var mid = (lo + hi) >>> 1;
                if (sorted[mid].Start < value)
                {
                    lo = mid + 1;
                }
                else
                {
                    hi = mid;
                }
            }

            return lo;
        }
    }

    private bool IsHiddenLocked(CalendarEvent e) =>
        (_overlays.TryGetValue(e.Id, out var o) && o.Hidden) ||
        (_series.TryGetValue(SeriesOverlay.MakeId(e.SourceId, e.SeriesKey), out var s) && s.Hidden);

    /// <summary>Every stored event of enabled sources with its overlay (for search). Hidden events included.</summary>
    public IReadOnlyList<(CalendarEvent Event, EventOverlay? Overlay)> AllEventsWithOverlays()
    {
        lock (_gate)
        {
            var enabled = _sources.Values.Where(s => s.Enabled).Select(s => s.Id).ToHashSet();
            return _events.Values
                .Where(e => enabled.Contains(e.SourceId))
                .Select(e => (e, _overlays.GetValueOrDefault(e.Id)))
                .ToList();
        }
    }

    /// <summary>The location with the user's overrides applied (online on the event or its series, room/floor).</summary>
    public LocationInfo LocationFor(CalendarEvent e) => EventPresentation.Location(e, GetOverlay(e.Id), GetSeriesOverlay(e));

    // ---------------------------------------------------------------- Helpers

    private async Task<List<T>> LoadAsync<T>(string collection, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type)
    {
        var raw = await storage.GetAllAsync(collection).ConfigureAwait(false);
        var result = new List<T>(raw.Count);
        foreach (var json in raw)
        {
            try
            {
                if (JsonSerializer.Deserialize(json, type) is { } value)
                {
                    result.Add(value);
                }
            }
            catch (JsonException)
            {
                // A corrupt document must not take the app down; it is simply skipped.
            }
        }

        return result;
    }

    private static KeyValuePair<string, string> Put<T>(string id, T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type) =>
        new(id, JsonSerializer.Serialize(value, type));

    private Task WriteAsync(string collection, IReadOnlyList<KeyValuePair<string, string>> puts, IReadOnlyList<string> deletes) =>
        puts.Count == 0 && deletes.Count == 0 ? Task.CompletedTask : storage.WriteAsync(collection, puts, deletes);
}
