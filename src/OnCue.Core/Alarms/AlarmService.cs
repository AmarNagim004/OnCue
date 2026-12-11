using System.Text.Json;
using OnCue.Core.Abstractions;
using OnCue.Core.Reminders;
using OnCue.Core.Storage;
using OnCue.Core.WakeUp;

namespace OnCue.Core.Alarms;

/// <summary>The alarm being rung or tested, as the ringing screen sees it.</summary>
/// <param name="AfterMissedCheck">It rings again because its wake-up check wasn't answered (M28).</param>
public sealed record RingSession(Alarm Alarm, DateTimeOffset Since, int SnoozesUsed, bool IsTest, bool AfterMissedCheck = false)
{
    public bool CanSnooze => Alarm.Snooze.Enabled && (Alarm.Snooze.MaxCount == 0 || SnoozesUsed < Alarm.Snooze.MaxCount);

    /// <summary>Null = unlimited.</summary>
    public int? SnoozesLeft => Alarm.Snooze.MaxCount == 0 ? null : Math.Max(0, Alarm.Snooze.MaxCount - SnoozesUsed);
}

/// <summary>An alarm and the moment it rings next (see <see cref="AlarmService.Next"/>).</summary>
public sealed record NextAlarm(Alarm Alarm, DateTimeOffset At);

/// <summary>Localised text for alarm notifications (filled by the UI).</summary>
public sealed record AlarmStrings
{
    public string DefaultTitle { get; init; } = "Alarm";

    /// <summary>iOS follow-up notifications: what to do to make it stop.</summary>
    public string ChainBody { get; init; } = "Open OnCue and finish your mission to stop the alarm.";

    public string RingingBody { get; init; } = "Tap to stop";

    /// <summary>Wake-up alarms without a label: {0} = event title, {1} = its start time.</summary>
    public string WakeUpTitle { get; init; } = "{0} at {1}";

    /// <summary>The wake-up check's question (M28).</summary>
    public string CheckTitle { get; init; } = "Are you awake?";

    /// <summary>The wake-up check's text: {0} = the alarm's title.</summary>
    public string CheckBody { get; init; } = "Tap \"I'm awake\" within 2 minutes, or {0} rings again.";

    public System.Globalization.CultureInfo Culture { get; init; } = System.Globalization.CultureInfo.InvariantCulture;
}

/// <summary>
/// Alarms: storage, arming them with the OS after every change, and the ring lifecycle (ring → snooze or mission →
/// done). Lives in Core so Android's alarm receiver, the UI and background refresh all use the same rules.
/// </summary>
public sealed class AlarmService
{
    public const string AlarmsCollection = "alarms";
    public const string RuntimeCollection = "alarmruntime";

    private readonly IKeyValueStore _storage;
    private readonly IAlarmScheduler _scheduler;
    private readonly ReminderService _reminders;
    private readonly TimeProvider _clock;
    private readonly Dictionary<Guid, Alarm> _alarms = [];
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Lock _sync = new();
    private AlarmRuntime _runtime = new();
    private RingSession? _test;
    private bool _loaded;
    private Guid? _pendingRing;
    private bool _rearmedOnce;
    private volatile bool _screenShowing;

    public AlarmService(IKeyValueStore storage, IAlarmScheduler scheduler, ReminderService reminders, TimeProvider clock)
    {
        _storage = storage;
        _scheduler = scheduler;
        _reminders = reminders;
        _clock = clock;
    }

    public AlarmStrings Strings { get; set; } = new();

    public IAlarmScheduler Scheduler => _scheduler;

    /// <summary>Raised after any change (alarms, snoozes, ringing).</summary>
    public event Action? Changed;

    /// <summary>An alarm started ringing: the UI opens the ringing screen.</summary>
    public event Action<Guid>? RingRequested;

    /// <summary>A wake-up check was answered (M28): the UI says good morning.</summary>
    public event Action<Guid>? AwakeConfirmed;

    /// <summary>
    /// The ringing screen is open (set by it). A system alert that sounds while it is, is silenced: the mission is
    /// on screen. When it isn't, the alert opens the screen instead.
    /// </summary>
    public bool ScreenShowing
    {
        get => _screenShowing;
        set
        {
            if (_screenShowing != value)
            {
                _screenShowing = value;
                Changed?.Invoke();
            }
        }
    }

    public IReadOnlyList<Alarm> Alarms
    {
        get
        {
            lock (_sync)
            {
                return _alarms.Values.OrderBy(a => a.Time).ThenBy(a => a.CreatedAt).ToList();
            }
        }
    }

