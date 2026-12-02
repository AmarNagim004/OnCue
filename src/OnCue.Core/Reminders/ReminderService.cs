using System.Text.Json;
using OnCue.Core.Abstractions;
using OnCue.Core.Calendars;
using OnCue.Core.Planner;
using OnCue.Core.Storage;

namespace OnCue.Core.Reminders;

/// <summary>
/// Keeps the device's pending notifications equal to the reminder plan. Reschedules after every data change
/// (sync, edit, settings; debounced), on app open/resume and from background refresh, and handles
/// Snooze / Got it / Open. Only differences are sent to the platform, compared against what is actually pending
/// (so a reboot or a cleared app state is repaired on the next run).
/// </summary>
public sealed class ReminderService : IDisposable
{
    public const string Collection = "reminders";

    public static readonly TimeSpan SnoozeLength = TimeSpan.FromMinutes(5);

    /// <summary>Id of "Send a test reminder" (outside the planned range, so a reschedule never cancels it).</summary>
    public const int TestId = ReminderPlanner.IdBase - 2;

    private static readonly TimeSpan Debounce = TimeSpan.FromSeconds(1.5);

    private readonly CalendarStore _store;
    private readonly INotificationScheduler _scheduler;
    private readonly IKeyValueStore _storage;
    private readonly TimeProvider _clock;
    private readonly PlannerStore? _planner;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Lock _sync = new();
    private ReminderState? _state;
    private ITimer? _debounce;
    private bool _started;
    private string? _pendingOpen;

    public ReminderService(CalendarStore store, INotificationScheduler scheduler, IKeyValueStore storage, TimeProvider clock, PlannerStore? planner = null)
    {
        _store = store;
        _scheduler = scheduler;
        _storage = storage;
        _clock = clock;
        _planner = planner;
    }

    /// <summary>Localised notification text (set by the UI layer).</summary>
    public ReminderStrings Strings { get; set; } = ReminderStrings.English;

    /// <summary>Slots kept free for alarms (milestone 5 fills this from the alarm scheduler).</summary>
    public int ReservedForAlarms { get; set; }

    public ReminderPlan LastPlan { get; private set; } = ReminderPlan.Empty;

    public NotificationAccess LastAccess { get; private set; } = NotificationAccess.NotAsked;

    /// <summary>Raised after a reschedule (the settings screen shows the summary).</summary>
    public event Action? Changed;

    /// <summary>A notification asked to open an event or a task (the shell opens its sheet).</summary>
    public event Action<string>? OpenRequested;

    /// <summary>
    /// Offsets that apply to an event: the user's per-event choice wins, then the event's own (manual events),
    /// then the calendar default. All-day events only get reminders set on them, never the calendar default.
    /// </summary>
    public static IReadOnlyList<int> EffectiveOffsets(CalendarEvent e, EventOverlay? overlay, CalendarSource? source) =>
        overlay?.ReminderOffsets ?? e.ReminderOffsets ?? (e.IsAllDay ? [] : source?.DefaultReminders ?? []);

