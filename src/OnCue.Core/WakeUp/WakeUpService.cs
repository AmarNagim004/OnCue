using System.Globalization;
using System.Text.Json;
using OnCue.Core.Abstractions;
using OnCue.Core.Alarms;
using OnCue.Core.Calendars;
using OnCue.Core.Calendars.Sync;
using OnCue.Core.Reminders;
using OnCue.Core.Storage;

namespace OnCue.Core.WakeUp;

/// <summary>
/// Keeps the generated wake-up alarms equal to the rules and the calendar. Regenerates (debounced) after every
/// data change, right away after a rule or guard-rail change, on start, resume and the 15-minute tick (the window
/// rolls forward), and from background refresh. After a sync that changed events it sends a quiet notice when
/// the first event of today or tomorrow moved or disappeared.
/// </summary>
public sealed class WakeUpService : IDisposable
{
    public const string Collection = "wakeup";

    /// <summary>Notification ids of the notices (outside the reminder range, so a reminder reschedule never cancels them).</summary>
    public const int NoticeTodayId = ReminderPlanner.IdBase - 3;
    public const int NoticeTomorrowId = ReminderPlanner.IdBase - 4;

    private static readonly TimeSpan Debounce = TimeSpan.FromSeconds(1.5);

    private readonly CalendarStore _store;
    private readonly AlarmService _alarms;
    private readonly INotificationScheduler _notifications;
    private readonly IKeyValueStore _storage;
    private readonly TimeProvider _clock;
    private readonly CalendarSyncService? _sync;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Lock _lock = new();
    private WakeUpSettings _settings = new();
    private IReadOnlyList<WakeUpDayPlan> _plan = [];
    private ITimer? _debounce;
    private bool _loaded;
    private bool _started;
    private bool _syncChanged;
    private readonly Dictionary<DateOnly, IReadOnlyDictionary<string, WakeUpMark>> _marks = [];
    private DateOnly _marksToday;

    public WakeUpService(CalendarStore store, AlarmService alarms, INotificationScheduler notifications, IKeyValueStore storage,
        TimeProvider clock, CalendarSyncService? sync = null)
    {
        _store = store;
        _alarms = alarms;
        _notifications = notifications;
        _storage = storage;
        _clock = clock;
        _sync = sync;
        _alarms.Changed += InvalidateMarks;
        _store.Changed += InvalidateMarks;
        if (_sync is not null)
        {
            _sync.Synced += OnSynced;
        }
    }

    public WakeUpStrings Strings { get; set; } = WakeUpStrings.English;

    public WakeUpSettings Settings
    {
        get
        {
            lock (_lock)
            {
                return _settings;
            }
        }
    }

    /// <summary>Per rule and day (today and the next <see cref="WakeUpPlanner.DaysAhead"/> days), as last generated.</summary>
    public IReadOnlyList<WakeUpDayPlan> LastPlan
    {
        get
        {
            lock (_lock)
            {
                return _plan;
            }
        }
    }

    /// <summary>Raised after settings changed or alarms were regenerated.</summary>
    public event Action? Changed;

    /// <summary>The marks on events (<see cref="MarkFor"/>) may have changed: events, overlays, alarms or settings.</summary>
    public event Action? MarksChanged;

    public async Task EnsureLoadedAsync()
    {
        if (_loaded)
        {
            return;
        }

        foreach (var json in await _storage.GetAllAsync(Collection).ConfigureAwait(false))
        {
            try
            {
                if (JsonSerializer.Deserialize(json, CoreJson.Default.WakeUpSettings) is { } s)
                {
                    lock (_lock)
                    {
                        _settings = s;
                    }
                }
            }
            catch (JsonException)
            {
                // A corrupt document: start without rules rather than crash.
            }
        }

        _loaded = true;
    }

    /// <summary>Reads the rules from storage again (account sync brought changes from another device) and regenerates.</summary>
    public async Task ReloadAsync()
    {
        _loaded = false;
        lock (_lock)
        {
            _settings = new WakeUpSettings();
        }

        await EnsureLoadedAsync().ConfigureAwait(false);
        RaiseChanged();
        RequestRegenerate();
    }