    public Alarm? Get(Guid id)
    {
        lock (_sync)
        {
            return _alarms.GetValueOrDefault(id);
        }
    }

    public AlarmRuntime Runtime
    {
        get
        {
            lock (_sync)
            {
                return _runtime;
            }
        }
    }

    /// <summary>The ring in progress (or a test), if any.</summary>
    public RingSession? Current
    {
        get
        {
            lock (_sync)
            {
                if (_test is not null)
                {
                    return _test;
                }

                if (_runtime.Ringing is { } id && _alarms.TryGetValue(id, out var alarm))
                {
                    return new RingSession(alarm, _runtime.RingingSince ?? _clock.GetUtcNow(), _runtime.SnoozeCount.GetValueOrDefault(id), false, _runtime.RingingAfterCheck);
                }

                return null;
            }
        }
    }

    public DateTimeOffset? NextRing(Alarm alarm)
    {
        var now = _clock.GetUtcNow();
        var snoozed = Runtime.SnoozedUntil.TryGetValue(alarm.Id, out var until) && until > now ? until : (DateTimeOffset?)null;
        var next = AlarmSchedule.NextRing(alarm, now, _clock.LocalTimeZone);
        return snoozed is { } s && (next is null || s < next) ? s : next;
    }

    /// <summary>
    /// The alarm that rings first from now (your own, quick and wake-up alarms; a snooze counts), optionally only
    /// those matching <paramref name="filter"/>. Null when nothing is set.
    /// </summary>
    public NextAlarm? Next(Func<Alarm, bool>? filter = null)
    {
        NextAlarm? best = null;
        foreach (var alarm in Alarms)
        {
            if ((filter is null || filter(alarm)) && NextRing(alarm) is { } at && (best is null || at < best.At))
            {
                best = new NextAlarm(alarm, at);
            }
        }

        return best;
    }

    /// <summary>When this alarm's wake-up check asks "Are you awake?", or null when none is waiting (M28).</summary>
    public DateTimeOffset? CheckAt(Guid alarmId) =>
        Runtime.Checks.TryGetValue(alarmId, out var at) && at + WakeCheck.AnswerWithin > _clock.GetUtcNow() ? at : null;

    /// <summary>The wake-up check whose question is showing now (between its time and the ring again), if any.</summary>
    public (Alarm Alarm, DateTimeOffset RingsAt)? OpenCheck()
    {
        var now = _clock.GetUtcNow();
        lock (_sync)
        {
            foreach (var (id, at) in _runtime.Checks.OrderBy(c => c.Value))
            {
                if (at <= now && now < at + WakeCheck.AnswerWithin && _runtime.Ringing != id && _alarms.TryGetValue(id, out var alarm))
                {
                    return (alarm, at + WakeCheck.AnswerWithin);
                }
            }
        }

        return null;
    }

    public string TitleOf(Alarm alarm)
    {
        if (!string.IsNullOrWhiteSpace(alarm.Label))
        {
            return alarm.Label.Trim();
        }

        if (alarm.WakeUp is { } link)
        {
            var culture = Strings.Culture;
            var pattern = culture.Equals(System.Globalization.CultureInfo.InvariantCulture) ? "HH:mm" : culture.DateTimeFormat.ShortTimePattern;
            var start = TimeZoneInfo.ConvertTime(link.EventStart, _clock.LocalTimeZone).ToString(pattern, culture);
            return string.Format(culture, Strings.WakeUpTitle, link.EventTitle, start);
        }

        return Strings.DefaultTitle;
    }

    public async Task EnsureLoadedAsync()
    {
        if (_loaded)
        {
            return;
        }

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_loaded)
            {
                return;
            }

            var alarms = await LoadAsync(AlarmsCollection, CoreJson.Default.Alarm).ConfigureAwait(false);
            var runtime = (await LoadAsync(RuntimeCollection, CoreJson.Default.AlarmRuntime).ConfigureAwait(false)).FirstOrDefault();
            lock (_sync)
            {
                foreach (var a in alarms)
                {
                    _alarms[a.Id] = a;
                }

                _runtime = runtime ?? new AlarmRuntime();
                _loaded = true;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Reads the alarms from storage again (account sync brought changes from another device), then re-arms.
    /// This device's runtime (what's armed, snoozed or ringing here) is kept.
    /// </summary>
    public async Task ReloadAsync()
    {
        if (!_loaded)
        {
            await EnsureLoadedAsync().ConfigureAwait(false);
        }
        else
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                var alarms = await LoadAsync(AlarmsCollection, CoreJson.Default.Alarm).ConfigureAwait(false);
                lock (_sync)
                {
                    _alarms.Clear();
                    foreach (var a in alarms)
                    {
                        _alarms[a.Id] = a;
                    }
                }
            }
            finally
            {
                _gate.Release();
            }
        }