    /// <summary>Starts following data changes. Safe to call more than once.</summary>
    public void Start()
    {
        lock (_sync)
        {
            if (_started)
            {
                return;
            }

            _started = true;
            _debounce = _clock.CreateTimer(_ => _ = SafeRescheduleAsync(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        _store.Changed += RequestReschedule;
        if (_planner is not null)
        {
            _planner.Changed += RequestReschedule;
        }

        RequestReschedule();
    }

    /// <summary>Coalesces bursts of changes (a sync writes several times) into one reschedule.</summary>
    public void RequestReschedule()
    {
        lock (_sync)
        {
            _debounce?.Change(Debounce, Timeout.InfiniteTimeSpan);
        }
    }

    public async Task<ReminderPlan> RescheduleAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureLoadedAsync().ConfigureAwait(false);
            var now = _clock.GetUtcNow();
            var zone = _clock.LocalTimeZone;
            var state = (await LoadStateAsync().ConfigureAwait(false)).Pruned(now);
            var prefs = _store.Settings.Reminders;

            var plan = ReminderPlanner.Plan(Candidates(now, zone), state, prefs,
                new ReminderBudget(_scheduler.Capacity, ReservedForAlarms), now, zone, Strings, TaskCandidates());

            LastAccess = await _scheduler.GetAccessAsync().ConfigureAwait(false);
            var planned = LastAccess == NotificationAccess.Granted ? plan.Items : [];
            var pending = (await _scheduler.GetPendingIdsAsync().ConfigureAwait(false)).ToHashSet();
            var byId = planned.ToDictionary(p => p.Id);

            var cancel = pending
                .Where(id => id >= ReminderPlanner.NudgeId)
                .Where(id => !byId.TryGetValue(id, out var p) || state.Scheduled.GetValueOrDefault(id) != p.Fingerprint)
                .ToList();
            var schedule = planned
                .Where(p => !pending.Contains(p.Id) || state.Scheduled.GetValueOrDefault(p.Id) != p.Fingerprint)
                .ToList();

            if (cancel.Count > 0)
            {
                await _scheduler.CancelAsync(cancel).ConfigureAwait(false);
            }

            if (schedule.Count > 0)
            {
                await _scheduler.ScheduleAsync(schedule).ConfigureAwait(false);
            }

            await SaveStateAsync(state with
            {
                Scheduled = planned.ToDictionary(p => p.Id, p => p.Fingerprint),
                UpdatedAt = now,
            }).ConfigureAwait(false);

            LastPlan = plan;
        }
        finally
        {
            _gate.Release();
        }

        Changed?.Invoke();
        return LastPlan;
    }

    /// <summary>A tap on a reminder or one of its actions.</summary>
    public async Task HandleAsync(ReminderResponse response)
    {
        if (response.Action == ReminderAction.Dismissed)
        {
            return; // swiping away doesn't stop a repeating reminder; only Got it does
        }

        if (response.Key.Length > 0)
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                await EnsureLoadedAsync().ConfigureAwait(false);
                var now = _clock.GetUtcNow();
                var state = (await LoadStateAsync().ConfigureAwait(false)).Pruned(now);
                var ev = response.EventId is null ? null : _store.GetEvent(response.EventId);
                var forgetAt = ev is null ? now + TimeSpan.FromDays(1) : ReminderPlanner.EndOf(ev, _clock.LocalTimeZone);
                if (forgetAt < now + TimeSpan.FromHours(1))
                {
                    forgetAt = now + TimeSpan.FromHours(1);
                }

                var acknowledged = new Dictionary<string, DateTimeOffset>(state.Acknowledged) { [response.Key] = forgetAt };
                var snoozed = new Dictionary<string, DateTimeOffset>(state.Snoozed);
                if (response.Action == ReminderAction.Snooze)
                {
                    snoozed[response.Key] = now + SnoozeLength;
                }
                else
                {
                    snoozed.Remove(response.Key);
                }

                await SaveStateAsync(state with { Acknowledged = acknowledged, Snoozed = snoozed, UpdatedAt = now }).ConfigureAwait(false);
                await _scheduler.ClearDeliveredAsync(ChainIds(response.Key)).ConfigureAwait(false);
            }
            finally
            {
                _gate.Release();
            }
        }

        if (response.Action == ReminderAction.Open && response.EventId is { } id)
        {
            lock (_sync)
            {
                _pendingOpen = id;
            }

            OpenRequested?.Invoke(id);
        }

