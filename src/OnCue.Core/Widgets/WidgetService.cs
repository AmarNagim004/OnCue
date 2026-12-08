using System.Globalization;
using System.Text.Json;
using OnCue.Core.Abstractions;
using OnCue.Core.Alarms;
using OnCue.Core.Calendars;
using OnCue.Core.Planner;
using OnCue.Core.Reminders;
using OnCue.Core.Storage;
using OnCue.Core.WakeUp;

namespace OnCue.Core.Widgets;

/// <summary>
/// Keeps the home-screen widgets' snapshot current (M25, DECISIONS §33). Follows every change of the calendars,
/// alarms, wake-up rules and tasks, the language and the day; waits 2 s for a burst to settle, builds the snapshot,
/// writes it only when it differs and reloads only the widgets whose part changed (iOS has a daily reload budget).
/// <c>SyncCoordinator</c> starts it; background refreshes call <see cref="RefreshNowAsync"/>.
/// </summary>
public sealed class WidgetService(CalendarStore calendar, AlarmService alarms, WakeUpService wakeUp, PlannerStore planner,
    IWidgetHost host, TimeProvider clock) : IDisposable
{
    public static readonly TimeSpan Debounce = TimeSpan.FromSeconds(2);

    /// <summary>An unchanged snapshot is still rewritten this often, so the widgets don't think it's stale.</summary>
    public static readonly TimeSpan RewriteAfter = TimeSpan.FromHours(12);

    private readonly Lock _lock = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private ITimer? _debounce;
    private ITimer? _midnight;
    private bool _started;
    private WidgetSnapshot? _last;
    private string? _lastKey;
    private DateTimeOffset _lastWrite;
    private string? _error;
    private WidgetStrings _texts = new();

    /// <summary>The labels in OnCue's language; setting them (a language switch) rebuilds.</summary>
    public WidgetStrings Texts
    {
        get => _texts;
        set
        {
            _texts = value;
            RequestUpdate();
        }
    }

    /// <summary>The reminders' strings, for the place text ("Floor 4", "Online").</summary>
    public ReminderStrings Where { get; set; } = ReminderStrings.English;

    public CultureInfo Culture { get; set; } = CultureInfo.InvariantCulture;

    /// <summary>The snapshot last written (null before the first).</summary>
    public WidgetSnapshot? Last
    {
        get
        {
            lock (_lock)
            {
                return _last;
            }
        }
    }

    /// <summary>
    /// For Settings: whether this phone can feed widgets at all (iOS: the App Group was found), when the snapshot was
    /// last written and why the last write failed (cleared by the next one that works).
    /// </summary>
    public WidgetStatus Status
    {
        get
        {
            lock (_lock)
            {
                return new WidgetStatus(host.Supported, _lastWrite == default ? null : _lastWrite, _error) { Groups = host.Groups };
            }
        }
    }

    /// <summary>Starts following changes and builds now. Safe to call more than once; does nothing without widgets.</summary>
    public void Start()
    {
        if (!host.Supported)
        {
            return;
        }

        lock (_lock)
        {
            if (_started)
            {
                return;
            }

            _started = true;
            _debounce = clock.CreateTimer(_ => _ = SafeUpdateAsync(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _midnight = clock.CreateTimer(_ => _ = SafeUpdateAsync(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        calendar.Changed += RequestUpdate;
        alarms.Changed += RequestUpdate;
        wakeUp.Changed += RequestUpdate;
        planner.Changed += RequestUpdate;
        RequestUpdate();
    }

    /// <summary>Coalesces bursts of changes into one build, <see cref="Debounce"/> after the last.</summary>
    public void RequestUpdate()
    {
        lock (_lock)
        {
            _debounce?.Change(Debounce, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>
    /// Now, without waiting: the app came to the foreground (ticks queued by an iOS widget are applied first), or a
    /// background refresh, boot or time change ran.
    /// </summary>
    public async Task RefreshNowAsync()
    {
        if (!host.Supported)
        {
            return;
        }

        await calendar.EnsureLoadedAsync().ConfigureAwait(false);
        await planner.EnsureLoadedAsync().ConfigureAwait(false);
        await alarms.EnsureLoadedAsync().ConfigureAwait(false);
        await wakeUp.EnsureLoadedAsync().ConfigureAwait(false);
        await ApplyActionsAsync(await host.TakeActionsAsync().ConfigureAwait(false)).ConfigureAwait(false);
        await UpdateAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Ticks from a widget, in the order they were made. A task that no longer exists is skipped; so is one already
    /// in that state, and one changed after the tick (on another device): newest wins, as in sync. A repeating task
    /// makes its next task as usual, once.
    /// </summary>
    public async Task<int> ApplyActionsAsync(IReadOnlyList<WidgetAction> actions)
    {
        var applied = 0;
        foreach (var action in actions.OrderBy(a => a.At))
        {
            if (planner.GetTask(action.TaskId) is not { } task || task.IsDone == action.Done
                || task.UpdatedAt > DateTimeOffset.FromUnixTimeSeconds(action.At))
            {
                continue;
            }

            await planner.SetDoneAsync(task.Id, action.Done).ConfigureAwait(false);
            applied++;
        }

        return applied;
    }

    /// <summary>Builds, and writes and reloads when something changed. Returns the widgets that were reloaded.</summary>
    public async Task<WidgetKinds> UpdateAsync()
    {
        if (!host.Supported || !calendar.IsLoaded)
        {
            return WidgetKinds.None;
        }

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var now = clock.GetUtcNow();
            var snapshot = WidgetSnapshotBuilder.Build(Gather(now));
            var key = JsonSerializer.Serialize(snapshot with { WrittenAt = 0 }, CoreJson.Default.WidgetSnapshot);
            WidgetSnapshot? before;
            lock (_lock)
            {
                before = _last;
                if (key == _lastKey && now - _lastWrite < RewriteAfter)
                {
                    ScheduleMidnight(now);
                    return WidgetKinds.None;
                }
            }

            try
            {
                await host.WriteAsync(JsonSerializer.Serialize(snapshot, CoreJson.Default.WidgetSnapshot)).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                lock (_lock)
                {
                    _error = e.Message;
                }

                throw;
            }

            var kinds = WidgetSnapshotBuilder.Changed(before, snapshot);
            if (kinds != WidgetKinds.None)
            {
                host.Reload(kinds);
            }

            lock (_lock)
            {
                _last = snapshot;
                _lastKey = key;
                _lastWrite = now;
                _error = null;
                ScheduleMidnight(now);
            }

            return kinds;
        }
        finally
        {
            _gate.Release();
        }
    }

    private WidgetInputs Gather(DateTimeOffset now)
    {
        var zone = clock.LocalTimeZone;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var from = CalendarStore.ToInstant(today, zone);
        var events = calendar.EventsBetween(from, now + WidgetSnapshotBuilder.Ahead, zone)
            .Select(e => new WidgetEventInput(e, calendar.LocationFor(e), calendar.ColorFor(e),
                Placeholder: calendar.GetSource(e.SourceId)?.Preset == SourcePreset.HogeschoolRotterdam && e.Location.Kind == LocationKind.None,
                AlarmMark: wakeUp.MarkFor(e) is { Off: false }))
            .ToList();

        var rings = new List<WidgetRingInput>();
        foreach (var alarm in alarms.Alarms)
        {
            if (alarms.NextRing(alarm) is not { } at)
            {
                continue;
            }

            var series = alarm.WakeUp is { } link
                ? wakeUp.AlarmsFor(link.Day).Where(a => a.Enabled && a.Id != alarm.Id).Select(alarms.NextRing).OfType<DateTimeOffset>().ToList()
                : [];
            rings.Add(new WidgetRingInput(alarm, at, alarms.TitleOf(alarm), series));
        }

        string? ColorOf(PlanTask t) => t.ProjectId is { } p ? planner.GetProject(p)?.Color : null;

        return new WidgetInputs
        {
            Now = now,
            Zone = zone,
            Culture = Culture,
            Texts = Texts,
            Where = Where,
            Loaded = calendar.IsLoaded,
            HasCalendars = calendar.Sources.Count > 0,
            Events = events,
            Rings = rings,
            SkipDates = wakeUp.Settings.SkipDates,
            Today = planner.OpenForToday(today).Select(t => new WidgetTaskInput(t, ColorOf(t))).ToList(),
            Anytime = planner.Anytime().Select(t => new WidgetTaskInput(t, ColorOf(t))).ToList(),
        };
    }

    /// <summary>A new day changes Today/Tomorrow and the tasks: rebuild just after local midnight.</summary>
    private void ScheduleMidnight(DateTimeOffset now)
    {
        var zone = clock.LocalTimeZone;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var due = CalendarStore.ToInstant(today.AddDays(1), zone) + TimeSpan.FromSeconds(1) - now;
        _midnight?.Change(due > TimeSpan.Zero ? due : TimeSpan.FromSeconds(1), Timeout.InfiniteTimeSpan);
    }

    private async Task SafeUpdateAsync()
    {
        try
        {
            await UpdateAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The widgets keep the last snapshot; the next change tries again.
        }
    }

    public void Dispose()
    {
        calendar.Changed -= RequestUpdate;
        alarms.Changed -= RequestUpdate;
        wakeUp.Changed -= RequestUpdate;
        planner.Changed -= RequestUpdate;
        _debounce?.Dispose();
        _midnight?.Dispose();
    }
}

/// <param name="Available">Widgets can get OnCue's data here (false on iOS without a shared App Group).</param>
/// <param name="LastWrite">When the snapshot was last written, or null before the first.</param>
/// <param name="Error">Why the last write failed, or null.</param>
public sealed record WidgetStatus(bool Available, DateTimeOffset? LastWrite, string? Error)
{
    /// <summary>iOS: the App Groups behind the widgets (M26), for the Widgets row's i. Null elsewhere.</summary>
    public WidgetGroups? Groups { get; init; }
}