        Changed?.Invoke();
        await RearmAsync().ConfigureAwait(false);
    }

    // ---------------------------------------------------------------- Editing

    public async Task SaveAsync(Alarm alarm)
    {
        await EnsureLoadedAsync().ConfigureAwait(false);
        var now = _clock.GetUtcNow();
        var previous = Get(alarm.Id);
        if (previous?.WakeUp is not null)
        {
            // A generated alarm: remember what the user changed so regenerating it keeps their edits.
            alarm = WakeUpPlanner.RecordEdits(previous, alarm with
            {
                Mission = alarm.Mission.Normalized(),
                Label = string.IsNullOrWhiteSpace(alarm.Label) ? null : alarm.Label.Trim(),
            }, _clock.LocalTimeZone);
        }

        var normalized = alarm with
        {
            Mission = alarm.Mission.Normalized(),
            RepeatDays = alarm.RepeatDays.Distinct().OrderBy(d => ((int)d + 6) % 7).ToList(),
            Label = string.IsNullOrWhiteSpace(alarm.Label) ? null : alarm.Label.Trim(),
            // A one-off alarm that is (re)armed rings at the next occurrence of its time from now on.
            NotBefore = alarm.Repeats || alarm.Date is not null ? null
                : alarm.Enabled && (previous is null || !previous.Enabled || previous.Time != alarm.Time) ? now : alarm.NotBefore,
            SkipDate = alarm.SkipDate is { } skip && skip < DateOnly.FromDateTime(_clock.GetLocalNow().DateTime) ? null : alarm.SkipDate,
            CreatedAt = previous?.CreatedAt ?? (alarm.CreatedAt == default ? now : alarm.CreatedAt),
            UpdatedAt = now,
        };

        lock (_sync)
        {
            _alarms[normalized.Id] = normalized;
            if (!normalized.Enabled)
            {
                _runtime = WithoutSnooze(_runtime, normalized.Id);
            }

            if (!normalized.HasWakeCheck)
            {
                _runtime = WithoutCheck(_runtime, normalized.Id);
            }
        }

        await WriteAlarmAsync(normalized).ConfigureAwait(false);
        await RearmAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Quick alarm: rings once, <paramref name="after"/> from now (to the second), with the default sound, no
    /// mission and the default snooze. Returns the saved alarm.
    /// </summary>
    public async Task<Alarm> AddQuickAsync(TimeSpan after)
    {
        var at = TimeZoneInfo.ConvertTime(_clock.GetUtcNow() + after, _clock.LocalTimeZone);
        var alarm = new Alarm
        {
            Id = Guid.NewGuid(),
            Time = new TimeOnly(at.Hour, at.Minute, at.Second),
            Quick = true,
            Mission = new MissionSettings { Kind = MissionKind.None },
        };
        await SaveAsync(alarm).ConfigureAwait(false);
        return Get(alarm.Id) ?? alarm;
    }

    public async Task SetEnabledAsync(Guid id, bool enabled)
    {
        if (Get(id) is { } alarm && alarm.Enabled != enabled)
        {
            await SaveAsync(alarm with { Enabled = enabled }).ConfigureAwait(false);
        }
    }

    /// <summary>"Skip next": a repeating alarm skips the date of its next ring.</summary>
    public async Task SkipNextAsync(Guid id, bool skip)
    {
        if (Get(id) is not { } alarm)
        {
            return;
        }

        if (!skip)
        {
            await SaveAsync(alarm with { SkipDate = null }).ConfigureAwait(false);
            return;
        }

        if (AlarmSchedule.NextRing(alarm with { SkipDate = null }, _clock.GetUtcNow(), _clock.LocalTimeZone) is { } next)
        {
            var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(next, _clock.LocalTimeZone).DateTime);
            await SaveAsync(alarm with { SkipDate = date }).ConfigureAwait(false);
        }
    }

    public async Task DeleteAsync(Guid id)
    {
        await EnsureLoadedAsync().ConfigureAwait(false);
        lock (_sync)
        {
            _alarms.Remove(id);
            _runtime = WithoutCheck(WithoutSnooze(_runtime, id), id);
            if (_runtime.Ringing == id)
            {
                _runtime = _runtime with { Ringing = null, RingingSince = null };
            }
        }

        await _storage.WriteAsync(AlarmsCollection, [], [id.ToString("N")]).ConfigureAwait(false);
        await RearmAsync().ConfigureAwait(false);
    }

    // ---------------------------------------------------------------- Wake-up alarms

    /// <summary>
    /// Replaces generated (wake-up) alarms in one step. <paramref name="reconcile"/> sees the stored generated
    /// alarms and the runtime under the lock, so an edit saved at the same moment can't be overwritten.
    /// Re-arms when anything changed.
    /// </summary>
    public async Task<WakeUpChanges> ApplyWakeUpAsync(Func<IReadOnlyCollection<Alarm>, AlarmRuntime, WakeUpChanges> reconcile)
    {
        await EnsureLoadedAsync().ConfigureAwait(false);
        WakeUpChanges changes;
        lock (_sync)
        {
            changes = reconcile(_alarms.Values.Where(a => a.WakeUp is not null).ToList(), _runtime);
            foreach (var id in changes.Deletes)
            {
                _alarms.Remove(id);
                _runtime = WithoutCheck(WithoutSnooze(_runtime, id), id);
            }

            foreach (var alarm in changes.Upserts)
            {
                _alarms[alarm.Id] = alarm;
            }
        }

        if (changes.IsEmpty)
        {
            return changes;
        }

        await _storage.WriteAsync(AlarmsCollection,
            changes.Upserts.Select(a => new KeyValuePair<string, string>(a.Id.ToString("N"), JsonSerializer.Serialize(a, CoreJson.Default.Alarm))).ToList(),
            changes.Deletes.Select(id => id.ToString("N")).ToList()).ConfigureAwait(false);
        await RearmAsync().ConfigureAwait(false);
        return changes;
    }

    /// <summary>Forgets the user's edits of a generated alarm (the next regeneration restores the rule's settings).</summary>
    public async Task ClearWakeUpEditsAsync(Guid id)
    {
        await EnsureLoadedAsync().ConfigureAwait(false);
        Alarm? cleared = null;
        lock (_sync)
        {
            if (_alarms.TryGetValue(id, out var alarm) && alarm.WakeUp is { } link)
            {
                cleared = alarm with { WakeUp = link with { Edits = WakeUpEdits.None, ShiftMinutes = 0 }, UpdatedAt = _clock.GetUtcNow() };
                _alarms[id] = cleared;
            }
        }

        if (cleared is not null)
        {
            await WriteAlarmAsync(cleared).ConfigureAwait(false);
        }
    }

    // ---------------------------------------------------------------- Arming

    /// <summary>
    /// Re-arms every alarm with the OS and tells reminders how many notification slots alarms take. Also settles
    /// rings that happened while the app wasn't running (iOS: a chain still going counts as ringing; a one-off that
    /// rang is turned off).
    /// </summary>
    public async Task RearmAsync()
    {
        await EnsureLoadedAsync().ConfigureAwait(false);
        Guid? ringingNow = null;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var now = _clock.GetUtcNow();
            ringingNow = await SettlePastRingsAsync(now).ConfigureAwait(false);
            await RemoveFinishedQuickAlarmsAsync().ConfigureAwait(false);

            IReadOnlyList<Alarm> alarms;
            AlarmRuntime runtime;
            lock (_sync)
            {
                alarms = _alarms.Values.ToList();
                runtime = _runtime;

                // A ring saved by a process that died (closed mid-ring) is still going: the first re-arm of this
                // process opens its ringing screen, which starts the sound and shows the mission (M25 5.0).
                if (!_rearmedOnce && ringingNow is null && runtime.Ringing is { } saved && _alarms.ContainsKey(saved))
                {
                    ringingNow = saved;
                }

                _rearmedOnce = true;
            }

            // iOS: keep the ring in progress going until its mission is done.
            var style = _scheduler.Style;
            var active = runtime.Ringing is { } ringing && runtime.RingingSince is not null ? Get(ringing) : null;
            var rings = AlarmPlanner.PlanWithActive(alarms, runtime, now, _clock.LocalTimeZone, TitleOf, style, active,
                runtime.RingingSince ?? now).ToList();

            await _scheduler.ArmAsync(rings).ConfigureAwait(false);

            // Wake-up checks (M28): the question at its time; the ring again is one of the rings above.
            var prompts = CheckPrompts(alarms, runtime, now);
            await _scheduler.ArmChecksAsync(prompts).ConfigureAwait(false);

            lock (_sync)
            {
                _runtime = _runtime with
                {
                    Armed = rings.Where(r => r.At > now).GroupBy(r => r.AlarmId).ToDictionary(g => g.Key, g => g.Min(r => r.At)),
                    UpdatedAt = now,
                };
            }

            await WriteRuntimeAsync().ConfigureAwait(false);

            var slots = style == RingStyle.NotificationChain ? AlarmPlanner.Slots(rings.Where(r => r.LastTime + r.ChainEvery > now).ToList()) : 0;
            if (style != RingStyle.Single)
            {
                slots += prompts.Count; // iOS: each question is a notification too
            }

            if (_reminders.ReservedForAlarms != slots)
            {
                _reminders.ReservedForAlarms = slots;
                _reminders.RequestReschedule();
            }
        }
        finally
        {
            _gate.Release();
        }

        Changed?.Invoke();
        if (ringingNow is { } id)
        {
            RaiseRing(id);
        }
    }

    // ---------------------------------------------------------------- Ringing

    /// <summary>
    /// The platform reports a ring: Android's alarm receiver, or a tap on an iOS alarm notification. Marks the alarm
    /// as ringing, turns a one-off alarm off, arms the next ring and asks the UI to open the ringing screen.
    /// </summary>
    public async Task OnRingAsync(Guid alarmId)
    {
        await EnsureLoadedAsync().ConfigureAwait(false);
        if (Get(alarmId) is not { } alarm)
        {
            return;
        }

        var now = _clock.GetUtcNow();
        lock (_sync)
        {
            if (_runtime.Ringing != alarmId)
            {
                // The ring after an unanswered wake-up check uses the check up (M28); one long past is just dropped.
                var pending = _runtime.Checks.TryGetValue(alarmId, out var prompt) && now >= prompt;
                var missed = pending && now < prompt + WakeCheck.AnswerWithin + AlarmPlanner.FollowUpWindow;
                _runtime = (pending ? WithoutCheck(_runtime, alarmId) : _runtime) with
                {
                    Ringing = alarmId,
                    RingingSince = now,
                    RingingAfterCheck = missed,
                    SnoozedUntil = _runtime.SnoozedUntil.Where(s => s.Key != alarmId).ToDictionary(),
                };
            }
        }

        if (!alarm.Repeats && alarm.Enabled)
        {
            var off = alarm with { Enabled = false, UpdatedAt = now };
            lock (_sync)
            {
                _alarms[alarmId] = off;
            }

            await WriteAlarmAsync(off).ConfigureAwait(false);
        }

        await WriteRuntimeAsync().ConfigureAwait(false);
        await RearmAsync().ConfigureAwait(false);
        RaiseRing(alarmId);
    }

    /// <summary>"Test alarm" from the editor: rings now with these (unsaved) settings; nothing is stored.</summary>
    public async Task StartTestAsync(Alarm alarm)
    {
        lock (_sync)
        {
            _test = new RingSession(alarm, _clock.GetUtcNow(), 0, true);
        }

        await _scheduler.StartRingingAsync(new RingingSound(alarm.Id, TitleOf(alarm), alarm.Sound, alarm.Vibrate, alarm.GradualVolume, IsTest: true, alarm.Vibration)).ConfigureAwait(false);
        Changed?.Invoke();
        RaiseRing(alarm.Id);
    }

    /// <summary>Starts the sound for the ring the screen shows (iOS in-app, web test). Android's service already rings.</summary>
    public Task EnsureSoundAsync()
    {
        if (Current is not { } s)
        {
            return Task.CompletedTask;
        }

        return _scheduler.StartRingingAsync(new RingingSound(s.Alarm.Id, TitleOf(s.Alarm), s.Alarm.Sound, s.Alarm.Vibrate, s.Alarm.GradualVolume, s.IsTest, s.Alarm.Vibration));
    }

    /// <returns>False when snoozing isn't allowed (any more).</returns>
    public async Task<bool> SnoozeAsync()
    {
        if (Current is not { } session || !session.CanSnooze)
        {
            return false;
        }

        await _scheduler.StopRingingAsync().ConfigureAwait(false);
        if (session.IsTest)
        {
            EndTest();
            return true;
        }

        var id = session.Alarm.Id;
        var now = _clock.GetUtcNow();
        lock (_sync)
        {
            var until = new Dictionary<Guid, DateTimeOffset>(_runtime.SnoozedUntil) { [id] = now + TimeSpan.FromMinutes(session.Alarm.Snooze.Minutes) };
            var counts = new Dictionary<Guid, int>(_runtime.SnoozeCount) { [id] = session.SnoozesUsed + 1 };
            _runtime = WithoutArmed(_runtime, id) with { SnoozedUntil = until, SnoozeCount = counts, Ringing = null, RingingSince = null };
        }

        await WriteRuntimeAsync().ConfigureAwait(false);
        await RearmAsync().ConfigureAwait(false);
        return true;
    }

    /// <summary>The mission is done (or there was none): stop ringing and settle this ring.</summary>
    public async Task CompleteAsync()
    {
        if (Current is not { } session)
        {
            return;
        }

        await _scheduler.StopRingingAsync().ConfigureAwait(false);
        if (session.IsTest)
        {
            EndTest();
            return;
        }

        var id = session.Alarm.Id;
        List<Alarm> rest = [];
        lock (_sync)
        {
            var now = _clock.GetUtcNow();
            _runtime = WithoutArmed(WithoutSnooze(_runtime, id), id) with { Ringing = null, RingingSince = null, RingingAfterCheck = false };

            // Wake-up check (M28): a few minutes from now OnCue asks whether you're still up.
            if (_alarms.TryGetValue(id, out var stored) && stored.WakeCheckMinutes is > 0 and var minutes)
            {
                var checks = new Dictionary<Guid, DateTimeOffset>(_runtime.Checks) { [id] = now + TimeSpan.FromMinutes(minutes) };
                _runtime = _runtime with { CheckAt = checks };
            }

            // A wake-up mission done means you're up: the rest of that morning's series stays quiet.
            if (session.Alarm is { WakeUp: not null, Mission.Kind: not MissionKind.None })
            {
                rest = QuietRestOfSeries(session.Alarm, now);
            }
        }

        foreach (var a in rest)
        {
            await WriteAlarmAsync(a).ConfigureAwait(false);
        }

        await WriteRuntimeAsync().ConfigureAwait(false);
        await RearmAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// "I'm awake" (M28): the wake-up check of this alarm is answered, so it won't ring again. For a wake-up alarm the
    /// rest of that morning's series stays quiet too. False when no check is waiting (or the alarm already rings again).
    /// </summary>
    public async Task<bool> ConfirmAwakeAsync(Guid alarmId)
    {
        await EnsureLoadedAsync().ConfigureAwait(false);
        List<Alarm> rest = [];
        lock (_sync)
        {
            if (!_runtime.Checks.ContainsKey(alarmId) || _runtime.Ringing == alarmId)
            {
                return false;
            }

            _runtime = WithoutCheck(_runtime, alarmId);
            if (_alarms.TryGetValue(alarmId, out var alarm) && alarm.WakeUp is not null)
            {
                rest = QuietRestOfSeries(alarm, _clock.GetUtcNow());
            }
        }

        foreach (var a in rest)
        {
            await WriteAlarmAsync(a).ConfigureAwait(false);
        }

        await WriteRuntimeAsync().ConfigureAwait(false);
        await RearmAsync().ConfigureAwait(false);
        AwakeConfirmed?.Invoke(alarmId);
        return true;
    }

    /// <summary>
    /// The app is back in front (or the user came back from elsewhere): a ring that is still going and isn't on
    /// screen opens its ringing screen again. Platforms call this on every return to the foreground.
    /// </summary>
    public void ResumeRing()
    {
        if (Current is { } session && !ScreenShowing)
        {
            RaiseRing(session.Alarm.Id);
        }
    }

    /// <summary>Asks the UI to show the ringing screen (a ring notification or full-screen intent was opened).</summary>
    public void RequestShowRing()
    {
        if (Current is { } session)
        {
            RaiseRing(session.Alarm.Id);
        }
    }

    /// <summary>
    /// A ring nobody answered for <see cref="RingGuard.GiveUpAfter"/> ends quietly (Android's ringing service asks;
    /// re-arming does it too). Returns whether it ended.
    /// </summary>
    public async Task<bool> GiveUpStaleRingAsync()
    {
        await EnsureLoadedAsync().ConfigureAwait(false);
        var now = _clock.GetUtcNow();
        bool ended;
        lock (_sync)
        {
            ended = _runtime is { Ringing: not null, RingingSince: { } since } && now - since >= RingGuard.GiveUpAfter;
            if (ended)
            {
                _runtime = WithoutArmed(_runtime, _runtime.Ringing!.Value) with { Ringing = null, RingingSince = null };
            }
        }

        if (ended)
        {
            await _scheduler.StopRingingAsync().ConfigureAwait(false);
            await WriteRuntimeAsync().ConfigureAwait(false);
            await RearmAsync().ConfigureAwait(false);
        }

        return ended;
    }

    /// <summary>The ring in progress as <see cref="RingGuard"/> sees it, or null.</summary>
    public RingState? GuardState()
    {
        if (Current is not { } s)
        {
            return null;
        }

        return new RingState(s.Alarm.Id, s.Since, s.Alarm.StopsInApp, s.IsTest);
    }

    /// <summary>The alarm a ring asked to show before the UI was ready (cold start). Returns it once.</summary>
    public Guid? TakePendingRing()
    {
        lock (_sync)
        {
            var id = _pendingRing;
            _pendingRing = null;
            return id is { } g && (Current?.Alarm.Id == g) ? g : null;
        }
    }

    // ---------------------------------------------------------------- Helpers

    /// <summary>Looks at rings that were armed for the past. Returns an alarm that is still ringing (iOS).</summary>
    private async Task<Guid?> SettlePastRingsAsync(DateTimeOffset now)
    {
        Guid? ringing = null;
        List<Alarm> turnedOff = [];
        var style = _scheduler.Style;
        lock (_sync)
        {
            // A ring nobody answered for hours is over (the phone was left at home, or died): it ends quietly.
            var gaveUp = false;
            if (_runtime is { Ringing: { } stale, RingingSince: { } started } && now - started >= RingGuard.GiveUpAfter)
            {
                _runtime = WithoutArmed(_runtime, stale) with { Ringing = null, RingingSince = null };
                gaveUp = true;
            }

            // iOS: the latest ring whose chain or follow-ups are still going and that nobody finished in the app is
            // ringing (in a wake-up series that is the later alarm, which may be the one with the mission). A system
            // alarm without a mission was answered on the lock screen: nothing left to do.
            if (style != RingStyle.Single && _runtime.Ringing is null && !gaveUp)
            {
                var going = _runtime.Armed
                    .Where(r => r.Value <= now && _alarms.TryGetValue(r.Key, out var a) && now < r.Value + AlarmPlanner.RingWindow(a, style))
                    .OrderByDescending(r => r.Value)
                    .Select(r => (Guid?)r.Key)
                    .FirstOrDefault();
                if (going is { } id && _runtime.Armed.TryGetValue(id, out var since))
                {
                    var missed = _runtime.Checks.TryGetValue(id, out var prompt) && since >= prompt;
                    _runtime = (missed ? WithoutCheck(_runtime, id) : _runtime) with
                    {
                        Ringing = id,
                        RingingSince = since,
                        RingingAfterCheck = missed,
                        SnoozedUntil = _runtime.SnoozedUntil.Where(s => s.Key != id).ToDictionary(),
                    };
                    ringing = id;
                }
            }

            // Wake-up checks whose ring again is well past are over: it rang (and was dealt with) while we weren't
            // running. Not at once: the ring itself may reach the app a moment after a re-arm (M28).
            var keep = WakeCheck.AnswerWithin + WakeCheck.KeepAfterRing;
            if (_runtime.Checks.Any(c => c.Value + keep <= now))
            {
                _runtime = _runtime with { CheckAt = _runtime.Checks.Where(c => c.Value + keep > now).ToDictionary() };
            }

            foreach (var (id, at) in _runtime.Armed)
            {
                // A one-off that rang is off now, also the one still ringing (it already rang; it rings on as the
                // active ring until its mission is done).
                if (at > now || !_alarms.TryGetValue(id, out var alarm))
                {
                    continue;
                }

                if (!alarm.Repeats && alarm.Enabled && (alarm.NotBefore is null || at >= alarm.NotBefore))
                {
                    var off = alarm with { Enabled = false, UpdatedAt = now };
                    _alarms[id] = off;
                    turnedOff.Add(off);
                }
            }

            // Snoozes that ran out while we weren't running.
            _runtime = _runtime with { SnoozedUntil = _runtime.SnoozedUntil.Where(s => s.Value > now - TimeSpan.FromMinutes(AlarmPlanner.MaxChainLength)).ToDictionary() };
        }

        foreach (var a in turnedOff)
        {
            await WriteAlarmAsync(a).ConfigureAwait(false);
        }

        return ringing;
    }

    /// <summary>Quick alarms that are off and neither ringing nor snoozed are done: they leave the list.</summary>
    private async Task RemoveFinishedQuickAlarmsAsync()
    {
        List<string> gone = [];
        lock (_sync)
        {
            var done = _alarms.Values
                .Where(a => a.Quick && !a.Enabled && _runtime.Ringing != a.Id && !_runtime.SnoozedUntil.ContainsKey(a.Id) && !_runtime.Checks.ContainsKey(a.Id))
                .Select(a => a.Id)
                .ToList();
            foreach (var id in done)
            {
                _alarms.Remove(id);
                _runtime = WithoutSnooze(_runtime, id);
                gone.Add(id.ToString("N"));
            }
        }

        if (gone.Count > 0)
        {
            await _storage.WriteAsync(AlarmsCollection, [], gone).ConfigureAwait(false);
        }
    }

    private void RaiseRing(Guid id)
    {
        lock (_sync)
        {
            _pendingRing = id;
        }

        RingRequested?.Invoke(id);
    }

    private void EndTest()
    {
        lock (_sync)
        {
            _test = null;
        }

        Changed?.Invoke();
    }

    /// <summary>The wake-up check questions to show (M28): every check still waiting, localised.</summary>
    private List<WakeCheckPrompt> CheckPrompts(IReadOnlyList<Alarm> alarms, AlarmRuntime runtime, DateTimeOffset now)
    {
        var prompts = new List<WakeCheckPrompt>();
        foreach (var (id, at) in runtime.Checks)
        {
            if (at + WakeCheck.AnswerWithin > now && runtime.Ringing != id && alarms.FirstOrDefault(a => a.Id == id) is { } alarm)
            {
                var body = string.Format(Strings.Culture, Strings.CheckBody, TitleOf(alarm));
                prompts.Add(new WakeCheckPrompt(id, at, at + WakeCheck.AnswerWithin, Strings.CheckTitle, body));
            }
        }

        return prompts;
    }

    /// <summary>You're up: the later alarms of this wake-up alarm's morning series turn off (call under the lock).</summary>
    private List<Alarm> QuietRestOfSeries(Alarm alarm, DateTimeOffset now)
    {
        if (alarm.WakeUp is not { } link)
        {
            return [];
        }

        var rest = _alarms.Values
            .Where(a => a.Enabled && a.WakeUp is { } l && l.RuleId == link.RuleId && l.Day == link.Day && l.Index > link.Index)
            .Select(a => a with { Enabled = false, WakeUp = a.WakeUp! with { Edits = a.WakeUp.Edits | WakeUpEdits.Enabled }, UpdatedAt = now })
            .ToList();
        foreach (var a in rest)
        {
            _alarms[a.Id] = a;
        }

        return rest;
    }

    private static AlarmRuntime WithoutCheck(AlarmRuntime runtime, Guid id) =>
        runtime.Checks.ContainsKey(id) ? runtime with { CheckAt = runtime.Checks.Where(c => c.Key != id).ToDictionary() } : runtime;

    private static AlarmRuntime WithoutSnooze(AlarmRuntime runtime, Guid id) => runtime with
    {
        SnoozedUntil = runtime.SnoozedUntil.Where(s => s.Key != id).ToDictionary(),
        SnoozeCount = runtime.SnoozeCount.Where(s => s.Key != id).ToDictionary(),
    };

    /// <summary>A ring that was answered: its backup's time mustn't look like a ring still going on the next re-arm.</summary>
    private static AlarmRuntime WithoutArmed(AlarmRuntime runtime, Guid id) => runtime with
    {
        Armed = runtime.Armed.Where(a => a.Key != id).ToDictionary(),
    };

    private Task WriteAlarmAsync(Alarm alarm) =>
        _storage.WriteAsync(AlarmsCollection, [new(alarm.Id.ToString("N"), JsonSerializer.Serialize(alarm, CoreJson.Default.Alarm))], []);

    private Task WriteRuntimeAsync()
    {
        AlarmRuntime runtime;
        lock (_sync)
        {
            runtime = _runtime;
        }

        return _storage.WriteAsync(RuntimeCollection, [new(AlarmRuntime.DocumentId, JsonSerializer.Serialize(runtime, CoreJson.Default.AlarmRuntime))], []);
    }

    private async Task<List<T>> LoadAsync<T>(string collection, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type)
    {
        var result = new List<T>();
        foreach (var json in await _storage.GetAllAsync(collection).ConfigureAwait(false))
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
                // A corrupt document is skipped rather than taking the app down.
            }
        }

        return result;
    }
}

/// <summary>Notification ids for iOS alarm chains: below <see cref="ReminderPlanner.IdBase"/>, 16 per ring key.</summary>
public static class AlarmNotificationIds
{
    public const int Base = 0x0100_0000;

    public static int For(string ringKey, int index)
    {
        var hash = 2166136261u;
        foreach (var ch in ringKey)
        {
            hash = (hash ^ ch) * 16777619u;
        }

        return Base + (int)(hash % 0x0080_0000) * 16 + Math.Clamp(index, 0, 15);
    }

    public static bool IsAlarm(int id) => id is >= Base and < ReminderPlanner.IdBase;
}