    /// <summary>Starts following data changes and generates now. Safe to call more than once.</summary>
    public void Start()
    {
        lock (_lock)
        {
            if (_started)
            {
                return;
            }

            _started = true;
            _debounce = _clock.CreateTimer(_ => _ = SafeRegenerateAsync(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        _store.Changed += RequestRegenerate;
        RequestRegenerate();
    }

    /// <summary>Coalesces bursts of changes (a sync writes several times) into one regeneration.</summary>
    public void RequestRegenerate()
    {
        InvalidateMarks();
        lock (_lock)
        {
            _debounce?.Change(Debounce, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>A sync changed events: the next regeneration tells the user when the first event of today or tomorrow moved.</summary>
    public void OnSynced(SyncReport report)
    {
        lock (_lock)
        {
            _syncChanged = true;
        }

        RequestRegenerate();
    }

    public async Task<IReadOnlyList<WakeUpDayPlan>> RegenerateAsync()
    {
        IReadOnlyList<WakeUpNotice> notices;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await EnsureLoadedAsync().ConfigureAwait(false);
            await _store.EnsureLoadedAsync().ConfigureAwait(false);
            bool notify;
            lock (_lock)
            {
                notify = _syncChanged;
                _syncChanged = false;
            }

            var now = _clock.GetUtcNow();
            var zone = _clock.LocalTimeZone;
            var plan = WakeUpPlanner.Plan(Candidates(now, zone), Settings, now, zone);
            var changes = await _alarms.ApplyWakeUpAsync((existing, runtime) => WakeUpPlanner.Reconcile(plan, existing, runtime, now, zone, notify))
                .ConfigureAwait(false);
            notices = changes.Notices;
            lock (_lock)
            {
                _plan = plan;
            }
        }
        finally
        {
            _gate.Release();
        }

        await SendNoticesAsync(notices).ConfigureAwait(false);
        RaiseChanged();
        return LastPlan;
    }

    // ---------------------------------------------------------------- Rules and guard rails

    public WakeUpRule? GetRule(Guid id) => Settings.Rules.FirstOrDefault(r => r.Id == id);

    public Task SaveRuleAsync(WakeUpRule rule)
    {
        var now = _clock.GetUtcNow();
        var normalized = rule.Normalized() with { CreatedAt = rule.CreatedAt == default ? now : rule.CreatedAt, UpdatedAt = now };
        return SaveSettingsAsync(s => s with
        {
            Rules = s.Rules.Any(r => r.Id == rule.Id)
                ? s.Rules.Select(r => r.Id == rule.Id ? normalized : r).ToList()
                : [.. s.Rules, normalized],
        });
    }

    public Task SetRuleEnabledAsync(Guid id, bool enabled) =>
        GetRule(id) is { } rule && rule.Enabled != enabled ? SaveRuleAsync(rule with { Enabled = enabled }) : Task.CompletedTask;

    public Task DeleteRuleAsync(Guid id) => SaveSettingsAsync(s => s with { Rules = s.Rules.Where(r => r.Id != id).ToList() });

    /// <summary>"Skip tomorrow" (or any day): no wake-up alarms that day.</summary>
    public Task SetSkipAsync(DateOnly day, bool skip) => SaveSettingsAsync(s => s with
    {
        SkipDates = skip ? [.. s.SkipDates.Where(d => d != day), day] : s.SkipDates.Where(d => d != day).ToList(),
    });

    public bool IsSkipped(DateOnly day) => Settings.SkipDates.Contains(day);

    /// <summary>Saves the settings and regenerates right away (no notices: the user made this change).</summary>
    public async Task SaveSettingsAsync(Func<WakeUpSettings, WakeUpSettings> change)
    {
        await EnsureLoadedAsync().ConfigureAwait(false);
        var today = DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);
        WakeUpSettings updated;
        lock (_lock)
        {
            updated = change(_settings).Pruned(today) with { UpdatedAt = _clock.GetUtcNow() };
            _settings = updated;
        }

        await _storage.WriteAsync(Collection, [new(WakeUpSettings.DocumentId, JsonSerializer.Serialize(updated, CoreJson.Default.WakeUpSettings))], [])
            .ConfigureAwait(false);
        RaiseChanged();
        await SafeRegenerateAsync().ConfigureAwait(false);
    }

    /// <summary>Puts a generated alarm back to what its rule says.</summary>
    public async Task ResetAlarmAsync(Guid alarmId)
    {
        await _alarms.ClearWakeUpEditsAsync(alarmId).ConfigureAwait(false);
        await SafeRegenerateAsync().ConfigureAwait(false);
    }

    // ---------------------------------------------------------------- Reading the plan

    /// <summary>What a rule (saved or a draft in the editor) would do over the coming days, without changing anything.</summary>
    public IReadOnlyList<WakeUpDayPlan> Preview(WakeUpRule rule)
    {
        var now = _clock.GetUtcNow();
        var zone = _clock.LocalTimeZone;
        var settings = Settings with { Rules = [rule.Normalized() with { Enabled = true }] };
        return WakeUpPlanner.Plan(Candidates(now, zone), settings, now, zone);
    }

    /// <summary>The generated alarms for a day (all rules), in ring order.</summary>
    public IReadOnlyList<Alarm> AlarmsFor(DateOnly day) =>
        _alarms.Alarms.Where(a => a.WakeUp?.Day == day).OrderBy(a => a.Date).ThenBy(a => a.Time).ToList();

    /// <summary>The plan of the day's earliest first event across rules (null when no rule covers that day).</summary>
    public WakeUpDayPlan? DayPlan(DateOnly day)
    {
        var plans = LastPlan.Where(p => p.Day == day).ToList();
        return plans.Where(p => p.Anchor is not null).MinBy(p => p.Anchor!.Start) ?? plans.FirstOrDefault();
    }

    // ---------------------------------------------------------------- Marks on events

    /// <summary>
    /// Whether <paramref name="e"/> is the first event of its day for a wake-up rule, with that day's alarms: the
    /// mark on the calendar and the sheet's alarm section. Null when it doesn't wake you. Skipped days and vacation
    /// still give a mark (<see cref="WakeUpMark.Off"/>), so the user sees it's switched off rather than missing.
    /// </summary>
    public WakeUpMark? MarkFor(CalendarEvent e)
    {
        if (e.IsAllDay || Settings.Rules.All(r => !r.Enabled))
        {
            return null;
        }

        var zone = _clock.LocalTimeZone;
        var day = e.LocalStartDate(zone);
        return MarksFrom(WeekStart(day), zone).GetValueOrDefault(e.Id);
    }

    /// <summary>The marks of the seven days from <paramref name="start"/> (a Monday), cached until something changes.</summary>
    private IReadOnlyDictionary<string, WakeUpMark> MarksFrom(DateOnly start, TimeZoneInfo zone)
    {
        var now = _clock.GetUtcNow();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        lock (_lock)
        {
            if (_marksToday != today)
            {
                _marks.Clear();
                _marksToday = today;
            }

            if (_marks.TryGetValue(start, out var cached))
            {
                return cached;
            }
        }

        var marks = ComputeMarks(start, start.AddDays(6), today, now, zone);
        lock (_lock)
        {
            if (_marksToday == today)
            {
                _marks[start] = marks;
            }
        }

        return marks;
    }

    private Dictionary<string, WakeUpMark> ComputeMarks(DateOnly first, DateOnly last, DateOnly today, DateTimeOffset now, TimeZoneInfo zone)
    {
        var marks = new Dictionary<string, WakeUpMark>(StringComparer.Ordinal);
        if (last < today)
        {
            return marks;
        }

        first = first < today ? today : first;
        var settings = Settings;
        // Plan as if nothing were skipped, so a skipped day still knows its first event.
        var open = settings with { SkipDates = [], Vacation = false, VacationUntil = null };
        var plans = WakeUpPlanner.Plan(Candidates(first, last, zone), open, now, zone, first, last);
        var horizon = today.AddDays(WakeUpPlanner.DaysAhead);
        foreach (var day in plans.Where(p => p.Anchor is not null).GroupBy(p => p.Day))
        {
            var plan = day.MinBy(p => p.Anchor!.Start)!;
            var anchor = plan.Anchor!;
            var stored = day.Key <= horizon
                ? AlarmsFor(day.Key).Where(a => a.WakeUp!.EventId == anchor.Id).ToList()
                : [];
            var all = stored.Count > 0
                ? stored.Where(a => a.Date is not null).Select(a => AlarmSchedule.At(a.Date!.Value, a.Time, zone)).ToList()
                : plan.Times.ToList();
            if (all.Count > 0 && all.All(t => t <= now))
            {
                continue; // already rung (earlier today): nothing left to show
            }

            var off = settings.SkipDates.Contains(day.Key) || settings.IsOnVacation(day.Key) || (stored.Count > 0 && stored.All(a => !a.Enabled));
            var times = stored.Count > 0
                ? stored.Where(a => a.Enabled && a.Date is not null).Select(a => AlarmSchedule.At(a.Date!.Value, a.Time, zone)).Order().ToList()
                : plan.Times.ToList();
            marks[anchor.Id] = new WakeUpMark(plan, stored, times, off, Armed: stored.Count > 0);
        }

        return marks;
    }

    private static DateOnly WeekStart(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    private void InvalidateMarks()
    {
        lock (_lock)
        {
            _marks.Clear();
        }

        MarksChanged?.Invoke();
    }

    private void RaiseChanged()
    {
        InvalidateMarks();
        Changed?.Invoke();
    }

    // ---------------------------------------------------------------- Helpers

    private List<WakeUpCandidate> Candidates(DateTimeOffset now, TimeZoneInfo zone)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        return Candidates(today, today.AddDays(WakeUpPlanner.DaysAhead), zone);
    }

    /// <summary>Timed events starting on <paramref name="first"/> through <paramref name="last"/>, with what the user said about them.</summary>
    private List<WakeUpCandidate> Candidates(DateOnly first, DateOnly last, TimeZoneInfo zone)
    {
        var from = CalendarStore.ToInstant(first, zone);
        var to = CalendarStore.ToInstant(last.AddDays(1), zone);
        var candidates = new List<WakeUpCandidate>();
        foreach (var e in _store.EventsBetween(from, to, zone))
        {
            if (e.IsAllDay || e.Start < from)
            {
                continue;
            }

            var overlay = _store.GetOverlay(e.Id);
            var series = _store.GetSeriesOverlay(e);
            var excluded = overlay?.ExcludeFromWakeUp == true || series?.ExcludeFromWakeUp == true;
            var hr = _store.GetSource(e.SourceId)?.Preset == SourcePreset.HogeschoolRotterdam;
            var lead = overlay?.WakeLeadMinutes ?? series?.WakeLeadMinutes;
            candidates.Add(new WakeUpCandidate(e, EventPresentation.Location(e, overlay, series), excluded, hr, lead));
        }

        return candidates;
    }

    private async Task SendNoticesAsync(IReadOnlyList<WakeUpNotice> notices)
    {
        if (notices.Count == 0 || !_alarms.Scheduler.CanRing)
        {
            return;
        }

        try
        {
            if (await _notifications.GetAccessAsync().ConfigureAwait(false) != NotificationAccess.Granted)
            {
                return;
            }

            foreach (var notice in notices)
            {
                await _notifications.ShowNowAsync(ToNotification(notice)).ConfigureAwait(false);
            }
        }
        catch (Exception)
        {
            // A notice is a courtesy; the alarms themselves are already right.
        }
    }

    internal PlannedNotification ToNotification(WakeUpNotice n)
    {
        var s = Strings;
        string title, body;
        if (n.NewStart is { } start)
        {
            title = Format(n.IsToday ? s.MovedTodayTitle : s.MovedTomorrowTitle, Time(start));
            body = n.AlarmTimes.Count switch
            {
                0 => n.EventTitle ?? "",
                1 => Format(s.MovedBodyOne, n.EventTitle ?? "", Time(n.AlarmTimes[0])),
                _ => Format(s.MovedBody, n.EventTitle ?? "", $"{Time(n.AlarmTimes[0])}–{Time(n.AlarmTimes[^1])}"),
            };
        }
        else
        {
            title = n.IsToday ? s.GoneTodayTitle : s.GoneTomorrowTitle;
            body = Format(s.GoneBody, n.OldTitle);
        }

        return new PlannedNotification
        {
            Id = n.IsToday ? NoticeTodayId : NoticeTomorrowId,
            Kind = ReminderKind.Notice,
            Key = string.Empty, // nothing to snooze: a tap just opens the event
            EventId = n.EventId,
            FireAt = _clock.GetUtcNow(),
            Title = title,
            Body = body,
            Silent = true,
        };
    }

    private string Time(DateTimeOffset instant)
    {
        var culture = Strings.Culture;
        var pattern = culture.Equals(CultureInfo.InvariantCulture) ? "HH:mm" : culture.DateTimeFormat.ShortTimePattern;
        return TimeZoneInfo.ConvertTime(instant, _clock.LocalTimeZone).ToString(pattern, culture);
    }

    private string Format(string template, params object[] args) => string.Format(Strings.Culture, template, args);

    private async Task SafeRegenerateAsync()
    {
        try
        {
            await RegenerateAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Generated alarms stay as they were; the next change, resume or tick tries again.
        }
    }

    public void Dispose()
    {
        _alarms.Changed -= InvalidateMarks;
        _store.Changed -= InvalidateMarks;
        _store.Changed -= RequestRegenerate;
        if (_sync is not null)
        {
            _sync.Synced -= OnSynced;
        }

        _debounce?.Dispose();
    }
}