        await SafeRescheduleAsync().ConfigureAwait(false);
    }

    /// <summary>An event or task a notification asked to open before the UI was ready (cold start). Returns it once.</summary>
    public string? TakePendingOpen()
    {
        lock (_sync)
        {
            var id = _pendingOpen;
            _pendingOpen = null;
            return id;
        }
    }

    /// <summary>Shows a sample reminder now, built from the next event when there is one.</summary>
    public async Task<NotificationAccess> SendTestAsync()
    {
        var access = await _scheduler.GetAccessAsync().ConfigureAwait(false);
        if (access != NotificationAccess.Granted)
        {
            return access;
        }

        await _store.EnsureLoadedAsync().ConfigureAwait(false);
        var now = _clock.GetUtcNow();
        var zone = _clock.LocalTimeZone;
        var next = _store.EventsBetween(now, now + TimeSpan.FromDays(7), zone)
            .FirstOrDefault(e => !e.IsAllDay && e.Start > now && e.Status != EventStatus.Cancelled);
        var item = new PlannedNotification
        {
            Id = TestId,
            Kind = ReminderKind.Reminder,
            Key = string.Empty, // not a real reminder: Snooze / Got it have nothing to stop
            EventId = next?.Id,
            FireAt = now,
            Title = next is null ? Strings.TestTitle : ReminderText.Title(next, next.Start - TimeSpan.FromMinutes(15), zone, Strings),
            Body = next is null ? Strings.TestBody : ReminderText.Body(next, _store.LocationFor(next), zone, Strings),
        };
        await _scheduler.ShowNowAsync(item).ConfigureAwait(false);
        return access;
    }

    public async Task<NotificationAccess> RequestAccessAsync()
    {
        var access = await _scheduler.RequestAccessAsync().ConfigureAwait(false);
        LastAccess = access;
        await SafeRescheduleAsync().ConfigureAwait(false);
        return access;
    }

    public Task<NotificationAccess> GetAccessAsync() => _scheduler.GetAccessAsync();

    public Task<bool> OpenSettingsAsync() => _scheduler.OpenSettingsAsync();

    private IEnumerable<ReminderCandidate> Candidates(DateTimeOffset now, TimeZoneInfo zone)
    {
        // From a day back (running repeats and "started" snoozes) to the planning horizon (+ 1 day for "1 day before").
        foreach (var e in _store.EventsBetween(now - TimeSpan.FromDays(1), now + ReminderPlanner.Horizon + TimeSpan.FromDays(2), zone))
        {
            var offsets = EffectiveOffsets(e, _store.GetOverlay(e.Id), _store.GetSource(e.SourceId));
            if (offsets.Count > 0)
            {
                yield return new ReminderCandidate(e, _store.LocationFor(e), offsets);
            }
        }
    }

    private IEnumerable<TaskReminderCandidate> TaskCandidates()
    {
        foreach (var task in _planner?.Tasks ?? [])
        {
            var project = task.ProjectId is { } id ? _planner!.GetProject(id) : null;
            if (task is { IsDone: false, Reminder: not null } && project is not { Archived: true })
            {
                yield return new TaskReminderCandidate(task, project?.Name);
            }
        }
    }

    private async Task EnsureLoadedAsync()
    {
        await _store.EnsureLoadedAsync().ConfigureAwait(false);
        if (_planner is not null)
        {
            await _planner.EnsureLoadedAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Ids a reminder's chain may have used (the reminder, its repeats and a snooze), to clear them from the shade.</summary>
    internal static IReadOnlyCollection<int> ChainIds(string key)
    {
        var ids = new List<int> { ReminderPlanner.AllocateId($"r|{key}", []), ReminderPlanner.AllocateId($"s|{key}", []) };
        for (var k = 1; k <= 20; k++)
        {
            ids.Add(ReminderPlanner.AllocateId($"r|{key}|{k}", []));
        }

        return ids;
    }

    private async Task SafeRescheduleAsync()
    {
        try
        {
            await RescheduleAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // A failed reschedule keeps what is pending; the next trigger (edit, sync, resume) tries again.
        }
    }

    private async Task<ReminderState> LoadStateAsync()
    {
        if (_state is not null)
        {
            return _state;
        }

        var raw = await _storage.GetAllAsync(Collection).ConfigureAwait(false);
        foreach (var json in raw)
        {
            try
            {
                if (JsonSerializer.Deserialize(json, CoreJson.Default.ReminderState) is { } s)
                {
                    return _state = s;
                }
            }
            catch (JsonException)
            {
                // Corrupt state: start clean (the diff against pending notifications repairs the rest).
            }
        }

        return _state = new ReminderState();
    }

    private async Task SaveStateAsync(ReminderState state)
    {
        _state = state;
        var json = JsonSerializer.Serialize(state, CoreJson.Default.ReminderState);
        await _storage.WriteAsync(Collection, [new(ReminderState.DocumentId, json)], []).ConfigureAwait(false);
    }

    public void Dispose()
    {
        _store.Changed -= RequestReschedule;
        if (_planner is not null)
        {
            _planner.Changed -= RequestReschedule;
        }

        _debounce?.Dispose();
    }
}
