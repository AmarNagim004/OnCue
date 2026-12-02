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

    public WakeUpService(CalendarStore store, AlarmService alarms, INotificationScheduler notifications, IKeyValueStore storage,
        TimeProvider clock, CalendarSyncService? sync = null)
    {
        _store = store;
        _alarms = alarms;
        _notifications = notifications;
        _storage = storage;
        _clock = clock;
        _sync = sync;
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
        Changed?.Invoke();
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
        Changed?.Invoke();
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
        Changed?.Invoke();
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

    // ---------------------------------------------------------------- Helpers

    private List<WakeUpCandidate> Candidates(DateTimeOffset now, TimeZoneInfo zone)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var from = CalendarStore.ToInstant(today, zone);
        var to = CalendarStore.ToInstant(today.AddDays(WakeUpPlanner.DaysAhead + 1), zone);
        var candidates = new List<WakeUpCandidate>();
        foreach (var e in _store.EventsBetween(from, to, zone))
        {
            if (e.IsAllDay || e.Start < from)
            {
                continue;
            }

            var overlay = _store.GetOverlay(e.Id);
            var excluded = overlay?.ExcludeFromWakeUp == true || _store.GetSeriesOverlay(e)?.ExcludeFromWakeUp == true;
            var hr = _store.GetSource(e.SourceId)?.Preset == SourcePreset.HogeschoolRotterdam;
            candidates.Add(new WakeUpCandidate(e, EventPresentation.Location(e, overlay), excluded, hr));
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
        _store.Changed -= RequestRegenerate;
        if (_sync is not null)
        {
            _sync.Synced -= OnSynced;
        }

        _debounce?.Dispose();
    }
}
